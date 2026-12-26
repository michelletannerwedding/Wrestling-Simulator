using System.Globalization;
using Microsoft.Data.Sqlite;
using WrestlingSim.Data;
using WrestlingSim.Engine;

namespace WrestlingSim.Shows;

/// <summary>One time somebody was champion. The date they won it is empty for whoever was champion when the game began.</summary>
public sealed record Reign(long Id, IReadOnlyList<int> Holders, string TitleName, DateOnly? Won, string WonHow, string WonShow, DateOnly? Lost, string LostHow, string LostShow, int Defenses)
{
    public bool IsNow => LostHow == "";
    /// <summary>How long it lasted. For someone who was champion before the game began, that is only the part the game has seen.</summary>
    public (int Days, bool AtLeast) Length(DateOnly start, DateOnly today) => ((Lost ?? today).DayNumber - (Won ?? start).DayNumber, Won == null);
}
/// <summary>The best of everybody who held a belt. Ties go to whoever did it first.</summary>
public sealed record TitleRecords(Reign? Longest, IReadOnlyList<int> MostReignsBy, int MostReigns, Reign? MostDefenses, int Champions);

/// <summary>Something that was done to a belt, a team or a stable.</summary>
/// <param name="Reason">Why, when somebody said so.</param>
/// <param name="IsPublic">Fans and reporters could know about it.</param>
public sealed record Happening(DateOnly Date, string Kind, string Note, double? Before = null, double? After = null, string Reason = "", bool IsPublic = true);

public enum StorySubject { Title, TagTeam, Stable, Feud }
/// <summary>One dated event from anywhere in the records, for the news and recaps to come. People are ids, never only names in a sentence.</summary>
/// <param name="Reason">Why, when it is known. It is left out when it is private and only public events were asked for.</param>
/// <param name="SegmentId">The match or angle where it happened, when there was one.</param>
public sealed record Story(DateOnly Date, StorySubject Subject, long SubjectId, string Name, string Kind, IReadOnlyList<int> People, string Note, string Reason, long? SegmentId, bool IsPublic);
/// <summary>What a pair did as a team in this game.</summary>
public sealed record PairRecord(int Matches, int Won, int Lost)
{
    public int NoWinner => Matches - Won - Lost;
}

public enum TeamStatus { Active, Inactive, Split }
/// <summary>A tag team. There is one of these for two people, for good, so a team that splits and comes back still has its past.</summary>
public sealed record Team(int Id, string Name, int A, int B, string? Finisher, string? Style, double Experience, TeamStatus Status)
{
    public IReadOnlyList<int> Members => [A, B];
}
/// <summary>A stable as it is now. Leader is who leads it today, and Chosen is who the booker picked, if anyone.</summary>
public sealed record Stable(int Id, string Name, int PromotionId, IReadOnlyList<int> Members, int? Chosen, int? Leader, DateOnly? Ended)
{
    /// <summary>"Face", "Heel" or "Tweener" when the booker chose one. Otherwise it follows the leader.</summary>
    public string? ChosenAlignment { get; init; }
    public string Alignment { get; init; } = "";
    /// <summary>What they did together lately, up or down.</summary>
    public double Reputation { get; init; }
    public double Popularity { get; init; }
    /// <summary>Second-in-command and enforcer, by person. Everybody else is a member.</summary>
    public IReadOnlyDictionary<int, string> Roles { get; init; } = new Dictionary<int, string>();
}
/// <summary>Somebody's time in a stable. Empty dates mean they were in it when the game began, or still are.</summary>
public sealed record Membership(int PersonId, DateOnly? From, DateOnly? To, string LeftHow = "");

/// <summary>
/// Championships, tag teams and stables. Each change is written straight away and nothing is ever deleted: a reign, a membership or a team is only closed with a date. Methods that change something return what is wrong with it, or null when it was done.
/// </summary>
public sealed partial class Career
{
    static readonly string[] Tables = ["title_limits", "title_champion_pairs", "team_status", "state_title", "state_title_event", "state_reign", "state_reign_holder", "state_title_match", "state_team", "state_team_event", "state_pair", "state_stable", "state_stable_member", "state_stable_event"];

    /// <summary>What version 0.12 added to tables that a save from 0.11 already has.</summary>
    static readonly (string Table, string Column, string Type)[] Added =
    [
        ("state_title", "defend_days", "INTEGER"),
        ("state_title_event", "reason", "TEXT"), ("state_title_event", "reign_id", "INTEGER REFERENCES state_reign(reign_id)"), ("state_title_event", "is_public", "INTEGER NOT NULL DEFAULT 1"),
        ("state_team_event", "reason", "TEXT"), ("state_team_event", "person_id", "INTEGER REFERENCES people(person_id)"), ("state_team_event", "other_id", "INTEGER REFERENCES people(person_id)"),
        ("state_team_event", "segment_id", "INTEGER REFERENCES state_segment(segment_id)"), ("state_team_event", "is_public", "INTEGER NOT NULL DEFAULT 1"),
        ("state_stable", "alignment", "TEXT"), ("state_stable", "reputation", "REAL NOT NULL DEFAULT 0"), ("state_stable", "seen_date", "TEXT"),
        ("state_stable_member", "role", "TEXT"), ("state_stable_member", "left_how", "TEXT"),
        ("state_stable_event", "reason", "TEXT"), ("state_stable_event", "segment_id", "INTEGER REFERENCES state_segment(segment_id)"), ("state_stable_event", "is_public", "INTEGER NOT NULL DEFAULT 1")
    ];

    static void AddColumns(ResultStore db)
    {
        bool any = false;
        foreach (var (table, column, type) in Added)
            if (db.Read("SELECT 1 FROM pragma_table_info($1) WHERE name=$2", table, column).Count == 0) { db.Run($"ALTER TABLE {table} ADD COLUMN {column} {type}"); any = true; }
        if (!any) return;
        // What only the booker's office knows.
        db.Run("UPDATE state_title_event SET is_public=0 WHERE kind IN ('Strong champion','Weak champion')");
        db.Run("UPDATE state_team_event SET is_public=0 WHERE kind IN ('Active','Inactive')");
    }

    /// <summary>The player's belts, most important first. Retired ones are included.</summary>
    public IReadOnlyList<Belt> Belts { get; private set; } = [];
    /// <summary>Every team of this world that hasn't split, and those that have.</summary>
    public IReadOnlyList<Team> Teams { get; private set; } = [];
    /// <summary>The player's stables. Disbanded ones are included.</summary>
    public IReadOnlyList<Stable> Stables { get; private set; } = [];

    public TitleRules TitleRules => _cfg.Titles;
    public PartnerRules? Partners => _engine.Config.Partners;
    public int StableFewest => _engine.Config.Stables?.Fewest ?? _cfg.StableFewest;
    public int StableMost => _cfg.StableMost;

