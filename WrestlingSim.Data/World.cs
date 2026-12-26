using Microsoft.Data.Sqlite;
using WrestlingSim.Engine;

namespace WrestlingSim.Data;

/// <summary>A tag team or a stable, with its leader first when it has one.</summary>
public sealed record Group(string Name, IReadOnlyList<int> Members, int? Leader = null)
{
    public int Id { get; init; }
    /// <summary>An inactive team keeps its name when the two wrestle together, but isn't listed.</summary>
    public bool Active { get; init; } = true;
    /// <summary>How long a tag team has been together, 0 to 100. It goes up with every match as a pair.</summary>
    public double Experience { get; init; }
    /// <summary>How many of a team's matches the staff has seen.</summary>
    public int Seen { get; init; }
    /// <summary>What a stable did together lately, from the reputation rules.</summary>
    public double Reputation { get; init; }
    public string? Finisher { get; init; }
    /// <summary>"Impact", "Top Rope" or "Submission". Null when nobody has said so.</summary>
    public string? Style { get; init; }
}

/// <summary>The starting world, read from the scenario database. Never writes to it.</summary>
public sealed class World
{
    public Dictionary<string, List<Worker>> Rosters { get; private set; } = [];
    public Dictionary<int, Worker> Workers { get; private set; } = [];
    /// <summary>Managers and other people who appear on television but don't wrestle, such as Vince McMahon. They can be in interviews and angles, never in a match.</summary>
    public Dictionary<int, Worker> Talent { get; private set; } = [];
    public Dictionary<string, List<Worker>> TalentRosters { get; private set; } = [];
    public bool Knows(int id) => Workers.ContainsKey(id) || Talent.ContainsKey(id);

    /// <summary>The same world with some people changed, such as after a show. This one stays as it was.</summary>
    public World With(IEnumerable<Worker> changed)
    {
        var now = changed.ToDictionary(w => w.Id);
        Worker New(Worker w) => now.GetValueOrDefault(w.Id, w);
        var next = (World)MemberwiseClone();
        next.Workers = Workers.ToDictionary(x => x.Key, x => New(x.Value)); next.Talent = Talent.ToDictionary(x => x.Key, x => New(x.Value));
        next.Rosters = Rosters.ToDictionary(x => x.Key, x => x.Value.Select(New).ToList()); next.TalentRosters = TalentRosters.ToDictionary(x => x.Key, x => x.Value.Select(New).ToList());
        return next;
    }

    public Worker Person(int id) => Workers.TryGetValue(id, out var w) ? w : Talent[id];
    /// <summary>Every tag team, by name. Someone can be in several.</summary>
    public IReadOnlyList<Group> Teams { get; private set; } = [];
    public IReadOnlyList<Group> Stables { get; private set; } = [];
    /// <summary>Matches wrestled together by pairs who aren't a team, by the two ids, lowest first.</summary>
    IReadOnlyDictionary<(int, int), double> _together = new Dictionary<(int, int), double>();
    Dictionary<(int, int), Group> _teamOf = [];

    /// <summary>The same people in these teams and stables. Used by a longer game, where the player changes them.</summary>
    public World WithGroups(IEnumerable<Group> teams, IEnumerable<Group> stables, IReadOnlyDictionary<(int, int), double>? together = null)
    {
        var next = (World)MemberwiseClone();
        next.SetGroups(teams, stables, together);
        return next;
    }

    void SetGroups(IEnumerable<Group> teams, IEnumerable<Group> stables, IReadOnlyDictionary<(int, int), double>? together)
    {
        static List<Group> ByName(IEnumerable<Group> g) => g.OrderBy(x => x.Name.StartsWith("The ") ? x.Name[4..] : x.Name, StringComparer.OrdinalIgnoreCase).ToList();
        (Teams, Stables, _together) = (ByName(teams), ByName(stables), together ?? _together);
        _teamOf = [];
        foreach (var t in Teams.Where(t => t.Members.Count == 2).OrderByDescending(t => t.Active).ThenBy(t => t.Id)) _teamOf.TryAdd(Key(t.Members[0], t.Members[1]), t);
        _stablemates = Stables.SelectMany(g => g.Members.SelectMany((a, i) => g.Members.Skip(i + 1).Select(b => Key(a, b)))).ToHashSet();
    }
    public Dictionary<string, double> TopOver { get; } = [];
    public Dictionary<string, int> WeeklyShows { get; } = [];
    /// <summary>Each wrestler's signature moves by name, first choice first.</summary>
    public Dictionary<int, List<(string Name, string Type)>> Finishers { get; } = [];
    readonly Dictionary<(int, int), string> _relationships = [];
    /// <summary>Teams the game started with. Their shared past is part of the hidden chemistry, which never changes in a save.</summary>
    readonly HashSet<(int, int)> _partners = [];
    HashSet<(int, int)> _stablemates = [];

