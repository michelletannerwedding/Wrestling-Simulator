using System.Globalization;
using WrestlingSim.Data;
using WrestlingSim.Engine;

namespace WrestlingSim.Shows;

/// <summary>How a belt's image moves and what a belt does for its champion. Every number is in show_config.json, Section 14 of the design explains them.</summary>
public sealed record TitleRules
{
    /// <summary>The match rating fans expect: Base, plus this much of the belt's image, plus Main for the main title.</summary>
    public double ExpectBase { get; init; } = 30;
    public double ExpectImage { get; init; } = .5;
    public double ExpectMain { get; init; } = 5;
    public double Quality { get; init; } = .05;
    public double QualityMax { get; init; } = 1.5;
    /// <summary>For a champion who is more popular than the belt, but only when the match was as good as fans expect. A smaller name never costs the belt anything by itself.</summary>
    public double Popular { get; init; } = .02;
    public double PopularMax { get; init; } = .5;
    public double Defense { get; init; } = .15;
    /// <summary>On each successful defense, for every full ReignDays as champion.</summary>
    public double Reign { get; init; } = .05;
    public int ReignDays { get; init; } = 30;
    public double ReignMax { get; init; } = .2;
    public double MatchMax { get; init; } = 2;
    /// <summary>Gains shrink from here on, down to EaseLeast of the full amount at 100.</summary>
    public double EaseFrom { get; init; } = 60;
    public double EaseLeast { get; init; } = .25;
    /// <summary>Once a week: how the champion did over the last BookedDays, with at least BookedFewest matches.</summary>
    public int BookedDays { get; init; } = 60;
    public int BookedFewest { get; init; } = 3;
    public double BookedStrong { get; init; } = .6;
    public double BookedWeak { get; init; } = .4;
    public double BookedUp { get; init; } = .15;
    public double BookedDown { get; init; } = .3;
    /// <summary>How often fans expect a title to be on the line. A belt can have its own number instead, in Belt.DefendDays.</summary>
    public int DefendDays { get; init; } = 30;
    /// <summary>What a belt loses each week after that.</summary>
    public double Idle { get; init; } = .3;
    /// <summary>The most days the clock waits for a champion who is hurt.</summary>
    public int HurtWait { get; init; } = 60;
    /// <summary>How much a match in the first half of a show moves its belt, how much the main event does, and what a major event multiplies that by.</summary>
    public double Early { get; init; } = .75;
    public double Main { get; init; } = 1.25;
    public double Major { get; init; } = 1.25;
    /// <summary>What a champion who wins gains, as a share of how far the belt is ahead of them.</summary>
    public double Lift { get; init; } = .03;
    public double LiftMax { get; init; } = 1;
    /// <summary>What belts other than the main title give of that.</summary>
    public double LiftOther { get; init; } = .8;
    /// <summary>A match this far short of what fans expect still gives LiftHalf of it. Anything worse gives nothing.</summary>
    public double LiftShort { get; init; } = 15;
    public double LiftHalf { get; init; } = .5;
    /// <summary>What it costs a belt's image to be renamed, suspended, vacated or retired.</summary>
    public double Rename { get; init; } = 5;
    public double Suspend { get; init; } = 3;
    public double Vacate { get; init; } = 5;
    public double Retire { get; init; } = 10;

    public double Expects(Belt b) => ExpectBase + ExpectImage * b.Image + (b.IsMain ? ExpectMain : 0);
    /// <summary>A gain as it counts for a belt that already has this much image.</summary>
    public double Eased(double image, double gain) => gain <= 0 ? gain : gain * Math.Clamp((100 - image) / (100 - EaseFrom), EaseLeast, 1);
}

public enum BeltStatus { Active, Suspended, Retired }

/// <summary>A championship as it is now.</summary>
public sealed record Belt
{
    public required int Id { get; init; }
    public required string Name { get; init; }
    public bool IsTag { get; init; }
    /// <summary>EWR's Image, 0 to 100. Prestige is the same thing.</summary>
    public required double Image { get; init; }
    public bool LightweightsOnly { get; init; }
    /// <summary>"Male", "Female" or null when anyone can win it.</summary>
    public string? Gender { get; init; }
    public BeltStatus Status { get; init; }
    /// <summary>The promotion's most important belt.</summary>
    public bool IsMain { get; init; }
    /// <summary>How much it matters beside the promotion's other belts, 0 to 1.</summary>
    public double Weight { get; init; } = 1;
    /// <summary>The champion or champions. Empty when it is vacant.</summary>
    public IReadOnlyList<int> Holders { get; init; } = [];
    /// <summary>Null when it isn't known, as for everyone who was champion when the game began.</summary>
    public DateOnly? Won { get; init; }
    public int Defenses { get; init; }
    /// <summary>How often fans expect to see it on the line, when that isn't the same as for other titles.</summary>
    public int? DefendDays { get; init; }
    /// <summary>The last time it was on the line in this game.</summary>
    public DateOnly? LastMatch { get; init; }
    /// <summary>When fans expect it on the line again. Null while nobody can defend it.</summary>
    public DateOnly? Due { get; init; }
    public long? Reign { get; init; }
    public bool IsVacant => Holders.Count == 0;