    static int Int(object? x) => Convert.ToInt32(x, CultureInfo.InvariantCulture);
    static double Num(object? x) => Convert.ToDouble(x, CultureInfo.InvariantCulture);
    static DateOnly? MaybeDay(object? d) => d == null ? null : Day(d);
    static string Text(object? s) => s as string ?? "";

    // ----- Starting the records -----
    /// <summary>Fill the records from the 1997 data. For a save from version 0.10, first add the tables it doesn't have, and count the tag matches it already ran.</summary>
    static void StartRecords(ResultStore db, string? scenario)
    {
        if (db.Read("SELECT 1 FROM sqlite_master WHERE name='state_title'").Count == 0)
        {
            if (scenario == null) throw new InvalidDataException("This save is from version 0.10. The starting database is needed to bring it up to date.");
            using var from = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = scenario, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
            from.Open();
            List<object?[]> Read(string sql)
            {
                using var c = from.CreateCommand(); c.CommandText = sql; using var r = c.ExecuteReader();
                var rows = new List<object?[]>(); while (r.Read()) rows.Add(Enumerable.Range(0, r.FieldCount).Select(i => r.IsDBNull(i) ? null : r.GetValue(i)).ToArray());
                return rows;
            }
            foreach (string t in Tables)
            {
                db.Run((string)Read($"SELECT sql FROM sqlite_master WHERE type='table' AND name='{t}'")[0][0]!);
                if (!t.StartsWith("state_")) foreach (var row in Read($"SELECT * FROM {t}")) db.Run($"INSERT INTO {t} VALUES({string.Join(",", row.Select((_, i) => $"${i + 1}"))})", row);
            }
        }
        if (db.Read("SELECT 1 FROM state_title LIMIT 1").Count > 0) return;
        db.Run("INSERT INTO state_title(title_id,original_id,promotion_id,name,is_tag,image,weight_limit,gender_limit) SELECT t.title_id,t.title_id,t.promotion_id,t.name,t.is_tag_title,COALESCE(t.prestige_raw,0),l.weight_limit,l.gender_limit FROM titles t LEFT JOIN title_limits l USING(title_id)");
        // The most prestigious belt starts as the main title.
        db.Run("UPDATE state_title SET is_main=1 WHERE title_id IN (SELECT (SELECT s.title_id FROM state_title s WHERE s.promotion_id=p.promotion_id ORDER BY s.image DESC,s.is_tag,s.title_id LIMIT 1) FROM promotions p)");
        foreach (var t in db.Read("SELECT t.title_id,t.name,t.initial_champion_person_id,(SELECT group_concat(person_id) FROM team_members m WHERE m.team_id=t.initial_champion_team_id),c.person_a_id,c.person_b_id FROM titles t LEFT JOIN title_champion_pairs c USING(title_id) ORDER BY t.title_id"))
        {
            int[] who = t[2] != null ? [Int(t[2])] : t[3] is string pair ? pair.Split(',').Select(int.Parse).ToArray() : t[4] != null ? [Int(t[4]), Int(t[5])] : [];
            if (who.Length > 0) AddReign(db, Int(t[0]), (string)t[1]!, who, null, "Champion when the game began");
        }
        db.Run("INSERT INTO state_team(team_id,original_id,person_a_id,person_b_id,name,finisher_name,finisher_style,experience,status) SELECT t.team_id,t.team_id,(SELECT person_id FROM team_members m WHERE m.team_id=t.team_id ORDER BY slot LIMIT 1),(SELECT person_id FROM team_members m WHERE m.team_id=t.team_id ORDER BY slot DESC LIMIT 1),t.name,t.finisher_name,(SELECT primary_type FROM moves v WHERE lower(v.name)=lower(t.finisher_name) AND v.primary_type IN ('Impact','Top Rope','Submission') LIMIT 1),COALESCE(t.popularity_raw,0),CASE WHEN COALESCE(s.active,1)=1 THEN 'Active' ELSE 'Inactive' END FROM teams t LEFT JOIN team_status s USING(team_id)");
        db.Run("INSERT INTO state_stable(stable_id,original_id,promotion_id,name,chosen_leader_id) SELECT stable_id,stable_id,promotion_id,name,leader_person_id FROM stables");
        db.Run("INSERT INTO state_stable_member(stable_id,person_id) SELECT stable_id,person_id FROM stable_members ORDER BY stable_id,person_id");
        db.Run("INSERT INTO state_stable_event(stable_id,event_date,kind,person_id,note) SELECT stable_id,(SELECT value FROM save_meta WHERE key='game_date'),'Leader',leader_person_id,'' FROM stables WHERE leader_person_id IS NOT NULL");
        // Shows that ran before there were any records: nobody knows which belts were on the line, but who teamed up is known.
        foreach (var side in db.Read("SELECT s.segment_id,p.side,p.person_id,w.show_date FROM state_segment s JOIN state_show w USING(show_id) JOIN state_segment_participant p USING(segment_id) WHERE s.kind='Match' AND p.role='Wrestler' ORDER BY w.show_date,s.segment_id,p.side").GroupBy(r => (r[0], r[1])))
            CountPair(db, side.Select(r => Int(r[2])).ToList(), (string)side.First()[3]!);
    }

    static long AddReign(ResultStore db, int title, string name, IEnumerable<int> who, string? date, string how, string? show = null, long? segment = null)
    {
        db.Run("INSERT INTO state_reign(title_id,title_name,won_date,won_how,won_show,won_segment_id) VALUES($1,$2,$3,$4,$5,$6)", title, name, date, how, show, segment);
        long id = (long)db.Read("SELECT last_insert_rowid()")[0][0]!;
        foreach (int p in who) db.Run("INSERT INTO state_reign_holder VALUES($1,$2)", id, p);
        return id;
    }

    /// <summary>EWR's rule: every match as a pair is worth one point of experience. It is kept for any two people, so a pair that becomes a team later starts with it.</summary>
    static void CountPair(ResultStore db, IReadOnlyList<int> side, string date)
    {
        if (side.Count != 2) return;
        int low = Math.Min(side[0], side[1]), high = Math.Max(side[0], side[1]);
        db.Run("INSERT INTO state_pair VALUES($1,$2,1,$3) ON CONFLICT(person_low_id,person_high_id) DO UPDATE SET matches=matches+1,last_date=excluded.last_date", low, high, date);
        db.Run("UPDATE state_team SET experience=min(100,experience+1) WHERE min(person_a_id,person_b_id)=$1 AND max(person_a_id,person_b_id)=$2", low, high);
    }