    static (int, int) Key(int a, int b) => (Math.Min(a, b), Math.Max(a, b));

    static IEnumerable<SqliteDataReader> Rows(SqliteConnection db, string sql)
    {
        using var c = db.CreateCommand();
        c.CommandText = sql;
        using var r = c.ExecuteReader();
        while (r.Read()) yield return r;
    }

    public static World Load(string path)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        db.Open();
        var w = new World();
        foreach (var r in Rows(db, "SELECT abbreviation,reference_over FROM audience_profile JOIN promotions USING(promotion_id)")) w.TopOver[r.GetString(0)] = r.GetDouble(1);
        foreach (var r in Rows(db, "SELECT abbreviation,count(*) FROM tv_shows JOIN promotions USING(promotion_id) GROUP BY 1")) w.WeeklyShows[r.GetString(0)] = r.GetInt32(1);
        Dictionary<int, HashSet<string>> traits = [];
        foreach (var r in Rows(db, "SELECT person_id,name FROM person_traits JOIN lk_trait USING(trait_id)"))
        {
            if (!traits.TryGetValue(r.GetInt32(0), out var set)) traits[r.GetInt32(0)] = set = [];
            set.Add(r.GetString(1));
        }
        Dictionary<int, List<string>> finishers = [];
        foreach (var r in Rows(db, "SELECT person_id,primary_type,name FROM person_finishers JOIN moves USING(move_id) ORDER BY person_id,slot"))
        {
            if (!finishers.TryGetValue(r.GetInt32(0), out var list)) finishers[r.GetInt32(0)] = list = [];
            list.Add(r.GetString(1));
            if (!w.Finishers.TryGetValue(r.GetInt32(0), out var moves)) w.Finishers[r.GetInt32(0)] = moves = [];
            moves.Add((r.GetString(2), r.GetString(1)));
        }
        foreach (var r in Rows(db, """
            SELECT p.person_id,p.ring_name,p.age_at_start,p.weight_class,s.brawling,s.technical,s.speed,s.stiffness,s.selling,s.over,s.charisma,s.behaviour,
                   COALESCE(c.disposition,p.default_disposition),pr.abbreviation,h.psychology,h.stamina,h.experience,h.consistency,h.base_condition,s.attitude,
                   EXISTS(SELECT 1 FROM contracts z WHERE z.person_id=p.person_id AND z.creative_control=1),
                   COALESCE(c.position_code,p.default_position,0),ch.work_ethic,ch.professionalism,EXISTS(SELECT 1 FROM person_roles ro WHERE ro.person_id=p.person_id AND ro.role='Wrestler'),COALESCE(p.gender,'')
            FROM people p JOIN worker_stats s USING(person_id) JOIN worker_hidden h USING(person_id) JOIN worker_character ch USING(person_id)
            LEFT JOIN contracts c ON c.person_id=p.person_id AND c.slot=1 LEFT JOIN promotions pr ON pr.promotion_id=c.promotion_id
            WHERE p.is_prospect=0 AND (c.position_code IN (25,50) OR EXISTS(SELECT 1 FROM person_roles ro WHERE ro.person_id=p.person_id AND ro.role='Wrestler')) ORDER BY p.person_id
            """))
        {
            int id = r.GetInt32(0);
            var x = new Worker
            {
                Id = id, Name = r.GetString(1), Age = r.GetInt32(2), WeightClass = r.GetString(3), Brawling = r.GetDouble(4), Technical = r.GetDouble(5), Speed = r.GetDouble(6),
                Stiffness = r.GetDouble(7), Selling = r.GetDouble(8), Over = r.GetDouble(9), Charisma = r.GetDouble(10), Behaviour = r.GetDouble(11), Attitude = r.GetDouble(19), CreativeControl = r.GetInt64(20) == 1, Position = r.GetInt32(21), IsWoman = r.GetString(25) == "Female", WorkEthic = r.GetDouble(22), Professionalism = r.GetDouble(23), Disposition = r.GetString(12),
                Hidden = new(r.GetDouble(14), r.GetDouble(15), r.GetDouble(16), r.GetDouble(17)), Condition = r.GetDouble(18),
                Traits = traits.GetValueOrDefault(id) ?? [], FinisherTypes = finishers.GetValueOrDefault(id) ?? []
            };
            bool wrestles = r.GetInt64(24) == 1;
            (wrestles ? w.Workers : w.Talent)[id] = x;
            if (r.IsDBNull(13)) continue;
            var rosters = wrestles ? w.Rosters : w.TalentRosters;
            if (!rosters.TryGetValue(r.GetString(13), out var roster)) rosters[r.GetString(13)] = roster = [];
            roster.Add(x);
        }
        foreach (var r in Rows(db, "SELECT person_a_id,person_b_id,label FROM relationships JOIN lk_relationship_type ON code=type_code WHERE label IS NOT NULL"))
            w._relationships[Key(r.GetInt32(0), r.GetInt32(1))] = r.GetString(2);
        foreach (var r in Rows(db, "SELECT a.person_id,b.person_id FROM team_members a JOIN team_members b ON a.team_id=b.team_id AND a.person_id<b.person_id")) w._partners.Add(Key(r.GetInt32(0), r.GetInt32(1)));
        // Databases from before version 0.11 don't say which teams are active, so there everyone is.
        bool status = Rows(db, "SELECT name FROM sqlite_master WHERE name='team_status'").Any();
        List<Group> Groups(string sql, Func<SqliteDataReader, Group> make)
        {
            var all = new Dictionary<int, (Group Group, List<int> Who)>();
            foreach (var r in Rows(db, sql))
            {
                if (!w.Knows(r.GetInt32(1))) continue;
                if (!all.TryGetValue(r.GetInt32(0), out var g)) all[r.GetInt32(0)] = g = (make(r) with { Id = r.GetInt32(0) }, []);
                g.Who.Add(r.GetInt32(1));
            }
            return all.Values.Select(g => g.Group with { Members = g.Who.OrderByDescending(id => id == g.Group.Leader).ToList() }).ToList();
        }
        string? Text(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
        w.SetGroups(
            Groups($"""
                SELECT t.team_id,m.person_id,t.name,t.finisher_name,v.primary_type,COALESCE(t.popularity_raw,0),{(status ? "COALESCE(a.active,1)" : "1")}
                FROM teams t JOIN team_members m USING(team_id) LEFT JOIN moves v ON lower(v.name)=lower(t.finisher_name) AND v.primary_type IN ('Impact','Top Rope','Submission') {(status ? "LEFT JOIN team_status a USING(team_id)" : "")} ORDER BY t.team_id,m.slot
                """, r => new(r.GetString(2), []) { Finisher = Text(r, 3), Style = Text(r, 4), Experience = r.GetDouble(5), Seen = (int)(r.GetDouble(5) / 10), Active = r.GetInt64(6) == 1 }),
            Groups("SELECT s.stable_id,m.person_id,s.name,s.leader_person_id FROM stables s JOIN stable_members m USING(stable_id) JOIN people p USING(person_id) ORDER BY s.stable_id,p.ring_name", r => new(r.GetString(2), [], r.IsDBNull(3) ? null : r.GetInt32(3))), null);
        return w;
    }

