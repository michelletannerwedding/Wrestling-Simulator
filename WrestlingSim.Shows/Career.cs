using System.Globalization;
using System.Text.Json;
using WrestlingSim.Data;
using WrestlingSim.Engine;

namespace WrestlingSim.Shows;

/// <summary>One show on one date. Row is its place in the save once somebody has opened its booking.</summary>
public sealed record ScheduledShow(ShowInfo Info, long? Row, bool Finished, double? Rating, int Segments)
{
    public DateOnly Date => Info.Date;
}

/// <summary>What earlier shows mean for tonight.</summary>
/// <param name="Out">Everyone who is hurt, and the first day they can wrestle again.</param>
/// <param name="NoWinner">How often these opponents recently fought without a winner.</param>
public sealed record NightHistory(IReadOnlyDictionary<int, DateOnly> Out, Func<MatchPlan, int> NoWinner)
{
    public IReadOnlyList<Belt> Belts { get; init; } = [];
}

/// <summary>
/// A whole game: one promotion, today's date, its schedule, and everybody as the last show left them. It lives in one file, a copy of the starting database, and every change is written straight away.
/// The schedule itself is worked out from the database each time. Only shows that have been opened are stored, with the date they belong to.
/// </summary>
public sealed partial class Career
{
    public const string Format = "2";
    readonly ShowConfig _cfg;
    readonly MatchEngine _engine;
    readonly World _base;
    List<Past> _past = [];
    sealed record Past(DateOnly Date, IReadOnlyList<HashSet<int>> Sides, IReadOnlySet<int> Winners)
    {
        public bool HadWinner => Winners.Count > 0;
    }

    public string Path { get; }
    public string Seed { get; private init; } = "";
    public DateOnly Start { get; private init; }
    public DateOnly Today { get; private set; }
    public ShowCatalog.PromotionShows Promotion { get; private init; } = null!;
    /// <summary>Everybody as they are today.</summary>
    public World World { get; private set; }
    /// <summary>Everyone who is hurt today, and the day they are back.</summary>
    public IReadOnlyDictionary<int, DateOnly> Out { get; private set; } = new Dictionary<int, DateOnly>();
    /// <summary>The last month the calendar can show.</summary>
    public DateOnly Horizon => Today.AddYears(1);

    Career(string path, World world, ShowConfig cfg, MatchEngine engine) => (Path, _base, World, _cfg, _engine) = (path, world, world, cfg, engine);

