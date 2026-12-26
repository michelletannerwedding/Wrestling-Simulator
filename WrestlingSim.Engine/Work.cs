namespace WrestlingSim.Engine;

/// <summary>What the booker asks for. What each wrestler gives is worked out separately.</summary>
public enum EffortLevel { Light = 1, Normal, Maximum }
public enum LightKind { TakeItEasy, Comedy, Squash }
public enum WorkOutcome { AsAsked, AboveAndBeyond, Eager, Agrees, Reluctant, HoldsBack, Frustrated, Coasts, CoastsBadly, Forced }

/// <summary>One reason a wrestler is more or less willing, in points.</summary>
public sealed record WillPart(string Name, double Points);
public sealed record Willingness(double Score, IReadOnlyList<WillPart> Parts);

/// <summary>What one wrestler really gave. Actual runs from 1 (light) through 2 (normal) to 3.3 (above and beyond).</summary>
public sealed record WorkRate(Worker Worker, double Actual, WorkOutcome Outcome, double Willingness, double Points, double MoraleChange, double ResentmentChange, bool Conflict);
public sealed record WorkNight(IReadOnlyList<WorkRate> Rates, IReadOnlyList<Effort> Effort, IReadOnlyList<string> Notes);

public static class Character
{
    /// <summary>Which set of random personal differences the 1997 database uses.</summary>
    public const int Draw = 7;

    /// <summary>
    /// Starting values for the two attributes EWR never had. Work Ethic is mostly personal, with only a slight pull from Attitude: being hard to deal with is not the same as being lazy. Neither one comes from wrestling ability or popularity.
    /// Refusing to lose belongs to Attitude and creative control, giving full effort belongs to Work Ethic, and keeping a bad mood out of the ring belongs to Professionalism.
    /// They are stored apart from EWR's own ratings, so they can be edited without touching the original data.
    /// </summary>
    public static (double WorkEthic, double Professionalism) Derive(int id, double attitude, double behaviour, double experience, bool creativeControl, int draw = Draw)
    {
        var luck = new Luck("character", "person", $"{id}", $"{draw}");
        double own = luck.Normal("ethic", 2), steady = luck.Normal("professional", 2);
        return (Math.Round(Calc.Clamp(68 + 0.15 * attitude + 10 * own, 5, 100)),
                Math.Round(Calc.Clamp(8 + 0.5 * behaviour + 0.25 * attitude + 0.15 * experience - (creativeControl ? 8 : 0) + 8 * steady, 5, 100)));
    }

    /// <summary>The player sees a word, never the number.</summary>
    public static string Word(double value) => value >= 88 ? "excellent" : value >= 75 ? "good" : value >= 60 ? "average" : value >= 45 ? "patchy" : "poor";
}

public sealed partial class MatchEngine
{
    /// <summary>How fresh a body is tonight: overall condition, less some of the fatigue.</summary>
    double Physical(Worker w) => Calc.Clamp(w.Condition - cfg.Fitness.FatigueWeight * w.Fatigue);

    static double Actual(Booking bk, Worker w) => bk.Work.FirstOrDefault(r => r.Worker.Id == w.Id)?.Actual ?? 2;

    /// <summary>How well someone can use extra effort, -0.6 to 1. Below zero, pushing harder only makes things worse.</summary>
    public double Capacity(Worker w, string type)
    {
        var e = cfg.Effort;
        double body = Physical(w);
        double x = e.CapacityAbility * Contribution(w, type) + e.CapacityStamina * w.Hidden.Stamina + e.CapacityPsychology * w.Hidden.Psychology + e.CapacityBody * body;
        return Calc.Clamp((x - e.CapacityCentre) / e.CapacityWidth - e.CapacityTired * Math.Max(0, e.BodyFrom - body), e.CapacityMin, 1);
    }

    /// <summary>How well someone keeps up a hard pace over a long match, 0 to 1.</summary>
    public double Endurance(Worker w) =>
        Calc.Clamp((cfg.Effort.EnduranceStamina * w.Hidden.Stamina + cfg.Effort.EndurancePsychology * w.Hidden.Psychology + cfg.Effort.EnduranceBody * Physical(w) - cfg.Effort.EnduranceFrom) / cfg.Effort.EnduranceWidth, 0, 1);