    static string Bare(string name)
    {
        foreach (string end in new[] { " championships", " championship", " titles", " title", " belts", " belt" }) if (name.EndsWith(end, StringComparison.OrdinalIgnoreCase) && name.Length > end.Length) return name[..^end.Length];
        return name;
    }
    /// <summary>"WWF World title", however the belt was named.</summary>
    public string Title => TitleOf(Name);
    public static string TitleOf(string name) => $"{Bare(name)} title";
    public string Champion => $"{Bare(Name)} Champion{(IsTag ? "s" : "")}";
}

public enum TitleResult
{
    /// <summary>The champion won and keeps it.</summary>
    Defense,
    /// <summary>The champion keeps it without having won.</summary>
    Kept,
    Change,
    /// <summary>It was vacant, and still is.</summary>
    Vacant
}

/// <summary>What a match did to the belt that was on the line.</summary>
/// <param name="After">The belt when the match was over, with its new image and holders.</param>
/// <param name="Lift">Popularity the belt gave to whoever won with it.</param>
/// <param name="Why">What moved the image.</param>
public sealed record TitleOutcome(TitleResult Result, Belt Before, Belt After, IReadOnlyDictionary<int, double> Lift, IReadOnlyList<ReasonLine> Why);

/// <summary>Who can fight for a belt, who wins it, and what that does to its image.</summary>
public static class Titles
{
    /// <summary>Why this match can't be for the belt, or null when it can. Empty places in the line-up are left for later.</summary>
    public static string? Problem(Belt b, MatchPlan p, World world)
    {
        if (b.Status != BeltStatus.Active) return $"The {b.Title} is {b.Status.ToString().ToLowerInvariant()}.";
        if (b.IsTag && p.Sides.Any(s => s.Count != 2)) return $"The {b.Title} needs two people on each side.";
        if (!b.IsTag && p.Sides.Any(s => s.Count != 1)) return $"The {b.Title} needs one person on each side.";
        string Names(IEnumerable<int> ids) => MatchWords.Join(ids.Select(id => world.Person(id).Name).ToList());
        if (!b.IsVacant && !p.Sides.Any(s => b.Holders.All(s.Contains)))
            return b.Holders.All(p.Wrestlers.Contains) ? $"{Names(b.Holders)} hold the {b.Title} together, so they have to be on the same side." : $"{Names(b.Holders)} {(b.IsTag ? "hold" : "holds")} the {b.Title} and {(b.IsTag ? "have" : "has")} to be in this match.";
        var people = p.Wrestlers.Select(world.Person).ToList();
        if (b.LightweightsOnly && people.Where(w => w.WeightClass != "Lightweight").Select(w => w.Id).ToList() is { Count: > 0 } heavy) return $"The {b.Title} is for lightweights only, and {Names(heavy)} {(heavy.Count == 1 ? "isn't one" : "aren't")}.";
        if (b.Gender != null && people.Where(w => w.IsWoman != (b.Gender == "Female")).Select(w => w.Id).ToList() is { Count: > 0 } others) return $"The {b.Title} is for {(b.Gender == "Female" ? "women" : "men")} only, so {Names(others)} can't be in this match.";
        return null;
    }

    /// <summary>A win that can move a belt. A disqualification only counts when the booker says so for this match.</summary>
    static bool Decides(Finish f, bool onDq) => f is Finish.Clean or Finish.Cheating or Finish.Interference or Finish.Backfire || onDq && f == Finish.Disqualification;

    static (TitleResult Result, IReadOnlyList<int> Holders) Result(Belt b, IReadOnlyList<int> winners, Finish f, bool onDq)
    {
        bool champion = !b.IsVacant && b.Holders.All(winners.Contains);
        if (!Decides(f, onDq)) return (b.IsVacant ? TitleResult.Vacant : TitleResult.Kept, b.Holders);
        return champion ? (f == Finish.Disqualification ? TitleResult.Kept : TitleResult.Defense, b.Holders) : (TitleResult.Change, winners);
    }

