namespace WrestlingSim.Engine;

public enum Finish { Clean, Cheating, Interference, Draw, Disqualification, NoContest, Backfire }
public enum FeudStage { None, Build, Blowoff }
public enum Instruction { None, BackAndForth, DominantWin, UnderdogComeback, TechnicalShowcase, WildBrawl, HighFlyingShowcase, ProtectLoser }
public enum Purpose { None, Elevate, BuildFeud, EndFeud, Showcase, WarmUp, CoolDown }
public enum Score { WQ, CR, BE }
/// <summary>How two people get on outside the ring.</summary>
public enum Bond { None, Family, Couple, Loyal, Friends, Enemies }
public enum Suitability { Bad, Poor, Fair, Good, Great }

public sealed record HiddenAttributes(double Psychology, double Stamina, double Experience, double Consistency);

public sealed record Worker
{
    public required int Id { get; init; }
    public required string Name { get; init; }
    public int Age { get; init; }
    public string WeightClass { get; init; } = "Heavyweight";
    public double Brawling { get; init; }
    public double Technical { get; init; }
    public double Speed { get; init; }
    public double Stiffness { get; init; }
    public double Selling { get; init; }
    public double Over { get; init; }
    public double Charisma { get; init; }
    /// <summary>In-ring attitude: high means willing to lose and put others over.</summary>
    public double Attitude { get; init; } = 95;
    /// <summary>Backstage behaviour: low means trouble.</summary>
    public double Behaviour { get; init; } = 95;
    /// <summary>A contract clause that lets a wrestler say no to an ending.</summary>
    public bool CreativeControl { get; init; }
    public string Disposition { get; init; } = "Face";
    /// <summary>What appearing with a more popular stable adds to how big a name this is tonight. It is never saved.</summary>
    public double StablePull { get; init; }
    /// <summary>EWR's position code: 1 Main Event to 6 Jobber is the ladder, the rest are other jobs.</summary>
    public int Position { get; init; }
    /// <summary>Place on the card ladder, 1 (top) to 6, or null for managers, trainees and non-wrestlers.</summary>
    public int? Rung => Position is >= 1 and <= 6 ? Position : null;
    /// <summary>For the wrestler list only. No rule in the engine looks at it.</summary>
    public bool IsWoman { get; init; }
    public string PositionName => Position switch
    {
        1 => "Main eventer", 2 => "Upper midcarder", 3 => "Midcarder", 4 => "Lower midcarder", 5 => "Opener", 6 => "Jobber", 7 => "In development", 25 => "Non-wrestler", 50 => "Manager", _ => ""
    };
    public IReadOnlySet<string> Traits { get; init; } = new HashSet<string>();
    public IReadOnlyList<string> FinisherTypes { get; init; } = [];
    /// <summary>How hard someone works by habit. Not an EWR rating: see Character.</summary>
    public double WorkEthic { get; init; } = 80;
    /// <summary>How well someone does the job when they don't feel like it. Not an EWR rating: see Character.</summary>
    public double Professionalism { get; init; } = 85;
    /// <summary>Overall physical health. Changes slowly.</summary>
    public double Condition { get; init; } = 90;
    /// <summary>Short-term tiredness, 0 (fresh) to 100. Goes away in days.</summary>
    public double Fatigue { get; init; }
    /// <summary>Memory of unreasonable requests, 0 to 10.</summary>
    public double Resentment { get; init; }
    public double Morale { get; init; } = 50;
    public double Momentum { get; init; }
    public required HiddenAttributes Hidden { get; init; }

    /// <summary>Starting values for the attributes EWR never stored (Section 3.2 of the design).</summary>
    public static HiddenAttributes DeriveHidden(int age, string weightClass, double technical, double selling, double speed, double behaviour, bool trainer)
    {
        double e = Math.Min(95, 100 * (1 - Math.Exp(-Math.Max(0, age - 21) / 9.0)));
        double p = Calc.Clamp(0.40 * technical + 0.30 * selling + 0.30 * e + (trainer ? 5 : 0));
        double s = Calc.Clamp(82 - 1.3 * Math.Max(0, age - 30) + (weightClass == "Lightweight" ? 8 : 0) + 0.15 * (speed - 30), 25, 100);
        return new(p, s, e, Calc.Clamp(0.45 * e + 0.35 * p + 0.20 * behaviour));
    }
}

