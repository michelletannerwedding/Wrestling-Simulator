using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using WrestlingSim.Data;
using WrestlingSim.Engine;

namespace WrestlingSim.Shows;

/// <summary>One line in the list of saved games.</summary>
public sealed record SaveSummary(string Path, string Show, string Promotion, string When, bool Finished, double? Rating, int Segments, DateTime Changed)
{
    /// <summary>The date in the game, for a game that goes from day to day. Null for a save that holds a single show.</summary>
    public DateOnly? Today { get; init; }
    public int ShowsRun { get; init; }
}

/// <summary>
/// One show in a save: the card as it is booked, and everything that happened when it ran. The card is written after every change, so closing the game never loses work.
/// A Career hands out one of these for each show. Up to version 0.9.3 every save held a single show, and those are still opened and written here on their own.
/// </summary>
public sealed class SaveGame
{
    const string Format = "1";
    public string Path { get; }
    public string Seed { get; private init; } = "";
    public ShowInfo Show { get; private init; } = null!;
    public ShowCard Card { get; private set; } = new();
    /// <summary>The results, once the show has run.</summary>
    public ShowReport? Report { get; private set; }
    public bool Finished => Report != null;
    long _show;

    SaveGame(string path) => Path = path;
    /// <summary>Set for a show in a longer game. It writes what the game remembers beyond the show itself, in the same step.</summary>
    Action<ResultStore, ShowInfo, ShowRun, IReadOnlyDictionary<string, long>>? _record;