    /// <summary>Working hard shortens how long a wrestler can keep it up. Great stamina and ring sense cancel most of that.</summary>
    double Strain(Booking bk, Worker w) => 1 - cfg.Effort.Strain * Math.Max(0, Actual(bk, w) - 2) * (1 - Endurance(w));

    /// <summary>Quality gained or lost by working at this pace, and the part that comes from hidden chemistry.</summary>
    (double Points, double Chemistry) PacePoints(Booking bk, Worker w, double actual)
    {
        var e = cfg.Effort;
        if (actual <= 2) return (-e.Loss * (2 - actual) * Math.Min(1, bk.Minutes / e.LossMinutes), 0);
        double capacity = Capacity(w, bk.MatchType);
        double longer = Calc.Clamp((bk.Minutes - e.RoomMinutes) / (30 - e.RoomMinutes), 0, 1) * (capacity > 0 ? Endurance(w) : 1);
        double points = e.Gain * (actual - 2) * capacity * Math.Min(1, bk.Minutes / e.RoomMinutes) * (1 + e.RoomLong * longer);
        return (points, capacity > 0 ? points * e.Chemistry * bk.Chemistry : 0);
    }

    /// <summary>How willing this wrestler is to work hard tonight, and why. About 30 is very unwilling and 90 is very keen.</summary>
    public Willingness Willing(Booking bk, Worker w, double topOver)
    {
        var e = cfg.Effort;
        var parts = new List<WillPart>();
        void Part(string name, double points) { if (Math.Abs(points) > 1e-9) parts.Add(new(name, points)); }
        Part("work ethic", e.WillBase + e.WillEthic * w.WorkEthic);
        Part("attitude", e.WillAttitude * w.Attitude);

        // The occasion. Several big reasons at once count for less than their sum.
        double show = e.Show * bk.ShowImportance + e.BigShow * Math.Max(0, bk.ShowImportance - e.BigShowFrom) / (1 - e.BigShowFrom), title = bk.TitleMatch ? e.Title * bk.TitlePrestige : 0;
        double feud = Math.Min(e.FeudMax, e.Feud * bk.FeudHeat * bk.FeudTrend) + (bk.FeudStage == FeudStage.Blowoff || bk.Advance > 0 ? e.Climax : 0);
        double occasion = show + title + feud, kept = occasion > e.OccasionSoft ? (e.OccasionSoft + (occasion - e.OccasionSoft) * e.OccasionOver) / occasion : 1;
        Part("the show", show * kept); Part("the title", title * kept); Part("the feud", feud * kept);
        Part("career", w.Age < e.CareerAge && w.Rung is >= 3 ? e.Career : 0);

        // Feelings. A professional keeps bad ones out of the ring.
        double temper = Calc.Clamp(e.TemperTop - w.Professionalism / 100, e.TemperMin, 1);
        double mood = (w.Morale - 50) * (w.Morale < 50 ? e.MoraleDown : e.MoraleUp);
        Part("morale", mood < 0 ? mood * temper : mood);
        var bonds = bk.Everyone.Where(x => x.Id != w.Id).Select(x => bk.BondOf(w, x)).ToList();
        Part("a friend in the match", bonds.Any(b => b is not (Bond.None or Bond.Enemies)) ? e.Friend : 0);
        Part("an enemy in the match", bonds.Contains(Bond.Enemies) ? e.Enemy * temper : 0);
        Part("being asked too often", -e.Resentment * w.Resentment * temper);

        // Stars coast on routine shows against smaller names, unless hard work is a habit.
        var foe = bk.Sides.Where(s => !s.Any(x => x.Id == w.Id)).SelectMany(s => s).MaxBy(x => Popularity(x, topOver))!;
        double gap = Math.Max(0, Popularity(w, topOver) - Popularity(foe, topOver)) / e.StatusGap + (w.Rung is { } a && foe.Rung is { } b ? e.StatusRung * Math.Max(0, b - a) : 0) + (w.Rung == 1 ? e.StatusStar : 0);
        Part("star status", -e.Status * Math.Min(1, gap) * (1 - bk.ShowImportance) * Calc.Clamp((100 - w.WorkEthic) / e.StatusEthic, 0, 1));
        Part("a tired or worn body", -e.Body * Math.Max(0, e.BodyFrom - Physical(w)));
        return new(parts.Sum(p => p.Points), parts);
    }