    public string? HomeOf(Worker w) => Rosters.FirstOrDefault(r => r.Value.Any(x => x.Id == w.Id)).Key;

    public double TrueChemistry(Worker a, Worker b, EngineConfig cfg, string saveSeed, int meetings = 0) =>
        Chemistry.TrueValue(a, b, cfg, saveSeed, _relationships.GetValueOrDefault(Key(a.Id, b.Id)), _partners.Contains(Key(a.Id, b.Id)), meetings);

    static IEnumerable<(Worker, Worker)> Pairs(IReadOnlyList<Worker> s) => s.SelectMany((a, i) => s.Skip(i + 1).Select(b => (a, b)));

    /// <summary>Average hidden chemistry across every pair of opponents.</summary>
    public double OpponentChemistry(IReadOnlyList<IReadOnlyList<Worker>> sides, EngineConfig cfg, string saveSeed) =>
        sides.SelectMany((s, i) => sides.Skip(i + 1).SelectMany(o => s.SelectMany(a => o.Select(b => TrueChemistry(a, b, cfg, saveSeed))))).Average();

    public Bond BondOf(Worker a, Worker b) => _relationships.GetValueOrDefault(Key(a.Id, b.Id)) switch
    {
        "Blood Relative" => Bond.Family, "Couple" => Bond.Couple, "Loyalty" => Bond.Loyal, "Friends" => Bond.Friends, "Enemies" => Bond.Enemies, _ => Bond.None
    };