public sealed record Booking
{
    /// <summary>Everyone in the match, grouped by side. The winning side comes first; for a draw or no contest the order means nothing.</summary>
    public required IReadOnlyList<IReadOnlyList<Worker>> Sides { get; init; }
    public static Booking Singles(Worker winner, Worker loser) => new() { Sides = [[winner], [loser]] };
    public IReadOnlyList<Worker> Winners => Sides[0];
    public IEnumerable<Worker> Everyone => Sides.SelectMany(s => s);
    /// <summary>How well partners work together, -1 to 1. Zero when nobody has a partner.</summary>
    public double Teamwork { get; init; }
    /// <summary>True chemistry between partners, -1 to 1. Hidden, like the chemistry between opponents.</summary>
    public double PartnerChemistry { get; init; }
    /// <summary>How experienced the partners are together, 0 to 1. It keeps mistakes down.</summary>
    public double Familiar { get; init; }
    /// <summary>What a team finisher that suits the winners adds to the ending.</summary>
    public double TeamFinish { get; init; }
    /// <summary>What this kind of line-up adds to the crowd's interest, from the match style.</summary>
    public double StyleSpectacle { get; init; }
    public string MatchType { get; init; } = "Standard";
    public double Minutes { get; init; } = 12;
    public Finish Finish { get; init; } = Finish.Clean;
    public bool UsesSignatureFinisher { get; init; } = true;
    public int FinisherSlot { get; init; }
    public bool TitleMatch { get; init; }
    public bool MainEvent { get; init; }
    /// <summary>What the crowd expects from this place on the card, 0 to 1.</summary>
    public double Slot { get; init; } = 0.6;
    /// <summary>Anyone from outside who gets involved in the ending.</summary>
    public IReadOnlyList<Worker> Interferers { get; init; } = [];
    /// <summary>How much sense the interference makes, -1 to 1: friends and partners make sense, strangers don't.</summary>
    public double InterferenceLogic { get; init; }
    /// <summary>Points lost to sulking, trouble or a lack of effort. Worked out by the backstage rules.</summary>
    public IReadOnlyList<Effort> Effort { get; init; } = [];
    public EffortLevel Requested { get; init; } = EffortLevel.Normal;
    public LightKind Light { get; init; }
    /// <summary>What each wrestler really gave. Empty means everyone gives normal effort.</summary>
    public IReadOnlyList<WorkRate> Work { get; init; } = [];
    /// <summary>How big the show is for this promotion, 0 to 1.</summary>
    public double ShowImportance { get; init; } = 0.3;
    /// <summary>How much the title matters in this promotion, 0 to 1.</summary>
    public double TitlePrestige { get; init; } = 1;
    /// <summary>Anyone attacked before the bell. They have an excuse to lose, and a better story if they win.</summary>
    public IReadOnlyList<Worker> BeatenDown { get; init; } = [];
    /// <summary>Those among them who were hurt in an earlier segment, not just before this match.</summary>
    public IReadOnlyList<Worker> HurtEarlier { get; init; } = [];
    public double BotchFactor { get; init; } = 1;
    /// <summary>Someone ignored the plan and won a match they were told to lose.</summary>
    public bool OffScript { get; init; }
    /// <summary>Friends, enemies and family among the people in the match, by both ids, lowest first.</summary>
    public IReadOnlyDictionary<(int, int), Bond> Bonds { get; init; } = new Dictionary<(int, int), Bond>();
    public Bond BondOf(Worker a, Worker b) => Bonds.GetValueOrDefault((Math.Min(a.Id, b.Id), Math.Max(a.Id, b.Id)));
    public double FeudHeat { get; init; }
    public FeudStage FeudStage { get; init; }
    public double FeudTrend { get; init; } = 1;
    /// <summary>+1 the story moved on, 0 it held, -1 it went backwards.</summary>
    public int Advance { get; init; }
    public Instruction Instruction { get; init; }
    public Purpose Purpose { get; init; }
    public int Rematches { get; init; }
    public int SameFinishTonight { get; init; }
    /// <summary>Recent matches between these opponents, on earlier shows, that ended without a winner.</summary>
    public int RecentNoWinner { get; init; }
    /// <summary>They keep fighting after the bell, so the story clearly goes on.</summary>
    public bool FightsOn { get; init; }
    public int SameTypeTonight { get; init; }
    /// <summary>How often these opponents already fought tonight. Less than 1 when only some of them did, or when nobody really won.</summary>
    public double MetTonight { get; init; }
    /// <summary>Matches earlier tonight for the average person in this one.</summary>
    public double WrestledTonight { get; init; }
    /// <summary>Special matches of any kind earlier tonight.</summary>
    public int SpecialsTonight { get; init; }
    /// <summary>True chemistry between opponents, -1 to 1 (an average when there are more than two). Never show this to the player or the AI writer.</summary>
    public double Chemistry { get; init; }