    /// <summary>
    /// Turn the request into what each wrestler gives. Without luck this is the most likely answer. With personalities off, everyone does exactly as asked.
    /// </summary>
    public WorkNight Work(Booking bk, double topOver, Luck? luck = null, bool personalities = true)
    {
        var e = cfg.Effort;
        var all = bk.Everyone.ToList();
        bool pair = all.Count == 2;
        var rates = new List<WorkRate>(); var effort = new List<Effort>();
        foreach (var w in all)
        {
            var will = Willing(bk, w, topOver);
            // Someone already sulking or forced to lose pays for it there. They never work extra hard, and are not punished twice.
            bool sour = bk.Effort.Any(x => x.Key == "job" && x.Worker.Id == w.Id);
            var outcome = personalities ? sour ? WorkOutcome.Forced : Decide(bk, w, will, luck) : WorkOutcome.AsAsked;
            var o = e.Outcomes[Snake(outcome)];
            double actual = outcome switch
            {
                WorkOutcome.AsAsked => (double)bk.Requested,
                WorkOutcome.Forced => Math.Min(2, (double)bk.Requested),
                WorkOutcome.AboveAndBeyond => bk.Requested switch { EffortLevel.Light => 1.5, EffortLevel.Normal => 2.5, _ => o.Actual },
                _ => o.Actual
            };
            double temper = Calc.Clamp(e.TemperTop - w.Professionalism / 100, e.TemperMin, 1);
            var (pace, chemistry) = PacePoints(bk, w, actual);
            double points = pace + o.Points * (0.5 + 0.5 * temper);     // a professional hides some of it
            bool conflict = outcome == WorkOutcome.Frustrated && luck != null && luck.Uniform($"conflict{w.Id}") <
                Math.Min(e.ConflictMax, e.ConflictBase + e.ConflictProfessional * (100 - w.Professionalism) / 100 + (w.Attitude < 50 ? e.ConflictAttitude : 0) + (w.Morale < 30 ? e.ConflictMorale : 0) + e.ConflictResentment * w.Resentment);
            rates.Add(new(w, actual, outcome, will.Score, points, o.Morale - (conflict ? e.ConflictCost : 0), o.Resentment + (conflict ? 2 : 0), conflict));
            string tag = points > 0 ? pair ? $"{w.Name} worked extra hard" : "they worked extra hard"
                : bk.Requested == EffortLevel.Light ? "an easy night's work"
                : outcome switch
                {
                    WorkOutcome.Coasts or WorkOutcome.CoastsBadly => pair ? $"{w.Name} coasted" : "some of them coasted",
                    WorkOutcome.Reluctant => pair ? $"{w.Name} did not want to push harder" : "not everyone wanted to push harder",
                    WorkOutcome.HoldsBack => pair ? $"{w.Name} held back" : "some of them held back",
                    WorkOutcome.Frustrated => pair ? $"{w.Name} was fed up" : "someone was fed up",
                    _ => pair ? $"{w.Name} was pushed too hard" : "some were pushed too hard"
                };
            if (points != 0) effort.Add(new(w, points / all.Count, tag));
            // Chemistry stays hidden, so its share is kept out of the reasons.
            if (chemistry != 0) effort.Add(new(w, chemistry / all.Count, "chemistry", "chemistry"));
        }
        // When both did the same thing it reads better, and counts, as one reason.
        if (pair && effort.Count(x => x.Key == "effort" && x.Points > 0) == 2) effort = effort.Select(x => x.Key == "effort" ? x with { Tag = "they both worked extra hard" } : x).ToList();
        var pace2 = bk.Sides.Select(s => s.Average(w => rates.First(r => r.Worker.Id == w.Id).Actual)).ToList();
        if (pace2.Max() - pace2.Min() >= e.ClashGap - 1e-9) effort.Add(new(all[0], -e.Clash, "they were not on the same page"));
        return new(rates, effort, personalities ? Report(bk, rates) : []);
    }