    /// <summary>Every friendship, family tie and grudge among these people.</summary>
    public IReadOnlyDictionary<(int, int), Bond> Bonds(IReadOnlyList<Worker> people) =>
        Pairs(people).Select(p => (Key: Key(p.Item1.Id, p.Item2.Id), Bond: BondOf(p.Item1, p.Item2))).Where(x => x.Bond != Bond.None).ToDictionary(x => x.Key, x => x.Bond);

    double Closeness(Worker a, Worker b, EngineConfig cfg)
    {
        var (t, k) = (cfg.Teams, Key(a.Id, b.Id));
        return BondOf(a, b) == Bond.Enemies ? cfg.Ewr.Enemies : _teamOf.ContainsKey(k) ? t.Established : _stablemates.Contains(k) ? t.Stablemates : _relationships.ContainsKey(k) ? t.Related : t.Strangers;
    }

    /// <summary>How long these two have been wrestling as a pair, 0 to 100, whether or not they are a team.</summary>
    public double Experience(int a, int b) => Math.Min(100, _teamOf.TryGetValue(Key(a, b), out var t) ? t.Experience : _together.GetValueOrDefault(Key(a, b)));

    /// <summary>
    /// How well partners work together. Up to rules 2.0 that was the same for every listed team. Since then it grows with experience, from where strangers, stablemates and family start.
    /// </summary>
    public double Teamwork(IReadOnlyList<IReadOnlyList<Worker>> sides, EngineConfig cfg) => Partners(sides, (a, b) =>
    {
        if (cfg.Partners is not { } p || BondOf(a, b) == Bond.Enemies) return Closeness(a, b, cfg);
        var (t, k) = (cfg.Teams, Key(a.Id, b.Id));
        return p.Teamwork(_stablemates.Contains(k) ? t.Stablemates : _relationships.ContainsKey(k) ? t.Related : t.Strangers, Experience(a.Id, b.Id));
    });

    /// <summary>The same for how experienced they are together, 0 to 1.</summary>
    public double Familiar(IReadOnlyList<IReadOnlyList<Worker>> sides) => Partners(sides, (a, b) => Experience(a.Id, b.Id) / 100);

    /// <summary>Hidden chemistry between partners. Their history as a team is left out, because experience already counts it.</summary>
    public double PartnerChemistry(IReadOnlyList<IReadOnlyList<Worker>> sides, EngineConfig cfg, string saveSeed) =>
        Partners(sides, (a, b) => cfg.Partners is { } p ? p.Within(Teamwork([[a, b]], cfg), Partnership(a, b, cfg, saveSeed), cfg.Teams.Teamwork) : Partnership(a, b, cfg, saveSeed));

    public double Partnership(IReadOnlyList<Worker> pair, EngineConfig cfg, string saveSeed) => Partnership(pair[0], pair[1], cfg, saveSeed);
    /// <summary>How two people really click as partners. Only the engine may know this.</summary>
    double Partnership(Worker a, Worker b, EngineConfig cfg, string saveSeed) => Chemistry.TrueValue(a, b, cfg, saveSeed, _relationships.GetValueOrDefault(Key(a.Id, b.Id)));