    /// <summary>Who leaves with the belt when everything goes as booked.</summary>
    public static (TitleResult Result, IReadOnlyList<int> Holders) Planned(Belt b, MatchPlan p)
    {
        var finish = !p.HasInterference ? p.Finish : p.Interference switch { InterferenceKind.CausesDq => Finish.Disqualification, InterferenceKind.DoubleOut => Finish.NoContest, _ => Finish.Clean };
        return Result(b, p.Sides[p.Winner], finish, p.TitleOnDq);
    }

    /// <summary>How much a match counts for its title, from where it was on the show.</summary>
    public static (double Counts, string Why) Spot(TitleRules t, bool main, bool early, bool major) => ((main ? t.Main : early ? t.Early : 1) * (major ? t.Major : 1),
        main && major ? "It was the main event of a major event" : main ? "It was the main event" : major ? early ? "It was early on a major event" : "It was on a major event" : "It was early in the show");

    /// <summary>What really happened to it.</summary>
    /// <param name="rating">The rating of the match.</param>
    /// <param name="spot">How much its place on the show counts, and what to call that.</param>
    public static TitleOutcome Judge(TitleRules t, Belt b, Booking bk, double rating, DateOnly date, bool onDq, (double Counts, string Why)? spot = null)
    {
        var (result, holders) = Result(b, bk.HasWinner ? bk.Winners.Select(w => w.Id).ToList() : [], bk.Finish, onDq);
        var champions = bk.Everyone.Where(w => holders.Contains(w.Id)).ToList();
        var parts = new List<(string Text, double Points)>();
        double wanted = t.Expects(b);
        parts.Add((rating >= wanted ? "The match was as good as fans expect from this belt" : "The match was worse than fans expect from this belt", Math.Clamp((rating - wanted) * t.Quality, -t.QualityMax, t.QualityMax)));
        if (champions.Count > 0 && rating >= wanted) parts.Add(("The champion is a bigger name than the belt", Math.Clamp((champions.Average(w => w.Over) - b.Image) * t.Popular, 0, t.PopularMax)));
        if (result == TitleResult.Defense)
        {
            parts.Add(("Successful defense", t.Defense));
            if (b.Won is { } won) parts.Add(("Long reign", Math.Min(t.ReignMax, t.Reign * Math.Max(0, (date.DayNumber - won.DayNumber) / t.ReignDays))));
        }
        if (spot is { Counts: not 1 } place) parts.Add((place.Why, parts.Sum(x => x.Points) * (place.Counts - 1)));
        double sum = parts.Sum(x => x.Points), change = Math.Clamp(t.Eased(b.Image, sum), -t.MatchMax, t.MatchMax);
        // Say so when the belt moved less than the reasons add up to.
        if (Math.Abs(change - sum) >= .05) parts.Add((change < sum ? "Gains come slower for a title this big" : "One match can only do so much", change - sum));
        var lift = new Dictionary<int, double>();
        // Whoever walks out with it after a real win. A belt never pulls anyone past itself, and it never drags anyone down.
        if (result is TitleResult.Defense or TitleResult.Change)
        {
            double good = rating >= wanted ? 1 : rating >= wanted - t.LiftShort ? t.LiftHalf : 0;
            foreach (var w in champions) if (Math.Clamp((b.Image - w.Over) * t.Lift, 0, t.LiftMax) * good * (b.IsMain ? 1 : t.LiftOther) is > 0 and var up) lift[w.Id] = up;
        }
        var after = b with { Image = Math.Clamp(b.Image + change, 0, 100), Holders = holders, Won = result == TitleResult.Change ? date : b.Won, Defenses = result switch { TitleResult.Defense => b.Defenses + 1, TitleResult.Change => 0, _ => b.Defenses }, Reign = result == TitleResult.Change ? null : b.Reign };
        return new(result, b, after, lift, parts.Where(x => Math.Abs(x.Points) >= .05).Select(x => new ReasonLine(x.Text, Signed(x.Points))).ToList());
    }

    /// <summary>Image moves in small steps, so it is written with one decimal.</summary>
    public static string Signed(double x) => Math.Round(x, 1) switch { 0 => "0", > 0 and var up => $"+{up.ToString("F1", CultureInfo.InvariantCulture)}", var down => $"−{(-down).ToString("F1", CultureInfo.InvariantCulture)}" };
}