    WorkOutcome Decide(Booking bk, Worker w, Willingness will, Luck? luck)
    {
        var e = cfg.Effort;
        double swing = luck == null ? 0 : e.Swing * luck.Normal($"will{w.Id}", 2.5), extra = luck?.Uniform($"extra{w.Id}") ?? 1;
        if (bk.Requested == EffortLevel.Light) return will.Score + swing >= e.LightFrom && extra < e.LightChance ? WorkOutcome.AboveAndBeyond : WorkOutcome.AsAsked;
        if (bk.Requested == EffortLevel.Normal)
        {
            double m = will.Score + swing - e.DemandNormal;
            bool hungry = will.Parts.Any(p => p.Name == "career");
            if (will.Score + swing >= e.VolunteerFrom && extra < e.VolunteerChance + (hungry ? e.VolunteerCareer : 0)) return WorkOutcome.AboveAndBeyond;
            return m >= 0 ? WorkOutcome.AsAsked : m >= e.CoastFrom ? WorkOutcome.Coasts : WorkOutcome.CoastsBadly;
        }
        double margin = will.Score + swing - e.DemandMaximum;
        if (margin >= e.AboveFrom && extra < e.AboveChance) return WorkOutcome.AboveAndBeyond;
        return margin >= e.EagerFrom ? WorkOutcome.Eager : margin >= 0 ? WorkOutcome.Agrees : margin >= e.ReluctantFrom ? WorkOutcome.Reluctant : margin >= e.HoldsFrom ? WorkOutcome.HoldsBack : WorkOutcome.Frustrated;
    }

    /// <summary>What the road agent noticed. It hints at who did what, but never gives a number.</summary>
    static List<string> Report(Booking bk, List<WorkRate> rates)
    {
        var notes = new List<string>();
        string Names(IEnumerable<WorkRate> r) { var n = r.Select(x => x.Worker.Name).ToList(); return n.Count == 1 ? n[0] : $"{string.Join(", ", n.Take(n.Count - 1))} and {n[^1]}"; }
        void Say(WorkOutcome o, string one, string many) { var r = rates.Where(x => x.Outcome == o).ToList(); if (r.Count is > 0 and <= 3) notes.Add($"{Names(r)} {(r.Count == 1 ? one : many)}"); }
        if (bk.Requested == EffortLevel.Light) return notes;
        if (bk.Requested == EffortLevel.Maximum)
        {
            var unwilling = rates.Where(r => r.Outcome is WorkOutcome.Reluctant or WorkOutcome.HoldsBack or WorkOutcome.Frustrated).ToList();
            if (rates.All(r => r.Actual >= 2.8)) notes.Add(rates.Count == 2 ? "The two wrestlers worked exceptionally hard together." : "Everyone worked exceptionally hard.");
            Say(WorkOutcome.AboveAndBeyond, "went above and beyond.", "went above and beyond.");
            if (unwilling.Count > 3) notes.Add($"Several wrestlers complained about being asked to work this hard{(bk.ShowImportance <= 0.3 ? " on a routine show" : "")}.");
            else
            {
                Say(WorkOutcome.Reluctant, "seemed reluctant to work at the requested pace.", "seemed reluctant to work at the requested pace.");
                Say(WorkOutcome.HoldsBack, "held back instead of working harder.", "held back instead of working harder.");
                Say(WorkOutcome.Frustrated, "was annoyed at being asked for more.", "were annoyed at being asked for more.");
            }
        }
        else
        {
            Say(WorkOutcome.AboveAndBeyond, "worked harder than asked.", "worked harder than asked.");
            var lazy = rates.Where(r => r.Outcome is WorkOutcome.Coasts or WorkOutcome.CoastsBadly).ToList();
            if (lazy.Count is > 0 and <= 3) notes.Add($"{Names(lazy)} coasted through the match."); else if (lazy.Count > 3) notes.Add("Several wrestlers coasted through the match.");
        }
        foreach (var r in rates.Where(r => r.Conflict)) notes.Add($"{r.Worker.Name} had angry words with management afterwards.");
        return notes;
    }