    /// <summary>What the staff makes of two partners, or null when they have never seen them team.</summary>
    /// <param name="more">Matches that aren't counted yet, such as the one that just ended.</param>
    public Impression? Impression(int a, int b, EngineConfig cfg, string saveSeed, int more = 0)
    {
        int seen = _teamOf.TryGetValue(Key(a, b), out var t) ? t.Seen : (int)_together.GetValueOrDefault(Key(a, b));
        return Chemistry.Impress(a, b, Partnership(Person(a), Person(b), cfg, saveSeed), seen + more, cfg, saveSeed);
    }

    /// <summary>The same, but only from what the staff thinks it has seen. Zero for partners nobody has seen team.</summary>
    public double SeenChemistry(IReadOnlyList<IReadOnlyList<Worker>> sides, EngineConfig cfg, string saveSeed) => cfg.Partners is not { } p ? 0 :
        Partners(sides, (a, b) => p.Within(Teamwork([[a, b]], cfg), Impression(a.Id, b.Id, cfg, saveSeed)?.Mean ?? 0, cfg.Teams.Teamwork));

    // ----- Stables -----
    public double StablePopularity(Group stable, StableRules r)
    {
        int lead = stable.Leader ?? stable.Members.OrderByDescending(id => Person(id).Over).First();
        return r.Popularity(Person(lead).Over, stable.Members.Where(id => id != lead).Select(id => Person(id).Over), stable.Reputation);
    }

    /// <summary>These people as the crowd sees them tonight. Someone who appears with a stablemate, and is less popular than the stable, counts as a slightly bigger name.</summary>
    /// <param name="with">Others who are there with them.</param>
    public List<Worker> Together(IReadOnlyList<Worker> side, EngineConfig cfg, IEnumerable<Worker>? with = null)
    {
        if (cfg.Stables is not { } r || side.Count == 0) return side.ToList();
        var there = side.Concat(with ?? []).Select(w => w.Id).ToHashSet();
        var here = Stables.Where(s => s.Members.Count >= r.Fewest && s.Members.Count(there.Contains) >= 2).Select(s => (s.Members, Popularity: StablePopularity(s, r))).ToList();
        return here.Count == 0 ? side.ToList() : side.Select(w => here.Where(s => s.Members.Contains(w.Id)).Select(s => r.Extra(s.Popularity, w.Over)).DefaultIfEmpty(0).Max() is > 0 and var up ? w with { StablePull = up } : w).ToList();
    }

    static double Partners(IReadOnlyList<IReadOnlyList<Worker>> sides, Func<Worker, Worker, double> of)
    {
        var teams = sides.Where(s => s.Count > 1).ToList();
        return teams.Count == 0 ? 0 : teams.Average(s => Pairs(s).Average(p => of(p.Item1, p.Item2)));
    }

    /// <summary>Best link between newcomers and the people they side with, from the teamwork scale. Strangers score a little below zero.</summary>
    public double Link(IEnumerable<Worker> newcomers, IEnumerable<Worker> friends, EngineConfig cfg)
    {
        var f = friends.ToList();
        return newcomers.SelectMany(n => f.Select(x => Closeness(n, x, cfg))).DefaultIfEmpty(0).Max();
    }

    /// <summary>How much sense it makes for newcomers to get involved: helping someone close to them, or going after an enemy.</summary>
    public double Sense(IReadOnlyList<Worker> newcomers, IEnumerable<Worker> helped, IEnumerable<Worker> targets, EngineConfig cfg) =>
        targets.Any(t => newcomers.Any(n => BondOf(n, t) == Bond.Enemies)) ? 1 : Link(newcomers, helped, cfg);

    /// <summary>The team these two are, when they are one. An inactive team still counts.</summary>
    public Group? TeamOf(IReadOnlyList<Worker> side) => side.Count == 2 ? _teamOf.GetValueOrDefault(Key(side[0].Id, side[1].Id)) : null;
    public string? TeamName(IReadOnlyList<Worker> side) => TeamOf(side)?.Name;
    public bool AreStablemates(int a, int b) => _stablemates.Contains(Key(a, b));

    /// <summary>Exact name first, then names containing the text, most popular first.</summary>
    public List<Worker> Find(string text)
    {
        var exact = Workers.Values.Where(w => w.Name.Equals(text.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
        return exact.Count > 0 ? exact : Workers.Values.Where(w => w.Name.Contains(text.Trim(), StringComparison.OrdinalIgnoreCase)).OrderByDescending(w => w.Over).ToList();
    }
}