    // ----- Reading them back -----
    void ReadRecords(ResultStore db)
    {
        var holders = db.Read("SELECT r.reign_id,r.title_id,r.won_date,r.defenses,h.person_id FROM state_reign r JOIN state_reign_holder h USING(reign_id) WHERE r.lost_how IS NULL ORDER BY h.person_id").GroupBy(r => Int(r[1])).ToDictionary(g => g.Key, g => g.ToList());
        var lastMatch = db.Read("SELECT title_id,max(match_date) FROM state_title_match GROUP BY title_id").ToDictionary(r => Int(r[0]), r => Day(r[1]));
        var returned = db.Read("SELECT title_id,max(event_date) FROM state_title_event WHERE kind IN ('Returned','Reinstated') GROUP BY title_id").ToDictionary(r => Int(r[0]), r => Day(r[1]));
        var hurt = db.Read("SELECT person_id,injury_date,weeks FROM state_injury").Select(r => (Id: Int(r[0]), From: Day(r[1]), To: Day(r[1]).AddDays(7 * Int(r[2])))).ToLookup(x => x.Id);
        // The clock starts again whenever the belt is on the line, changes hands or comes back. It waits while a champion is hurt.
        DateOnly? Due(int id, BeltStatus status, IReadOnlyList<int> who, DateOnly? won, int? own)
        {
            if (status != BeltStatus.Active || who.Count == 0) return null;
            var t = _cfg.Titles;
            var from = new[] { Start, won ?? Start, lastMatch.GetValueOrDefault(id, Start), returned.GetValueOrDefault(id, Start) }.Max();
            int waited = 0;
            for (var d = from.AddDays(1); d <= Today && waited < t.HurtWait; d = d.AddDays(1)) if (who.Any(p => hurt[p].Any(h => h.From < d && d <= h.To))) waited++;
            return from.AddDays((own ?? t.DefendDays) + waited);
        }
        var belts = db.Read("SELECT title_id,name,is_tag,image,weight_limit,gender_limit,status,is_main,defend_days FROM state_title WHERE promotion_id=$1", Promotion.Id).Select(r =>
        {
            var now = holders.GetValueOrDefault(Int(r[0]));
            int? own = r[8] == null ? null : Int(r[8]);
            return new Belt
            {
                DefendDays = own, LastMatch = lastMatch.TryGetValue(Int(r[0]), out var last) ? last : null, Due = Due(Int(r[0]), Enum.Parse<BeltStatus>(Text(r[6])), now?.Select(h => Int(h[4])).ToList() ?? [], MaybeDay(now?[0][2]), own),
                Id = Int(r[0]), Name = Text(r[1]), IsTag = Int(r[2]) == 1, Image = Num(r[3]), LightweightsOnly = r[4] != null, Gender = r[5] as string, Status = Enum.Parse<BeltStatus>(Text(r[6])), IsMain = Int(r[7]) == 1,
                Holders = now?.Select(h => Int(h[4])).ToList() ?? [], Won = MaybeDay(now?[0][2]), Defenses = now == null ? 0 : Int(now[0][3]), Reign = now?[0][0] as long?
            };
        }).ToList();
        double most = belts.Where(b => b.Status != BeltStatus.Retired).Select(b => b.Image).DefaultIfEmpty(1).Max();
        Belts = belts.Select(b => b with { Weight = b.IsMain ? 1 : Math.Clamp(b.Image / Math.Max(1, most), .1, 1) }).OrderBy(b => b.Status).ThenByDescending(b => b.IsMain).ThenByDescending(b => b.Image).ThenBy(b => b.Name).ToList();
        Teams = db.Read("SELECT team_id,name,person_a_id,person_b_id,finisher_name,finisher_style,experience,status FROM state_team").Select(r => new Team(Int(r[0]), Text(r[1]), Int(r[2]), Int(r[3]), r[4] as string, r[5] as string, Num(r[6]), Enum.Parse<TeamStatus>(Text(r[7])))).ToList();
        var inside = db.Read("SELECT stable_id,person_id,role FROM state_stable_member WHERE to_date IS NULL").Where(r => _base.Knows(Int(r[1]))).ToList();
        var members = inside.ToLookup(r => Int(r[0]), r => Int(r[1]));
        var roles = inside.Where(r => r[2] != null).ToLookup(r => Int(r[0]), r => (Id: Int(r[1]), Role: Text(r[2])));
        var rules = _engine.Config.Stables;
        var stables = db.Read("SELECT stable_id,name,COALESCE(promotion_id,0),chosen_leader_id,ended_date,alignment,reputation FROM state_stable").Select(r =>
        {
            var who = members[Int(r[0])].OrderBy(id => _base.Person(id).Name, StringComparer.OrdinalIgnoreCase).ToList();
            int? chosen = r[3] is { } c && who.Contains(Int(c)) ? Int(c) : null;
            // Without a choice, the most popular member leads, like in EWR.
            int? leader = chosen ?? (who.Count == 0 ? null : who.OrderByDescending(id => World.Person(id).Over).ThenBy(id => id).First());
            return new Stable(Int(r[0]), Text(r[1]), Int(r[2]), who, chosen, leader, MaybeDay(r[4]))
            {
                ChosenAlignment = r[5] as string, Alignment = r[5] as string ?? (leader is { } l ? World.Person(l).Disposition : ""), Reputation = Num(r[6]), Roles = roles[Int(r[0])].Where(x => x.Id != leader).ToDictionary(x => x.Id, x => x.Role),
                Popularity = rules == null || leader is not { } top ? 0 : rules.Popularity(World.Person(top).Over, who.Where(id => id != top).Select(id => World.Person(id).Over), Num(r[6]))
            };
        }).ToList();
        Stables = stables.Where(s => s.PromotionId == Promotion.Id).ToList();
        // From before the game, the staff knows a team through its experience.
        var before = db.Read("SELECT s.team_id,t.popularity_raw FROM state_team s JOIN teams t ON t.team_id=s.original_id").ToDictionary(r => Int(r[0]), r => r[1] == null ? 0 : Num(r[1]));
        var pairs = db.Read("SELECT person_low_id,person_high_id,matches FROM state_pair").ToDictionary(r => (Int(r[0]), Int(r[1])), r => Num(r[2]));
        World = World.WithGroups(
            Teams.Where(t => t.Status != TeamStatus.Split && t.Members.All(_base.Knows)).Select(t => new Group(t.Name, t.Members) { Id = t.Id, Active = t.Status == TeamStatus.Active, Experience = t.Experience, Seen = (int)(before.GetValueOrDefault(t.Id) / (Partners?.KnownPer ?? 10)) + (int)pairs.GetValueOrDefault((Math.Min(t.A, t.B), Math.Max(t.A, t.B))), Finisher = t.Finisher, Style = t.Style }),
            stables.Where(s => s.Ended == null && s.Members.Count > 0).Select(s => new Group(s.Name, s.Members.OrderByDescending(id => id == s.Leader).ToList(), s.Leader) { Id = s.Id, Reputation = s.Reputation }), pairs);
    }

    /// <summary>Do one change to the records and read everything back.</summary>
    string? Change(Action<ResultStore> work)
    {
        using (var db = new ResultStore(Path)) db.Together(() => { work(db); db.Run("UPDATE save_meta SET value=$1 WHERE key='changed'", Now); });
        Refresh();
        using (var db = new ResultStore(Path)) NoteLeaders(db);
        return null;
    }

