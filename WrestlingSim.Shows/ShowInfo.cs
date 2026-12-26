using System.Globalization;
using Microsoft.Data.Sqlite;

namespace WrestlingSim.Shows;

/// <summary>One show the player can book, and how much time it gives them.</summary>
public sealed record ShowInfo
{
    /// <summary>"tv4" or "event3".</summary>
    public required string Id { get; init; }
    public required int PromotionId { get; init; }
    public required string Promotion { get; init; }
    public required string Name { get; init; }
    public required bool IsEvent { get; init; }
    public required string When { get; init; }
    public required DateOnly Date { get; init; }
    public required double AirMinutes { get; init; }
    /// <summary>Time left for segments once commercials are taken out.</summary>
    public required double Minutes { get; init; }
    public required double Overrun { get; init; }
    public required int FewestMatches { get; init; }
    public required double Importance { get; init; }
    /// <summary>"Prime time television" or "Major event".</summary>
    public string Kind { get; init; } = "";
    /// <summary>The channel it is on, when it is on television.</summary>
    public string Network { get; init; } = "";
    /// <summary>The date of one particular week's show. Empty for a show that isn't part of a longer game.</summary>
    public string Edition { get; init; } = "";
    /// <summary>What the dice go by, so next week's show doesn't roll the same luck again.</summary>
    public string LuckId => Edition == "" ? Id : $"{Id}@{Edition}";
    public int Number => int.Parse(Id.AsSpan(IsEvent ? 5 : 2), CultureInfo.InvariantCulture);
    public double Breaks => AirMinutes - Minutes;

    /// <summary>"Monday, April 7, 1997"</summary>
    public static string LongDate(DateOnly d) => d.ToString("dddd, MMMM d, yyyy", CultureInfo.InvariantCulture);
    public static string ShortDate(DateOnly d) => d.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture);
    /// <summary>The same show on a day of its own.</summary>
    public ShowInfo On(DateOnly date) => this with { Date = date, Edition = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), When = LongDate(date) };
}

/// <summary>What the database knows about a promotion on the first day. Anything it doesn't know is empty, never guessed.</summary>
public sealed record PromotionFacts(string Owner, string Size, long? Money, int? PublicImage, int Workers, int Wrestlers, int Staff, IReadOnlyList<TitleFact> Titles);
public sealed record TitleFact(string Name, string Champion);

/// <summary>Every promotion with shows, and the shows it runs.</summary>
public sealed class ShowCatalog
{
    public sealed record PromotionShows(int Id, string Code, string Name, IReadOnlyList<ShowInfo> Shows)
    {
        public PromotionFacts? Facts { get; init; }
        public IEnumerable<ShowInfo> Television => Shows.Where(s => !s.IsEvent);
        public IEnumerable<ShowInfo> Events => Shows.Where(s => s.IsEvent);
    }
    /// <summary>The first day of the scenario.</summary>
    public DateOnly Start { get; private init; }
    public IReadOnlyList<PromotionShows> Promotions { get; private init; } = [];
    public ShowInfo Find(string promotion, string id) => Promotions.First(p => p.Code == promotion).Shows.First(s => s.Id == id);

    /// <summary>The database gives the month of an event but not the day. EWR held every event on the last Sunday of its month, so this does too.</summary>
    public static DateOnly EventDay(int year, int month)
    {
        var d = new DateOnly(year, month, DateTime.DaysInMonth(year, month));
        while (d.DayOfWeek != DayOfWeek.Sunday) d = d.AddDays(-1);
        return d;
    }