    public static string DefaultFolder => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WrestlingSim", "Saves");
    static string Now => DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);

    public static SaveGame Create(string folder, string scenario, ShowInfo show, string? seed = null)
    {
        Directory.CreateDirectory(folder);
        string name = string.Concat(show.Name.Select(c => char.IsLetterOrDigit(c) || c == ' ' ? c : ' ')).Trim(), path;
        int n = 1;
        do path = System.IO.Path.Combine(folder, $"{name} {n++}.sqlite"); while (File.Exists(path));
        File.Copy(scenario, path);
        File.SetAttributes(path, FileAttributes.Normal);
        try
        {
            using var db = new ResultStore(path);
            var game = new SaveGame(path) { Seed = seed ?? Guid.NewGuid().ToString("N"), Show = show };
            db.Together(() =>
            {
                foreach (var (k, v) in new[] { ("save_format", Format), ("promotion", show.Promotion), ("show", show.Id), ("show_name", show.Name), ("show_when", show.When), ("seed", game.Seed), ("changed", Now) })
                    db.Run("INSERT INTO save_meta VALUES($1,$2)", k, v);
                db.Run("INSERT INTO state_show(promotion_id,kind,tv_id,event_id,show_date,importance,minutes_available) VALUES($1,$2,$3,$4,$5,$6,$7)", show.PromotionId, show.IsEvent ? "PPV" : "TV",
                    show.IsEvent ? null : show.Number, show.IsEvent ? show.Number : null, show.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), show.Importance, show.Minutes);
                game._show = (long)db.Read("SELECT last_insert_rowid()")[0][0]!;
            });
            return game;
        }
        catch { File.Delete(path); throw; }
    }

    public static SaveGame Open(string path, ShowCatalog catalog)
    {
        using var db = new ResultStore(path);
        var meta = db.Read("SELECT key,value FROM save_meta").ToDictionary(r => (string)r[0]!, r => (string?)r[1] ?? "");
        if (meta.GetValueOrDefault("save_format") != Format) throw new InvalidDataException("This save was made by a different version of the game.");
        return Read(db, path, meta["seed"], catalog.Find(meta["promotion"], meta["show"]), (long)db.Read("SELECT show_id FROM state_show WHERE status IS NOT NULL ORDER BY show_id DESC LIMIT 1")[0][0]!);
    }

    internal static SaveGame InCareer(ResultStore db, string path, string seed, ShowInfo show, long row, Action<ResultStore, ShowInfo, ShowRun, IReadOnlyDictionary<string, long>> record)
    {
        var game = Read(db, path, seed, show, row);
        game._record = record;
        return game;
    }

    static SaveGame Read(ResultStore db, string path, string seed, ShowInfo show, long id)
    {
        var row = db.Read("SELECT show_id,next_key,report_json FROM state_show WHERE show_id=$1", id)[0];
        var segments = db.Read("SELECT segment_key,kind,plan_version,plan_json FROM state_card_segment WHERE show_id=$1 ORDER BY position", id).Select(r =>
        {
            if ((long)r[2]! > ShowCard.Format) throw new InvalidDataException("This save was made by a newer version of the game.");
            var kind = Enum.Parse<SegmentKind>((string)r[1]!);
            return kind == SegmentKind.Match ? new CardSegment((string)r[0]!, kind, JsonSerializer.Deserialize<MatchPlan>((string)r[3]!, Json.Options))
                : new CardSegment((string)r[0]!, kind, null, JsonSerializer.Deserialize<AnglePlan>((string)r[3]!, Json.Options));
        }).ToList();
        return new SaveGame(path)
        {
            Seed = seed, Show = show, _show = id, Card = new() { Segments = segments, NextKey = Convert.ToInt32(row[1]) },
            Report = row[2] is string json ? JsonSerializer.Deserialize<ShowReport>(json, Json.Options) : null
        };
    }

    /// <summary>Write the card as it is now. Called after every change.</summary>
    public void Save(ShowCard card)
    {
        if (Finished) throw new InvalidOperationException("This show has already run.");
        using var db = new ResultStore(Path);
        db.Together(() => WriteCard(db, card));
        Card = card;
    }

    void WriteCard(ResultStore db, ShowCard card)
    {
        db.Run("DELETE FROM state_card_segment WHERE show_id=$1", _show);
        for (int i = 0; i < card.Segments.Count; i++)
        {
            var s = card.Segments[i];
            db.Run("INSERT INTO state_card_segment VALUES($1,$2,$3,$4,$5,$6)", _show, s.Key, i + 1, s.Kind.ToString(), ShowCard.FormatOf(s), s.Angle != null ? JsonSerializer.Serialize(s.Angle, Json.Options) : JsonSerializer.Serialize(s.Match, Json.Options));
        }
        db.Run("UPDATE state_show SET next_key=$1 WHERE show_id=$2", card.NextKey, _show);
        db.Run("UPDATE save_meta SET value=$1 WHERE key='changed'", Now);
    }

    /// <summary>Write the finished show in one step: every match, scene, injury, incident and the state everyone is in afterwards.</summary>
    public ShowReport Finish(ShowCard card, ShowRun run, string rulesVersion)
    {
        if (Finished) throw new InvalidOperationException("This show has already run.");
        var report = run.Report();
        string date = Show.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        using var db = new ResultStore(Path);
        db.Together(() =>
        {
            WriteCard(db, card);
            int order = 1;
            var ids = new Dictionary<string, long>();
            foreach (var d in run.Segments.Where(d => d.Happened))
            {
                string key = d.Booked.Key;
                void Link(long id) => db.Run("UPDATE state_segment SET segment_key=$1 WHERE segment_id=$2", key, id);
                if (d.Angle is { } angle) { Link(ids[key] = db.SaveSegment(_show, order++, angle.Segment, angle.Result, angle.CrowdBefore, angle.Card.Story)); continue; }
                var o = d.Outcome!;
                if (o.Opener is { } pre) Link(db.SavePreMatch(_show, order++, o.Booking, pre.Plan, pre.Result, o.Card.Pre!.Story));
                Link(ids[key] = db.SaveMatch(_show, order++, o.Booking, o.Result, o.Opener?.Result.CrowdAfter ?? o.CrowdBefore, rulesVersion, $"{Seed}|{Show.LuckId}|{key}", after: o.After));
                // How it ended, for the writers. Fans saw all of this.
                db.Run("INSERT INTO state_match_event(segment_id,seq,event_type,actor_person_id,detail) VALUES($1,1,$2,$3,$4)", ids[key], $"Finish: {run.Method(o)}", o.Booking.HasWinner ? o.Booking.Winners[0].Id : null, o.Card.Recap);
                if (o.Scene is { } post) Link(db.SavePostMatch(_show, order++, o.Booking, post.Plan, post.Result, o.Card.Post!.Story));
            }
            foreach (var i in run.Incidents)
            {
                db.Run("INSERT INTO state_incident(show_id,segment_key,kind,is_public,person_id,text) VALUES($1,$2,$3,$4,$5,$6)", _show, i.Key, i.Kind.ToString(), i.Public ? 1 : 0, i.WorkerId, i.Text);
                if (i is { Kind: IncidentKind.Injury, WorkerId: { } hurt, Key: { } at }) db.Run("INSERT INTO state_injury(person_id,injury_date,weeks,segment_id) VALUES($1,$2,$3,$4)", hurt, date, run.Injuries[hurt], ids[at]);
            }
            _record?.Invoke(db, Show, run, ids);
            // An injury from an earlier show isn't over because someone made an appearance tonight.
            var hurtBefore = _record == null ? [] : db.Read("SELECT person_id,injury_weeks_remaining FROM state_worker WHERE injury_weeks_remaining>0").ToDictionary(r => Convert.ToInt32(r[0]), r => Convert.ToInt32(r[1]));
            foreach (var w in run.Workers.Values)
                db.Run("INSERT OR REPLACE INTO state_worker(over,person_id,morale,condition,momentum,fatigue,resentment,injury_weeks_remaining) VALUES($1,$2,$3,$4,$5,$6,$7,$8)", run.Popularity.TryGetValue(w.Id, out double over) ? over : _record == null ? null : w.Over, w.Id, w.Morale, w.Condition, w.Momentum, w.Fatigue, w.Resentment, Math.Max(run.Injuries.GetValueOrDefault(w.Id), hurtBefore.GetValueOrDefault(w.Id)));
            db.Run("UPDATE state_show SET status='Finished',show_rating=$1,minutes_used=$2,report_json=$3 WHERE show_id=$4", report.Rating, report.Used, JsonSerializer.Serialize(report, Json.Options), _show);
        });
        (Card, Report) = (card, report);
        return report;
    }

    /// <summary>Every save in the folder, last played first. Files that can't be read are left out.</summary>
    public static List<SaveSummary> List(string folder)
    {
        var all = new List<SaveSummary>();
        if (!Directory.Exists(folder)) return all;
        foreach (string path in Directory.EnumerateFiles(folder, "*.sqlite"))
        {
            try
            {
                using var db = new ResultStore(path);
                var meta = db.Read("SELECT key,value FROM save_meta").ToDictionary(r => (string)r[0]!, r => (string?)r[1] ?? "");
                if (!meta.TryGetValue("save_format", out string? format)) continue;
                if (format == Career.Format)
                {
                    var ran = db.Read("SELECT count(*) FROM state_show WHERE status='Finished'")[0][0];
                    var today = DateOnly.ParseExact(meta["game_date"], "yyyy-MM-dd", CultureInfo.InvariantCulture);
                    all.Add(new(path, meta["promotion_name"], meta["promotion"], ShowInfo.LongDate(today), false, null, 0, DateTime.Parse(meta["changed"], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)) { Today = today, ShowsRun = Convert.ToInt32(ran) });
                    continue;
                }
                var row = db.Read("SELECT status,show_rating,(SELECT count(*) FROM state_card_segment) FROM state_show ORDER BY show_id DESC LIMIT 1")[0];
                all.Add(new(path, meta["show_name"], meta["promotion"], meta["show_when"], (string)row[0]! == "Finished", row[1] as double?, Convert.ToInt32(row[2]), DateTime.Parse(meta["changed"], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)));
            }
            catch (Exception e) when (e is SqliteException or InvalidOperationException or KeyNotFoundException or FormatException or ArgumentException) { }
        }
        return all.OrderByDescending(s => s.Changed).ToList();
    }

    public static void Delete(string path) => File.Delete(path);
}