    static string? BadName(string name) => name.Trim().Length == 0 ? "It needs a name." : name.Trim().Length > 40 ? "That name is too long. Use 40 letters at most." : null;
    string PersonName(int id) => _base.Person(id).Name;
    string PeopleNames(IEnumerable<int> ids) => MatchWords.Join(ids.Select(PersonName).ToList());

    // ----- Championships -----
    Belt BeltById(int id) => Belts.First(b => b.Id == id);
    string? TakenBelt(string name, int? but = null) => Belts.Any(b => b.Id != but && b.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase)) ? "You already have a title with that name." : null;
    void TitleEvent(ResultStore db, int id, string kind, double before, double after, string note = "", long? reign = null, bool open = true, DateOnly? on = null) =>
        db.Run("INSERT INTO state_title_event(title_id,event_date,kind,image_before,image_after,note,reign_id,is_public) VALUES($1,$2,$3,$4,$5,$6,$7,$8)", id, Day(on ?? Today), kind, before, after, note, reign, open ? 1 : 0);
    void CloseReign(ResultStore db, Belt b, string how) { if (b.Reign is { } r) db.Run("UPDATE state_reign SET lost_date=$1,lost_how=$2 WHERE reign_id=$3", Day(Today), how, r); }

    /// <summary>The highest image a new belt can start with. It has to earn more than that.</summary>
    public double MostForNew => Belts.Where(b => b.Status != BeltStatus.Retired).Select(b => b.Image).DefaultIfEmpty(50).Min();

    public string? CreateBelt(string name, bool tag, double image, bool lightweights = false, string? gender = null)
    {
        if ((BadName(name) ?? TakenBelt(name)) is { } bad) return bad;
        if (image < 1 || image > Math.Max(1, Math.Round(MostForNew))) return $"A new title can start with an image of {Math.Max(1, Math.Round(MostForNew)):F0} at most, the same as your lowest title.";
        return Change(db =>
        {
            int id = Int(db.Read("SELECT max(title_id)+1 FROM state_title")[0][0]);
            db.Run("INSERT INTO state_title(title_id,promotion_id,name,is_tag,image,weight_limit,gender_limit,is_main,created_date) VALUES($1,$2,$3,$4,$5,$6,$7,$8,$9)", id, Promotion.Id, name.Trim(), tag ? 1 : 0, image, lightweights ? "Lightweight" : null, gender, Belts.Any(b => b.Status != BeltStatus.Retired) ? 0 : 1, Day(Today));
            TitleEvent(db, id, "Created", image, image);
        });
    }

    string? Alter(int id, string kind, double cost, string set, string note = "", string? ends = null, params object?[] values)
    {
        var b = BeltById(id);
        double image = Math.Max(0, b.Image - cost);
        return Change(db =>
        {
            db.Run($"UPDATE state_title SET image=$1{(set == "" ? "" : "," + set)} WHERE title_id=$2", [image, id, .. values]);
            if (ends != null) CloseReign(db, b, ends);
            TitleEvent(db, id, kind, b.Image, image, note, b.Reign);
        });
    }

    public string? RenameBelt(int id, string name)
    {
        if ((BadName(name) ?? TakenBelt(name, id)) is { } bad) return bad;
        if (BeltById(id).Name == name.Trim()) return null;
        return Alter(id, "Renamed", _cfg.Titles.Rename, "name=$3", $"{BeltById(id).Name} became {name.Trim()}", null, name.Trim());
    }
    public string? SuspendBelt(int id) => BeltById(id).Status != BeltStatus.Active ? "Only an active title can be suspended." : Alter(id, "Suspended", _cfg.Titles.Suspend, "status='Suspended'");
    public string? ReturnBelt(int id) => BeltById(id).Status != BeltStatus.Suspended ? "This title isn't suspended." : Alter(id, "Returned", 0, "status='Active'");
    public string? VacateBelt(int id) => BeltById(id) is { IsVacant: true } ? "This title is already vacant." : Alter(id, "Vacated", _cfg.Titles.Vacate, "", $"{PeopleNames(BeltById(id).Holders)} gave it up", "Title vacated");
    public string? RetireBelt(int id)
    {
        var b = BeltById(id);
        if (b.Status == BeltStatus.Retired) return "This title is already retired.";
        Alter(id, "Retired", _cfg.Titles.Retire, "status='Retired',is_main=0", b.IsVacant ? "" : $"{PeopleNames(b.Holders)} {(b.IsTag ? "were the last champions" : "was the last champion")}", "Title retired");
        // Somebody has to be on top.
        if (b.IsMain && Belts.Where(x => x.Status != BeltStatus.Retired).MaxBy(x => x.Image) is { } next) MakeMain(next.Id);
        return null;
    }
    public string? ReinstateBelt(int id) => BeltById(id).Status != BeltStatus.Retired ? "This title isn't retired."
        : Alter(id, "Reinstated", 0, $"status='Active',is_main={(Belts.Any(b => b.Status != BeltStatus.Retired) ? 0 : 1)}");
    public string? MakeMain(int id)
    {
        if (BeltById(id).Status == BeltStatus.Retired) return "A retired title can't be the main title.";
        if (BeltById(id).IsMain) return null;
        return Change(db =>
        {
            db.Run("UPDATE state_title SET is_main=(title_id=$1) WHERE promotion_id=$2", id, Promotion.Id);
            TitleEvent(db, id, "Main title", BeltById(id).Image, BeltById(id).Image);
        });
    }

    /// <summary>Everyone who has held a belt, the latest first.</summary>
    public IReadOnlyList<Reign> Reigns(int title) => ReadReigns("WHERE title_id=$1", title);
    /// <summary>Every title these people held together.</summary>
    public IReadOnlyList<Reign> ReignsOf(IReadOnlyList<int> who) => ReadReigns("WHERE (SELECT count(*) FROM state_reign_holder h WHERE h.reign_id=r.reign_id)=$2 AND EXISTS(SELECT 1 FROM state_reign_holder h WHERE h.reign_id=r.reign_id AND h.person_id=$1)", who[0], who.Count).Where(r => who.All(r.Holders.Contains)).ToList();
    List<Reign> ReadReigns(string where, params object?[] values)
    {
        using var db = new ResultStore(Path);
        return db.Read($"SELECT r.reign_id,r.title_name,r.won_date,r.won_how,r.won_show,r.lost_date,r.lost_how,r.lost_show,r.defenses,(SELECT group_concat(person_id) FROM state_reign_holder h WHERE h.reign_id=r.reign_id) FROM state_reign r {where} ORDER BY reign_id DESC", values)
            .Select(r => new Reign((long)r[0]!, Text(r[9]).Split(',').Select(int.Parse).ToList(), Text(r[1]), MaybeDay(r[2]), Text(r[3]), Text(r[4]), MaybeDay(r[5]), Text(r[6]), Text(r[7]), Int(r[8]))).ToList();
    }
    public IReadOnlyList<Happening> TitleEvents(int title)
    {
        using var db = new ResultStore(Path);
        return db.Read("SELECT event_date,kind,note,image_before,image_after,is_public FROM state_title_event WHERE title_id=$1 ORDER BY event_id DESC", title).Select(r => new Happening(Day(r[0]), Text(r[1]), Text(r[2]), Num(r[3]), Num(r[4]), IsPublic: Int(r[5]) == 1)).ToList();
    }

    /// <summary>The records of a belt, from everything the game has seen.</summary>
    public TitleRecords RecordsOf(IReadOnlyList<Reign> reigns)
    {
        var all = reigns.OrderBy(r => r.Id).ToList();
        if (all.Count == 0) return new(null, [], 0, null, 0);
        var people = all.GroupBy(r => string.Join(",", r.Holders.Order())).ToList();
        var most = people.MaxBy(g => g.Count())!;
        return new(all.MaxBy(r => r.Length(Start, Today).Days), most.First().Holders, most.Count(), all.MaxBy(r => r.Defenses), people.Count);
    }

    // ----- Tag teams -----
    Team TeamById(int id) => Teams.First(t => t.Id == id);
    public Team? TeamFor(int a, int b) => Teams.FirstOrDefault(t => t.Members.Contains(a) && t.Members.Contains(b));
    void TeamEvent(ResultStore db, int id, string kind, string note = "", string? reason = null, int? person = null, int? other = null, long? segment = null, bool open = true) =>
        db.Run("INSERT INTO state_team_event(team_id,event_date,kind,note,reason,person_id,other_id,segment_id,is_public) VALUES($1,$2,$3,$4,$5,$6,$7,$8,$9)", id, Day(Today), kind, note, reason, person, other, segment, open ? 1 : 0);
    /// <summary>Why a team can split. The last one means nobody said.</summary>
    public static IReadOnlyList<string> SplitReasons { get; } = ["Betrayal", "Storyline", "Not working out", "No reason given"];
    /// <summary>What fans would know. That it wasn't working out stays in the office.</summary>
    static bool KnownReason(string reason) => reason is "Betrayal" or "Storyline";
    static object? OrNull(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    public string? CreateTeam(int a, int b, string name, string? finisher = null, string? style = null)
    {
        if (a == b || a == 0 || b == 0) return "A tag team needs two people.";
        if (BadName(name) is { } bad) return bad;
        var old = TeamFor(a, b);
        if (old is { Status: not TeamStatus.Split }) return $"They are already a team: {old.Name}.";
        return Change(db =>
        {
            if (old != null)
            {
                db.Run("UPDATE state_team SET name=$1,status='Active',finisher_name=COALESCE($2,finisher_name),finisher_style=CASE WHEN $2 IS NULL THEN finisher_style ELSE $3 END WHERE team_id=$4", name.Trim(), OrNull(finisher), OrNull(style), old.Id);
                TeamEvent(db, old.Id, "Back together", old.Name == name.Trim() ? "" : $"{old.Name} became {name.Trim()}");
                return;
            }
            int id = Int(db.Read("SELECT max(team_id)+1 FROM state_team")[0][0]);
            double matches = db.Read("SELECT matches FROM state_pair WHERE person_low_id=$1 AND person_high_id=$2", Math.Min(a, b), Math.Max(a, b)) is [[{ } m]] ? Num(m) : 0;
            db.Run("INSERT INTO state_team(team_id,person_a_id,person_b_id,name,finisher_name,finisher_style,experience) VALUES($1,$2,$3,$4,$5,$6,$7)", id, a, b, name.Trim(), OrNull(finisher), OrNull(style), Math.Min(100, matches));
            TeamEvent(db, id, "Formed", name.Trim());
        });
    }
    public string? RenameTeam(int id, string name)
    {
        if (BadName(name) is { } bad) return bad;
        var t = TeamById(id);
        return t.Name == name.Trim() ? null : Change(db => { db.Run("UPDATE state_team SET name=$1 WHERE team_id=$2", name.Trim(), id); TeamEvent(db, id, "Renamed", $"{t.Name} became {name.Trim()}"); });
    }
    public string? SetFinisher(int id, string? finisher, string? style)
    {
        var t = TeamById(id);
        var (now, how) = (OrNull(finisher) as string, OrNull(finisher) == null ? null : OrNull(style) as string);
        return (now, how) == (t.Finisher, t.Style) ? null : Change(db => { db.Run("UPDATE state_team SET finisher_name=$1,finisher_style=$2 WHERE team_id=$3", now, how, id); TeamEvent(db, id, "Finisher", now == null ? "None" : how == null ? now : $"{now} ({how})"); });
    }
    public string? SetActive(int id, bool active) => TeamById(id).Status switch
    {
        TeamStatus.Split => "This team has split.", var s when s == (active ? TeamStatus.Active : TeamStatus.Inactive) => null,
        _ => Change(db => { db.Run("UPDATE state_team SET status=$1 WHERE team_id=$2", active ? "Active" : "Inactive", id); TeamEvent(db, id, active ? "Active" : "Inactive", open: false); })
    };
    public string? SplitTeam(int id, string? reason = null) => TeamById(id).Status == TeamStatus.Split ? "This team has already split."
        : Change(db => { db.Run("UPDATE state_team SET status='Split' WHERE team_id=$1", id); TeamEvent(db, id, "Split", reason: reason == null || reason == SplitReasons[^1] ? null : reason); });
    /// <summary>The reason to suggest: betrayal, when one of them turned on the other in the last two months.</summary>
    public string LikelyReason(int id) => TeamEvents(id).Any(e => e.Kind == "Betrayal" && e.Date >= Today.AddDays(-60)) ? SplitReasons[0] : SplitReasons[^1];

    /// <summary>Their matches as a pair since the game began. Being in a bigger team together doesn't count, the same as for experience.</summary>
    public PairRecord RecordOf(int a, int b)
    {
        using var db = new ResultStore(Path);
        var rows = db.Read("SELECT max(p.is_winner),(SELECT max(is_winner) FROM state_segment_participant q WHERE q.segment_id=p.segment_id AND q.role='Wrestler') FROM state_segment_participant p JOIN state_segment s USING(segment_id) WHERE s.kind='Match' AND p.role='Wrestler' AND p.segment_id IN (SELECT segment_id FROM state_segment_participant WHERE person_id=$1) GROUP BY p.segment_id,p.side HAVING count(*)=2 AND sum(p.person_id IN ($1,$2))=2", a, b);
        return new(rows.Count, rows.Count(r => Int(r[0]) == 1), rows.Count(r => Int(r[0]) == 0 && Int(r[1]) == 1));
    }
    /// <summary>What the staff makes of two partners. Null when nobody has seen them team.</summary>
    public Impression? ImpressionOf(int a, int b) => World.Impression(a, b, _engine.Config, Seed);
    public IReadOnlyList<Happening> TeamEvents(int id)
    {
        using var db = new ResultStore(Path);
        return db.Read("SELECT event_date,kind,note,reason,is_public FROM state_team_event WHERE team_id=$1 ORDER BY event_id DESC", id).Select(r => new Happening(Day(r[0]), Text(r[1]), Text(r[2]), Reason: Text(r[3]), IsPublic: Int(r[4]) == 1)).ToList();
    }

    // ----- Stables -----
    Stable StableById(int id) => Stables.First(s => s.Id == id);
    void StableEvent(ResultStore db, int id, string kind, int? person = null, int? other = null, string note = "", long? segment = null) =>
        db.Run("INSERT INTO state_stable_event(stable_id,event_date,kind,person_id,other_id,note,segment_id) VALUES($1,$2,$3,$4,$5,$6,$7)", id, Day(Today), kind, person, other, note, segment);
    /// <summary>Roles besides the leader. They say who somebody is, and don't change any calculation yet.</summary>
    public static IReadOnlyList<string> StableRoles { get; } = ["Second-in-command", "Enforcer"];
    string? TakenStable(string name, int? but = null) => Stables.Any(s => s.Id != but && s.Ended == null && s.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase)) ? "You already have a stable with that name." : null;

    public string? CreateStable(string name)
    {
        if ((BadName(name) ?? TakenStable(name)) is { } bad) return bad;
        return Change(db =>
        {
            int id = Int(db.Read("SELECT max(stable_id)+1 FROM state_stable")[0][0]);
            db.Run("INSERT INTO state_stable(stable_id,promotion_id,name,formed_date) VALUES($1,$2,$3,$4)", id, Promotion.Id, name.Trim(), Day(Today));
            StableEvent(db, id, "Formed", note: name.Trim());
        });
    }
    public string? RenameStable(int id, string name)
    {
        if ((BadName(name) ?? TakenStable(name, id)) is { } bad) return bad;
        var s = StableById(id);
        return s.Name == name.Trim() ? null : Change(db => { db.Run("UPDATE state_stable SET name=$1 WHERE stable_id=$2", name.Trim(), id); StableEvent(db, id, "Renamed", note: $"{s.Name} became {name.Trim()}"); });
    }
    public string? AddMember(int id, int person)
    {
        var s = StableById(id);
        if (s.Ended != null) return "This stable has disbanded.";
        if (s.Members.Contains(person)) return $"{PersonName(person)} is already in {s.Name}.";
        if (s.Members.Count >= _cfg.StableMost) return $"A stable can have {_cfg.StableMost} members at most.";
        return Change(db => { db.Run("INSERT INTO state_stable_member(stable_id,person_id,from_date) VALUES($1,$2,$3)", id, person, Day(Today)); StableEvent(db, id, "Joined", person); });
    }
    /// <param name="expelled">They were thrown out, instead of leaving.</param>
    public string? RemoveMember(int id, int person, bool expelled = false)
    {
        var s = StableById(id);
        if (!s.Members.Contains(person)) return $"{PersonName(person)} isn't in {s.Name}.";
        return Change(db =>
        {
            db.Run("UPDATE state_stable_member SET to_date=$1,left_how=$2 WHERE stable_id=$3 AND person_id=$4 AND to_date IS NULL", Day(Today), expelled ? "Expelled" : "Left", id, person);
            if (s.Chosen == person) db.Run("UPDATE state_stable SET chosen_leader_id=NULL WHERE stable_id=$1", id);
            StableEvent(db, id, expelled ? "Expelled" : "Left", person);
        });
    }
    /// <summary>Choose who leads. Null leaves it to the most popular member.</summary>
    public string? SetLeader(int id, int? person)
    {
        var s = StableById(id);
        if (person is { } p && !s.Members.Contains(p)) return $"{PersonName(p)} isn't in {s.Name}.";
        return s.Chosen == person ? null : Change(db => db.Run("UPDATE state_stable SET chosen_leader_id=$1 WHERE stable_id=$2", person, id));
    }
    /// <summary>Give somebody a role, or null to make them a member again. There is one of each, so whoever had it loses it.</summary>
    public string? SetRole(int id, int person, string? role)
    {
        var s = StableById(id);
        if (!s.Members.Contains(person)) return $"{PersonName(person)} isn't in {s.Name}.";
        if (role != null && !StableRoles.Contains(role)) return "There is no such role.";
        if (role != null && s.Leader == person) return $"{PersonName(person)} leads {s.Name}.";
        if (s.Roles.GetValueOrDefault(person) == role) return null;
        return Change(db =>
        {
            db.Run("UPDATE state_stable_member SET role=NULL WHERE stable_id=$1 AND to_date IS NULL AND (person_id=$2 OR role=$3)", id, person, role);
            if (role != null) db.Run("UPDATE state_stable_member SET role=$1 WHERE stable_id=$2 AND person_id=$3 AND to_date IS NULL", role, id, person);
            StableEvent(db, id, role ?? "Member again", person);
        });
    }
    /// <summary>Choose "Face", "Heel" or "Tweener", or null to follow the leader. It never turns any of the members.</summary>
    public string? SetAlignment(int id, string? alignment)
    {
        var s = StableById(id);
        if (alignment is not (null or "Face" or "Heel" or "Tweener")) return "There is no such alignment.";
        if (s.ChosenAlignment == alignment) return null;
        string now = alignment ?? (s.Leader is { } l ? World.Person(l).Disposition : "");
        return Change(db =>
        {
            db.Run("UPDATE state_stable SET alignment=$1 WHERE stable_id=$2", alignment, id);
            if (now != "" && now != s.Alignment) StableEvent(db, id, $"Turned {now.ToLowerInvariant()}");
        });
    }
    /// <summary>How much bigger a name this member counts as next to the others, when the stable is more popular.</summary>
    public double StablePull(Stable s, int person) => _engine.Config.Stables is { } r && s.Members.Count >= r.Fewest && s.Ended == null ? r.Extra(s.Popularity, World.Person(person).Over) : 0;
    /// <summary>Everybody who was still in it on its last day.</summary>
    public IReadOnlyList<int> LastMembers(int id) { var s = StableById(id); return s.Ended is { } end ? Memberships(id).Where(m => m.To == end && m.LeftHow == "Disbanded").Select(m => m.PersonId).Distinct().ToList() : []; }
    /// <summary>Bring a disbanded stable back with the people who were in it at the end. Its reputation starts again at zero.</summary>
    public string? ReformStable(int id)
    {
        var s = StableById(id);
        if (s.Ended == null) return "This stable hasn't disbanded.";
        if (TakenStable(s.Name, id) is { } bad) return bad;
        var who = LastMembers(id);
        return Change(db =>
        {
            db.Run("UPDATE state_stable SET ended_date=NULL,reputation=0,seen_date=NULL WHERE stable_id=$1", id);
            foreach (int p in who) db.Run("INSERT INTO state_stable_member(stable_id,person_id,from_date) VALUES($1,$2,$3)", id, p, Day(Today));
            StableEvent(db, id, "Re-formed");
        });
    }
    public string? DisbandStable(int id)
    {
        var s = StableById(id);
        if (s.Ended != null) return "This stable has already disbanded.";
        return Change(db =>
        {
            db.Run("UPDATE state_stable_member SET to_date=$1,left_how='Disbanded' WHERE stable_id=$2 AND to_date IS NULL", Day(Today), id);
            db.Run("UPDATE state_stable SET ended_date=$1 WHERE stable_id=$2", Day(Today), id);
            StableEvent(db, id, "Disbanded");
        });
    }
    /// <summary>Write down who leads each stable whenever that changes, also when it only changed because somebody became more popular.</summary>
    void NoteLeaders(ResultStore db)
    {
        foreach (var s in Stables.Where(s => s.Ended == null && s.Leader != null))
            if ((db.Read("SELECT person_id FROM state_stable_event WHERE stable_id=$1 AND kind='Leader' ORDER BY event_id DESC LIMIT 1", s.Id) is [[{ } last]] ? Int(last) : 0) != s.Leader) StableEvent(db, s.Id, "Leader", s.Leader);
    }
    public IReadOnlyList<Membership> Memberships(int id)
    {
        using var db = new ResultStore(Path);
        return db.Read("SELECT person_id,from_date,to_date,left_how FROM state_stable_member WHERE stable_id=$1 ORDER BY member_id", id).Select(r => new Membership(Int(r[0]), MaybeDay(r[1]), MaybeDay(r[2]), Text(r[3]))).ToList();
    }
    public IReadOnlyList<Happening> StableEvents(int id)
    {
        using var db = new ResultStore(Path);
        return db.Read("SELECT event_date,kind,note,person_id,other_id FROM state_stable_event WHERE stable_id=$1 ORDER BY event_id DESC", id)
            .Select(r => new Happening(Day(r[0]), Text(r[1]), Text(r[2]) != "" ? Text(r[2]) : r[4] != null ? $"{PersonName(Int(r[3]))} turned on {PersonName(Int(r[4]))}" : r[3] != null ? PersonName(Int(r[3])) : "")).ToList();
    }

    // ----- What a show writes -----
    /// <summary>Belts, pairs and betrayals from a finished show. Part of the same step as its results.</summary>
    void RecordGroups(ResultStore db, ShowInfo show, ShowRun run, IReadOnlyDictionary<string, long> ids)
    {
        string date = Day(show.Date);
        var reigns = Belts.ToDictionary(b => b.Id, b => b.Reign);
        foreach (var d in run.Segments.Where(d => d.Happened))
        {
            if (d.Outcome is { } o)
            {
                foreach (var side in o.Booking.Sides) CountPair(db, side.Select(w => w.Id).ToList(), date);
                if (o.Title is { } t) RecordTitle(db, show, t, run.Method(o), ids[d.Booked.Key], reigns);
                if (o.Scene is { Plan.Scene: PostScene.WinnersSplit or PostScene.LosersSplit or PostScene.WinnerTurns or PostScene.LoserTurns } after) { var (lead, other) = MatchEngine.Cast(o.Booking, after.Plan); Betrayed(db, lead, other, ids[d.Booked.Key]); }
            }
            else if (d.Angle is { Segment: { Type: SegmentType.Betrayal } turn }) Betrayed(db, turn.Lead, turn.Other, ids[d.Booked.Key]);
        }
        RecordReputation(db, show, run);
    }

    void RecordTitle(ResultStore db, ShowInfo show, TitleOutcome t, string how, long segment, Dictionary<int, long?> reigns)
    {
        string date = Day(show.Date);
        int id = t.Before.Id;
        db.Run("UPDATE state_title SET image=$1 WHERE title_id=$2", t.After.Image, id);
        db.Run("UPDATE state_segment SET title_id=$1 WHERE segment_id=$2 AND EXISTS(SELECT 1 FROM titles WHERE title_id=$1)", id, segment);
        db.Run("INSERT INTO state_title_match VALUES($1,$2,$3,$4,$5,$6,$7)", segment, id, reigns[id], date, t.Result.ToString(), t.Before.Image, t.After.Image);
        if (t.Result == TitleResult.Defense) db.Run("UPDATE state_reign SET defenses=defenses+1 WHERE reign_id=$1", reigns[id]);
        if (t.Result != TitleResult.Change) return;
        if (reigns[id] is { } over) db.Run("UPDATE state_reign SET lost_date=$1,lost_how=$2,lost_show=$3,lost_segment_id=$4 WHERE reign_id=$5", date, $"Lost to {PeopleNames(t.After.Holders)} ({how})", show.Name, segment, over);
        reigns[id] = AddReign(db, id, t.Before.Name, t.After.Holders, date, t.Before.IsVacant ? $"Won the vacant title ({how})" : $"Beat {PeopleNames(t.Before.Holders)} ({how})", show.Name, segment);
    }

    /// <summary>Someone turned on a partner or a stablemate. What that means for morale and alliances comes in a later version, but it is remembered from now on.</summary>
    void Betrayed(ResultStore db, IReadOnlyList<Worker> lead, IReadOnlyList<Worker> other, long segment)
    {
        foreach (var a in lead) foreach (var b in other)
        {
            foreach (var s in World.Stables.Where(s => s.Members.Contains(a.Id) && s.Members.Contains(b.Id))) StableEvent(db, s.Id, "Betrayal", a.Id, b.Id, segment: segment);
            if (TeamFor(a.Id, b.Id) is { Status: not TeamStatus.Split } team) TeamEvent(db, team.Id, "Betrayal", $"{a.Name} turned on {b.Name}", person: a.Id, other: b.Id, segment: segment);
        }
    }

    /// <summary>What a stable did together on one show. Only counts when at least two of them were on the same side, because what one of them does alone already moves that person.</summary>
    void RecordReputation(ResultStore db, ShowInfo show, ShowRun run)
    {
        if (_engine.Config.Stables is not { } r) return;
        foreach (var s in World.Stables.Where(s => s.Members.Count >= r.Fewest))
        {
            bool Two(IEnumerable<Worker> who) => who.Select(w => w.Id).Distinct().Count(s.Members.Contains) >= 2;
            double moved = 0;
            bool seen = false;
            foreach (var d in run.Segments.Where(d => d.Happened))
            {
                if (d.Outcome is { Booking: var bk } o)
                {
                    var side = bk.Sides.FirstOrDefault(Two);
                    if (side != null) { seen = true; if (bk.HasWinner) moved += ReferenceEquals(side, bk.Winners) ? r.Win : -r.Loss; }
                    var help = bk.HasWinner ? bk.Winners.Concat(bk.Finish == Finish.Interference ? bk.Interferers : []).ToList() : [];
                    if (Two(help)) { seen = true; if (o.Title is { Result: TitleResult.Change } && bk.Winners.Any(w => s.Members.Contains(w.Id))) moved += r.Title; }
                }
                else if (d.Angle is { } a && (Two(a.Segment.Lead) || Two(a.Segment.Other)) && a.Segment.Type != SegmentType.Betrayal) { seen = true; moved += a.Result.Rating >= r.GoodFrom ? r.GoodAngle : a.Result.Rating < r.BadBelow ? -r.BadAngle : 0; }
            }
            if (seen) db.Run("UPDATE state_stable SET reputation=$1,seen_date=$2 WHERE stable_id=$3", r.Moved(s.Reputation, moved), Day(show.Date), s.Id);
        }
    }

    /// <summary>Once a week: titles nobody defends lose a little, champions who keep winning or losing move theirs, and stables that weren't seen together are slowly forgotten.</summary>
    void RecordWeek(ResultStore db, DateOnly day)
    {
        var t = _cfg.Titles;
        var recent = _past.Where(p => p.Date >= day.AddDays(-t.BookedDays)).ToList();
        foreach (var b in Belts.Where(b => b is { Status: BeltStatus.Active, IsVacant: false }))
        {
            double image = b.Image;
            void Move(string kind, double change, string note)
            {
                double next = Math.Clamp(image + change, 0, 100);
                if (next == image) return;
                TitleEvent(db, b.Id, kind, image, next, note, b.Reign, false, day);
                image = next;
            }
            bool late = b.Due is { } due && day > due;
            if (late) Move("Not defended", -t.Idle, $"Fans have waited for a match for it since {b.Due!.Value.ToString("MMMM d", CultureInfo.InvariantCulture)}");
            var seen = recent.Where(p => p.Sides.Any(s => b.Holders.Any(s.Contains))).ToList();
            if (seen.Count >= t.BookedFewest)
            {
                double share = seen.Average(p => !p.HadWinner ? .5 : b.Holders.Any(p.Winners.Contains) ? 1 : 0);
                string note = $"{PeopleNames(b.Holders)} won {share * 100:F0}% of {seen.Count} matches in {t.BookedDays} days";
                if (share >= t.BookedStrong && !late) Move("Strong champion", t.Eased(image, t.BookedUp), note);
                else if (share <= t.BookedWeak) Move("Weak champion", -t.BookedDown, note);
            }
            if (image != b.Image) db.Run("UPDATE state_title SET image=$1 WHERE title_id=$2", image, b.Id);
        }
        if (_engine.Config.Stables is { } r)
            db.Run("UPDATE state_stable SET reputation=CASE WHEN reputation>0 THEN max(0,reputation-$1) ELSE min(0,reputation+$1) END WHERE ended_date IS NULL AND reputation<>0 AND COALESCE(seen_date,'')<$2", r.Drift, Day(day.AddDays(-7)));
    }

    // ----- One timeline -----
    /// <summary>
    /// Everything that happened to titles, tag teams, stables and feuds between two days, in order. It only reads the records above, so nothing is kept twice. This is what the news and recaps will use, and they should only ever ask for what is public.
    /// </summary>
    public IReadOnlyList<Story> Timeline(DateOnly from, DateOnly to, bool publicOnly = true)
    {
        using var db = new ResultStore(Path);
        var all = new List<Story>();
        static List<int> Ids(object? csv) => csv is string s ? s.Split(',').Select(int.Parse).ToList() : [];
        void Add(IEnumerable<object?[]> rows, StorySubject what) => all.AddRange(rows.Select(r => new Story(Day(r[0]), what, Convert.ToInt64(r[1], CultureInfo.InvariantCulture), Text(r[2]), Text(r[3]), Ids(r[4]), Text(r[5]), Text(r[6]), r[7] == null ? null : Convert.ToInt64(r[7], CultureInfo.InvariantCulture), Int(r[8]) == 1)));
        string a = Day(from), b = Day(to);
        Add(db.Read("SELECT r.won_date,r.title_id,r.title_name,'New champion',(SELECT group_concat(person_id) FROM state_reign_holder h WHERE h.reign_id=r.reign_id),r.won_how,NULL,r.won_segment_id,1 FROM state_reign r WHERE r.won_date BETWEEN $1 AND $2 ORDER BY r.reign_id", a, b), StorySubject.Title);
        Add(db.Read("SELECT e.event_date,e.title_id,t.name,e.kind,(SELECT group_concat(person_id) FROM state_reign_holder h WHERE h.reign_id=e.reign_id),e.note,e.reason,NULL,e.is_public FROM state_title_event e JOIN state_title t USING(title_id) WHERE e.event_date BETWEEN $1 AND $2 ORDER BY e.event_id", a, b), StorySubject.Title);
        Add(db.Read("SELECT e.event_date,e.team_id,t.name,e.kind,CASE WHEN e.person_id IS NULL THEN t.person_a_id||','||t.person_b_id ELSE e.person_id||','||e.other_id END,e.note,e.reason,e.segment_id,e.is_public FROM state_team_event e JOIN state_team t USING(team_id) WHERE e.event_date BETWEEN $1 AND $2 ORDER BY e.event_id", a, b), StorySubject.TagTeam);
        Add(db.Read("SELECT e.event_date,e.stable_id,s.name,e.kind,CASE WHEN e.other_id IS NOT NULL THEN e.person_id||','||e.other_id WHEN e.person_id IS NOT NULL THEN ''||e.person_id ELSE (SELECT group_concat(person_id) FROM state_stable_member m WHERE m.stable_id=e.stable_id AND COALESCE(m.from_date,'')<=e.event_date AND (m.to_date IS NULL OR m.to_date>=e.event_date)) END,e.note,e.reason,e.segment_id,e.is_public FROM state_stable_event e JOIN state_stable s USING(stable_id) WHERE e.event_date BETWEEN $1 AND $2 ORDER BY e.event_id", a, b), StorySubject.Stable);
        Add(db.Read("SELECT e.event_date,e.feud_id,f.name,CASE WHEN e.heat_change>0 THEN 'Feud heated up' ELSE 'Feud cooled down' END,(SELECT group_concat(person_id) FROM state_feud_participant p WHERE p.feud_id=e.feud_id),COALESCE(e.note,''),NULL,e.segment_id,1 FROM state_feud_event e JOIN state_feud f USING(feud_id) WHERE e.event_date BETWEEN $1 AND $2 ORDER BY e.event_id", a, b), StorySubject.Feud);
        return all.Where(s => s.IsPublic || !publicOnly).Select(s => publicOnly && s.Reason != "" && !KnownReason(s.Reason) ? s with { Reason = "" } : s).OrderBy(s => s.Date).ToList();
    }
}