    static string Day(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    static DateOnly Day(object? d) => DateOnly.ParseExact((string)d!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
    static string Now => DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);

    public static Career Create(string folder, string scenario, string promotion, ShowConfig cfg, MatchEngine engine, string? seed = null)
    {
        var catalog = ShowCatalog.Load(scenario, cfg);
        var p = catalog.Promotions.First(x => x.Code == promotion);
        Directory.CreateDirectory(folder);
        string name = string.Concat(p.Code.Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-')), path;
        int n = 1;
        do path = System.IO.Path.Combine(folder, $"{name} {n++}.sqlite"); while (File.Exists(path));
        File.Copy(scenario, path);
        File.SetAttributes(path, FileAttributes.Normal);
        try
        {
            using (var db = new ResultStore(path))
                db.Together(() =>
                {
                    foreach (var (k, v) in new[] { ("save_format", Format), ("promotion", p.Code), ("promotion_name", p.Name), ("game_date", Day(catalog.Start)), ("seed", seed ?? Guid.NewGuid().ToString("N")), ("changed", Now) })
                        db.Run("INSERT INTO save_meta VALUES($1,$2)", k, v);
                    StartRecords(db, null);
                });
            return Open(path, cfg, engine);
        }
        catch { File.Delete(path); throw; }
    }

    /// <param name="scenario">The starting database. Only needed for a save from version 0.10, which has no records of belts, teams and stables yet.</param>
    public static Career Open(string path, ShowConfig cfg, MatchEngine engine, string? scenario = null)
    {
        Dictionary<string, string> meta;
        using (var db = new ResultStore(path))
        {
            meta = db.Read("SELECT key,value FROM save_meta").ToDictionary(r => (string)r[0]!, r => (string?)r[1] ?? "");
            if (meta.GetValueOrDefault("save_format") != Format) throw new InvalidDataException("This save was made by a different version of the game.");
            if (db.Read("SELECT 1 FROM sqlite_master WHERE name='state_title'").Count == 0) db.Together(() => StartRecords(db, scenario));
            db.Together(() => AddColumns(db));
        }
        var catalog = ShowCatalog.Load(path, cfg);
        var game = new Career(path, World.Load(path), cfg, engine) { Seed = meta["seed"], Start = catalog.Start, Today = Day(meta["game_date"]), Promotion = catalog.Promotions.First(p => p.Code == meta["promotion"]) };
        game.Refresh();
        return game;
    }

    /// <summary>Read back how everybody is. Called after a show and after each day.</summary>
    public void Refresh()
    {
        using var db = new ResultStore(Path);
        double Or(object? x, double y) => x == null ? y : Convert.ToDouble(x, CultureInfo.InvariantCulture);
        World = _base.With(db.Read("SELECT person_id,over,morale,condition,momentum,fatigue,resentment FROM state_worker").Select(r => (Id: Convert.ToInt32(r[0]), Row: r)).Where(x => _base.Knows(x.Id)).Select(x =>
        {
            var (w, r) = (_base.Person(x.Id), x.Row);
            return w with { Over = Or(r[1], w.Over), Morale = Or(r[2], w.Morale), Condition = Or(r[3], w.Condition), Momentum = Or(r[4], w.Momentum), Fatigue = Or(r[5], 0), Resentment = Or(r[6], 0) };
        }));
        Out = Hurt(db);
        // Matches from the last weeks, for people who keep fighting without a winner.
        _past = db.Read("SELECT s.segment_id,w.show_date,p.side,p.person_id,p.is_winner FROM state_segment s JOIN state_show w USING(show_id) JOIN state_segment_participant p USING(segment_id) WHERE s.kind='Match' AND p.role='Wrestler' AND w.show_date>=$1 ORDER BY w.show_date,s.segment_id", Day(Today.AddDays(-Math.Max(_cfg.RecentDays, _cfg.Titles.BookedDays))))
            .GroupBy(r => Convert.ToInt64(r[0])).Select(g => new Past(Day(g.First()[1]), g.GroupBy(r => Convert.ToInt32(r[2])).Select(x => x.Select(r => Convert.ToInt32(r[3])).ToHashSet()).ToList(), g.Where(r => Convert.ToInt32(r[4]) == 1).Select(r => Convert.ToInt32(r[3])).ToHashSet())).ToList();
        ReadRecords(db);
    }

    Dictionary<int, DateOnly> Hurt(ResultStore db) => db.Read("SELECT person_id,injury_date,weeks FROM state_injury").Select(r => (Id: Convert.ToInt32(r[0]), Back: Day(r[1]).AddDays(7 * Convert.ToInt32(r[2])))).Where(x => x.Back > Today).GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.Max(x => x.Back));

    /// <summary>Matches between these opponents without a winner since the last one that had one.</summary>
    int NoWinner(MatchPlan p)
    {
        static HashSet<(int, int)> Pairs(IReadOnlyList<IEnumerable<int>> sides) => sides.SelectMany((s, i) => sides.Skip(i + 1).SelectMany(o => s.SelectMany(a => o.Where(b => a != 0 && b != 0).Select(b => (Math.Min(a, b), Math.Max(a, b)))))).ToHashSet();
        var now = Pairs(p.Sides.Select(s => s.AsEnumerable()).ToList());
        if (now.Count == 0) return 0;
        // At least half of the pairs have to be the same, so one familiar face in a big tag match doesn't count.
        return _past.Where(x => x.Date >= Today.AddDays(-_cfg.RecentDays)).Where(x => { var was = Pairs(x.Sides.Select(s => s.AsEnumerable()).ToList()); double both = was.Intersect(now).Count(); return both > 0 && Math.Min(both / was.Count, both / now.Count) >= .5; }).Reverse().TakeWhile(x => !x.HadWinner).Count();
    }

    public NightHistory History => new(Out, NoWinner) { Belts = Belts };
    public ShowNight Night(ShowInfo show) => new(World, _engine, _cfg, show, Seed, History);

    // ----- The schedule -----
    /// <summary>Every show from one day to another, in the order they happen. Looking never changes anything.</summary>
    public IReadOnlyList<ScheduledShow> Between(DateOnly from, DateOnly to)
    {
        using var db = new ResultStore(Path);
        var opened = db.Read("SELECT show_id,tv_id,event_id,show_date,status,show_rating,(SELECT count(*) FROM state_card_segment c WHERE c.show_id=state_show.show_id) FROM state_show WHERE show_date BETWEEN $1 AND $2", Day(from), Day(to))
            .ToDictionary(r => (r[1] != null ? $"tv{r[1]}" : $"event{r[2]}", Day(r[3])), r => (Row: Convert.ToInt64(r[0]), Finished: (string)r[4]! == "Finished", Rating: r[5] as double?, Segments: Convert.ToInt32(r[6])));
        var all = new List<ScheduledShow>();
        for (var d = from < Start ? Start : from; d <= to; d = d.AddDays(1))
            foreach (var s in Promotion.Shows.Where(s => s.IsEvent ? s.Date.Month == d.Month && ShowCatalog.EventDay(d.Year, d.Month) == d : s.Date.DayOfWeek == d.DayOfWeek))
                all.Add(opened.TryGetValue((s.Id, d), out var o) ? new(s.On(d), o.Row, o.Finished, o.Rating, o.Segments) : new(s.On(d), null, false, null, 0));
        return all;
    }

    /// <summary>Today's shows that still have to run.</summary>
    public IReadOnlyList<ScheduledShow> Pending => Between(Today, Today).Where(s => !s.Finished).ToList();
    /// <summary>The next show, which can be today.</summary>
    public ScheduledShow? Next => Between(Today, Today.AddYears(1)).FirstOrDefault(s => !s.Finished);
    public ScheduledShow? Last
    {
        get
        {
            using var db = new ResultStore(Path);
            var rows = db.Read("SELECT show_date,COALESCE('tv'||tv_id,'event'||event_id) FROM state_show WHERE status='Finished' ORDER BY show_date DESC,show_id DESC LIMIT 1");
            return rows.Count == 0 ? null : Between(Day(rows[0][0]), Day(rows[0][0])).First(s => s.Info.Id == (string)rows[0][1]!);
        }
    }

    /// <summary>Open the booking of one of today's shows, or the results of one that has run. The card is there as it was left.</summary>
    public SaveGame Show(ScheduledShow s)
    {
        if (!s.Finished && s.Date != Today) throw new InvalidOperationException("Only today's shows can be booked.");
        using var db = new ResultStore(Path);
        long row = 0;
        db.Together(() =>
        {
            string column = s.Info.IsEvent ? "event_id" : "tv_id";
            if (db.Read($"SELECT show_id FROM state_show WHERE {column}=$1 AND show_date=$2", s.Info.Number, Day(s.Date)) is [[long there]]) { row = there; return; }
            db.Run($"INSERT INTO state_show(promotion_id,kind,{column},show_date,importance,minutes_available) VALUES($1,$2,$3,$4,$5,$6)", Promotion.Id, s.Info.IsEvent ? "PPV" : "TV", s.Info.Number, Day(s.Date), s.Info.Importance, s.Info.Minutes);
            row = (long)db.Read("SELECT last_insert_rowid()")[0][0]!;
            db.Run("UPDATE save_meta SET value=$1 WHERE key='changed'", Now);
        });
        return SaveGame.InCareer(db, Path, Seed, s.Info, row, Record);
    }

    /// <summary>Written together with the results of a show: belts, tag teams, betrayals, and the heat between everyone whose feud changed.</summary>
    void Record(ResultStore db, ShowInfo show, ShowRun run, IReadOnlyDictionary<string, long> ids)
    {
        RecordGroups(db, show, run, ids);
        foreach (var ((a, b), heat) in run.Log.Feuds.Where(f => Math.Abs(f.Value) >= 1))
        {
            long id;
            if (db.Read("SELECT a.feud_id FROM state_feud_participant a JOIN state_feud_participant b USING(feud_id) WHERE a.person_id=$1 AND b.person_id=$2", a, b) is [[long there], ..]) id = there;
            else
            {
                if (heat < 0) continue;     // nothing to cool down
                db.Run("INSERT INTO state_feud(promotion_id,name,heat,start_date,status) VALUES($1,$2,0,$3,'Active')", Promotion.Id, $"{World.Person(a).Name} and {World.Person(b).Name}", Day(show.Date));
                id = (long)db.Read("SELECT last_insert_rowid()")[0][0]!;
                db.Run("INSERT INTO state_feud_participant VALUES($1,$2,1)", id, a); db.Run("INSERT INTO state_feud_participant VALUES($1,$2,2)", id, b);
            }
            db.Run("UPDATE state_feud SET heat=max(0,min(100,heat+$1)) WHERE feud_id=$2", Math.Round(heat), id);
            db.Run("INSERT INTO state_feud_event(feud_id,event_date,kind,heat_change,note) VALUES($1,$2,'Show',$3,$4)", id, Day(show.Date), Math.Round(heat), show.Name);
        }
    }

    /// <summary>Go to the next day. Everybody rests. A day can't end while one of its shows still has to run.</summary>
    public void Advance()
    {
        if (Pending is [{ } waiting, ..]) throw new InvalidOperationException($"{waiting.Info.Name} is on today and has not run yet.");
        var tomorrow = Today.AddDays(1);
        using (var db = new ResultStore(Path))
            db.Together(() =>
            {
                foreach (int id in db.Read("SELECT person_id FROM state_worker").Select(r => Convert.ToInt32(r[0])).Where(_base.Knows))
                {
                    var (was, now) = (World.Person(id), _engine.Rest(World.Person(id), 1, _base.Person(id).Condition));
                    int weeks = Out.TryGetValue(id, out var back) && back > tomorrow ? (back.DayNumber - tomorrow.DayNumber + 6) / 7 : 0;
                    db.Run("UPDATE state_worker SET fatigue=$1,condition=$2,injury_weeks_remaining=$3 WHERE person_id=$4", now.Fatigue, now.Condition, weeks, id);
                }
                if ((tomorrow.DayNumber - Start.DayNumber) % 7 == 0) RecordWeek(db, tomorrow);
                db.Run("UPDATE save_meta SET value=$1 WHERE key='game_date'", Day(tomorrow));
                db.Run("UPDATE save_meta SET value=$1 WHERE key='changed'", Now);
            });
        Today = tomorrow;
        Refresh();
        using (var db = new ResultStore(Path)) NoteLeaders(db);
    }
}