    public static ShowCatalog Load(string scenario, ShowConfig cfg)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = scenario, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        db.Open();
        List<object[]> Rows(string sql)
        {
            using var c = db.CreateCommand(); c.CommandText = sql; using var r = c.ExecuteReader();
            var all = new List<object[]>(); while (r.Read()) { var row = new object[r.FieldCount]; r.GetValues(row); all.Add(row); }
            return all;
        }
        var start = Rows("SELECT value FROM schema_info WHERE key='scenario_start'") is [[string day0]] && DateOnly.TryParseExact(day0, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var first) ? first
            : throw new InvalidDataException("The database doesn't say when the game starts.");
        var list = new List<PromotionShows>();
        foreach (var p in Rows("SELECT promotion_id,abbreviation,name FROM promotions WHERE promotion_id IN (SELECT promotion_id FROM tv_shows) AND abbreviation IS NOT NULL ORDER BY promotion_id"))
        {
            int id = Convert.ToInt32(p[0]); string code = (string)p[1];
            var tv = Rows($"SELECT tv_id,tv_shows.name,day_of_week,daypart_code,COALESCE(networks.name,'') FROM tv_shows LEFT JOIN networks USING(network_id) WHERE promotion_id={id}");
            // The promotion's main show is the one in the best time slot.
            object? main = tv.OrderBy(t => "PEL".IndexOf((string)t[3], StringComparison.Ordinal)).Select(t => t[0]).FirstOrDefault();
            var shows = tv.OrderBy(t => t[0] != main).ThenBy(t => "PEL".IndexOf((string)t[3], StringComparison.Ordinal)).Select(t =>
            {
                var slot = cfg.Tv[(string)t[3]];
                string day = (string)t[2];
                var weekday = Enum.Parse<DayOfWeek>(day);
                return new ShowInfo
                {
                    Id = $"tv{t[0]}", PromotionId = id, Promotion = code, Name = (string)t[1], IsEvent = false, When = $"{day}, {slot.Label.ToLowerInvariant()}", Date = start.AddDays(((int)weekday - (int)start.DayOfWeek + 7) % 7), Kind = slot.Label, Network = (string)t[4],
                    AirMinutes = slot.AirMinutes, Minutes = Math.Round(slot.AirMinutes * (1 - cfg.TvCommercials)), Overrun = cfg.TvOverrun, FewestMatches = slot.FewestMatches,
                    Importance = cfg.ImportanceByName.GetValueOrDefault((string)t[1], t[0] == main ? cfg.ImportanceMainTv : cfg.ImportanceOtherTv)
                };
            }).ToList();
            // Months that have already passed on the first day come round next year.
            shows.AddRange(Rows($"SELECT event_id,name,month FROM events WHERE promotion_id={id} ORDER BY (month+{12 - start.Month})%12,event_id").Select(t =>
            {
                int month = Convert.ToInt32(t[2]);
                var date = EventDay(start.Year, month) is var soon && soon >= start ? soon : EventDay(start.Year + 1, month);
                return new ShowInfo
                {
                    Id = $"event{t[0]}", PromotionId = id, Promotion = code, Name = (string)t[1], IsEvent = true, When = $"{CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(month)}, {cfg.Event.Label.ToLowerInvariant()}", Date = date, Kind = cfg.Event.Label,
                    AirMinutes = cfg.Event.AirMinutes, Minutes = cfg.EventMinutes, Overrun = cfg.EventOverrun, FewestMatches = cfg.Event.FewestMatches,
                    Importance = cfg.ImportanceByName.GetValueOrDefault((string)t[1], cfg.ImportanceEvent)
                };
            }));
            string Text(string sql) => Rows(sql) is [[string s, ..], ..] ? s : "";
            long Count(string sql) => Convert.ToInt64(Rows(sql)[0][0]);
            var row = Rows($"SELECT initial_cash,initial_public_image_pct FROM promotions WHERE promotion_id={id}")[0];
            var titles = Rows($"SELECT t.name,COALESCE(p.ring_name,m.name,'') FROM titles t LEFT JOIN people p ON p.person_id=t.initial_champion_person_id LEFT JOIN teams m ON m.team_id=t.initial_champion_team_id WHERE t.promotion_id={id} ORDER BY t.prestige_raw DESC,t.title_id");
            var facts = new PromotionFacts(Text($"SELECT ring_name FROM staff_assignments s JOIN people USING(person_id) JOIN lk_staff_role r ON r.code=s.role_code WHERE r.label='Owner' AND s.promotion_id={id}"),
                Text($"SELECT z.label FROM promotions p JOIN lk_promotion_size z ON z.code=p.size_code WHERE p.promotion_id={id} AND z.status='confirmed'"),
                row[0] is DBNull ? null : Convert.ToInt64(row[0]), row[1] is DBNull ? null : Convert.ToInt32(row[1]), (int)Count($"SELECT count(DISTINCT person_id) FROM contracts WHERE promotion_id={id}"),
                (int)Count($"SELECT count(DISTINCT person_id) FROM contracts WHERE promotion_id={id} AND position_code BETWEEN 1 AND 6"), (int)Count($"SELECT count(*) FROM staff_assignments WHERE promotion_id={id}"), titles.Select(t => new TitleFact((string)t[0], (string)t[1])).ToList());
            list.Add(new(id, code, (string)p[2], shows) { Facts = facts });
        }
        return new() { Start = start, Promotions = list };
    }
}