    public bool HasWinner => Finish is not (Finish.Draw or Finish.NoContest);
}

/// <summary>Quality points someone gained or lost. The key says which rule it came from.</summary>
public sealed record Effort(Worker Worker, double Points, string Tag, string Key = "effort");

public sealed record Crowd(double Heat, double Fatigue, double Previous, double TopOver, string Audience)
{
    /// <summary>How big the event is, 0 to 1. People last longer at a show they have waited for all year.</summary>
    public double Importance { get; init; } = 0.3;
}

public sealed record Factor(Score Score, string Key, double Effect, double Value, string Tag);

public sealed record Scores(double Wq, double Cr, double Be, double Final);

public sealed record MatchDetail(double Carry, int CarrierId, double MinimumMinutes, double SustainableMinutes, double Interest);

public sealed record MatchResult(Scores Actual, Scores Expected, double PerformanceLuck, double MoodLuck, double OrdinaryLuckMove, IReadOnlyList<string> Events,
    IReadOnlyList<Factor> Factors, Crowd CrowdAfter, MatchDetail Detail, IReadOnlyDictionary<int, int> InjuryWeeks)
{
    static readonly HashSet<string> NotInReasons = ["ability", "chemistry", "partner_chemistry", "limit", "luck_limit", "interest_limit", "specialty"];

    /// <summary>What each wrestler added or took away by suiting the match type, in booking order. Empty for a Standard match.</summary>
    public IReadOnlyList<double> SpecialtyPoints => Factors.Where(f => f.Key == "specialty").Select(f => f.Effect).ToList();

    /// <summary>Strongest reasons for and against. Chemistry is left out because its size would give the hidden number away.</summary>
    public (List<Factor> Helped, List<Factor> Hurt) Reasons(int count = 3)
    {
        // One reason can move two scores. It is listed once, with its points added together.
        var f = Factors.Where(x => Math.Abs(x.Effect) >= 1 && !NotInReasons.Contains(x.Key)).GroupBy(x => (x.Tag, x.Effect > 0))
            .Select(g => g.First() with { Effect = g.Sum(x => x.Effect) }).ToList();
        return (f.Where(x => x.Effect > 0).OrderByDescending(x => x.Effect).Take(count).ToList(),
                f.Where(x => x.Effect < 0).OrderBy(x => x.Effect).Take(count).ToList());
    }

    public double Perspective(EngineConfig cfg, string name)
    {
        var w = cfg.Perspectives[name];
        return w[0] * Actual.Wq + w[1] * Actual.Cr + w[2] * Actual.Be;
    }
}

public sealed record AfterMatch(double ConditionLost, double Momentum, double OverChange, double FatigueGained = 0, double MoraleChange = 0);
public sealed record Preview(double Expected, double Low, double High, IReadOnlyList<string> Warnings);

static class Calc
{
    public static double Clamp(double x, double lo = 0, double hi = 100) => Math.Max(lo, Math.Min(hi, x));
}