    /// <summary>Put the night's effort into the match.</summary>
    public static Booking With(Booking bk, WorkNight night) => bk with { Work = night.Rates, Effort = [.. bk.Effort, .. night.Effort] };

    /// <summary>What light effort does to the crowd: comedy can land or die, and a big show expects more.</summary>
    IEnumerable<Factor> LightCrowd(Booking bk)
    {
        var e = cfg.Effort;
        if (bk.Requested != EffortLevel.Light) yield break;
        if (bk.Light == LightKind.Comedy)
        {
            double fun = Calc.Clamp(e.Comedy * (bk.Sides.Average(s => s.Max(w => w.Charisma)) - e.ComedyFrom), -e.ComedyMin, e.ComedyMax);
            yield return new(Score.CR, "comedy", fun, fun, fun > 0 ? "the comedy worked" : "the comedy fell flat");
            yield return new(Score.CR, "chemistry", e.ComedyChemistry * bk.Chemistry, bk.Chemistry, "chemistry");
        }
        double over = Math.Max(0, bk.ShowImportance - e.LetdownFrom) / (1 - e.LetdownFrom);
        if (over > 0) yield return new(Score.CR, "letdown", -e.Letdown * over * (bk.Light == LightKind.Comedy ? e.ComedyLetdown : 1), over, "the crowd expected more on a big show");
    }

    /// <summary>A squash needs a real mismatch, or it convinces nobody.</summary>
    Factor? Squash(Booking bk, double topOver)
    {
        if (bk.Requested != EffortLevel.Light || bk.Light != LightKind.Squash) return null;
        double gap = !bk.HasWinner ? 0 : bk.Winners.Max(w => Popularity(w, topOver)) - bk.Sides.Skip(1).Max(s => s.Max(w => Popularity(w, topOver)));
        return gap >= cfg.Effort.SquashGap ? new(Score.BE, "squash", cfg.Effort.SquashGood, gap, "a convincing squash") : new(Score.BE, "squash", -cfg.Effort.SquashBad, gap, "not enough of a mismatch for a squash");
    }

    /// <summary>Injury risk from working harder or easier. It grows with match length, poor stamina and a tired body, up to a limit.</summary>
    public double EffortInjury(Booking bk, Worker w)
    {
        var e = cfg.Effort;
        double more = Actual(bk, w) - 2;
        if (more <= 0) return 1 + e.Injury * more;
        double stamina = e.InjuryStamina - e.InjuryStaminaRate * w.Hidden.Stamina / 100, tired = Physical(w) < cfg.Fitness.TiredFrom ? e.InjuryTired : 1;
        return Math.Min(e.InjuryLimit, 1 + e.Injury * more * Calc.Clamp(bk.Minutes / e.InjuryMinutes, e.InjuryShort, e.InjuryLong) * stamina * tired);
    }

    /// <summary>How much more or less tiring the match was because of effort.</summary>
    double EffortCost(Booking bk, Worker w)
    {
        var f = cfg.Fitness;
        double more = Actual(bk, w) - 2;
        if (more <= 0) return 1 + f.EffortDown * more;
        return (1 + f.EffortUp * more + f.EffortLong * more * Calc.Clamp((bk.Minutes - 10) / 20, 0, 1)) * (Physical(w) < f.TiredFrom ? 1 + f.TiredCost : 1);
    }

    /// <summary>Rest. Fatigue goes quickly, faster with good stamina and fastest when very tired. Condition comes back slowly, up to the wrestler's normal level.</summary>
    public Worker Rest(Worker w, double days, double normalCondition)
    {
        var f = cfg.Fitness;
        return w with
        {
            Fatigue = Calc.Clamp(w.Fatigue * Math.Pow(1 - f.RecoverShare, days) - days * (f.Recover + f.RecoverStamina * w.Hidden.Stamina / 100)),
            Condition = Math.Max(w.Condition, Math.Min(normalCondition, w.Condition + days * f.ConditionRecover))
        };
    }
}
