using System.Text.Json;

namespace WrestlingSim.Engine;

/// <summary>Every weight and constant, read from engine_config.json. Balance changes belong there, not in code.</summary>
public sealed record EngineConfig
{
    public required string RulesVersion { get; init; }
    /// <summary>Which set of dice to roll. Kept the same when only balance numbers change, so a saved card keeps the luck it had.</summary>
    public string? DiceVersion { get; init; }
    public string Dice => DiceVersion ?? RulesVersion;
    public required WeightRules Weights { get; init; }
    public required DisasterRules Disaster { get; init; }
    public required Dictionary<string, MatchTypeRules> MatchTypes { get; init; }
    public required MatchStyle[] MatchStyles { get; init; }
    public required TeamRules Teams { get; init; }
    public required SpecialtyRules Specialty { get; init; }
    public required BackstageRules Backstage { get; init; }
    public required InterferenceRules Interference { get; init; }
    public required PostMatchRules PostMatch { get; init; }
    public required PreMatchRules PreMatch { get; init; }
    public required EffortRules Effort { get; init; }
    public required FitnessRules Fitness { get; init; }
    public required EwrRules Ewr { get; init; }
    public required double TraitBonus { get; init; }
    public required ContributionRules Contribution { get; init; }
    public required PairRules Pair { get; init; }
    public required FloorSpan Suitability { get; init; }
    public required ChemistryRules Chemistry { get; init; }
    public required LengthRules Length { get; init; }
    public required ConditionRules Condition { get; init; }
    public required DrawRules Draw { get; init; }
    public required InterestRules Interest { get; init; }
    public required AlignmentRules Alignment { get; init; }
    public required CrowdRules Crowd { get; init; }
    public required CrowdUpdateRules CrowdUpdate { get; init; }
    public required double[] Slots { get; init; }
    public required BookingWeightRules BookingWeights { get; init; }
    public required Dictionary<string, FinishRules> Finishes { get; init; }
    public required FinishAdjustRules FinishAdjust { get; init; }
    public required StoryRules Story { get; init; }
    public required ResultRules Result { get; init; }
    public required StorylineRules Storyline { get; init; }
    public required LuckRules Luck { get; init; }
    public required EventRules Events { get; init; }
    public required AfterRules After { get; init; }
    /// <summary>How a crowd tires and recovers through a night. Without it the crowd only ever tires, as it did up to rules 1.7.</summary>
    public PacingRules? Pacing { get; init; }
    /// <summary>Interviews and angles that stand on their own on the card.</summary>
    public SegmentRules? Segments { get; init; }
    /// <summary>How a no contest goes down. Without it every no contest is judged the same way, as it was up to rules 1.8.</summary>
    public NoContestRules? NoContest { get; init; }
    /// <summary>When to warn that a match is too small for its place on the card.</summary>
    public SpotRules? Spot { get; init; }
    /// <summary>What the crowd takes off for seeing the same thing twice in one night. Null in rules older than 2.0, which never noticed.</summary>
    public TonightRules? Tonight { get; init; }
    /// <summary>What partners get from their time together, their chemistry and a team finisher. Null in rules older than 2.1, where every listed team counted the same.</summary>
    public PartnerRules? Partners { get; init; }
    /// <summary>What a stable's name is worth. Null in rules older than 2.2.</summary>
    public StableRules? Stables { get; init; }
    public required ShowRatingRules ShowRating { get; init; }
    public required Dictionary<string, double[]> Perspectives { get; init; }
    public required Dictionary<string, AudienceRules> Audiences { get; init; }

    static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow
    };

    public static EngineConfig Parse(string json) =>
        JsonSerializer.Deserialize<EngineConfig>(json, Options) ?? throw new InvalidDataException("The engine settings file is empty.");

    public static EngineConfig Load(string path) => Parse(File.ReadAllText(path));

    public AudienceRules Audience(string name) => Audiences.TryGetValue(name, out var a) ? a : Audiences["default"];
}

public sealed record BackstageRules(double EgoBase, double EgoGap, double AttitudeWeight, double ControlBase, double ControlGap, double ControlMax, double Title, double Multi, double Partner, Dictionary<string, double> Soften,
    double SulkExtra, double SulkPoints, double ForcedPoints, double OffScript, double OffScriptBooking, double TroubleRate, double TroublePower,
    double ArgumentPoints, double LatePoints, double ShapePoints, double ShapeBotch, double Rung, double Friend, double Enemy);
public sealed record InterferenceRules(double DrawFrom, double DrawRate, double DrawMin, double DrawMax, double Second, double Logic, double DqReason, double NoContestReason);
public sealed record SceneRules(double Base, double Feud, double From, double To, double Danger);
public sealed record ResponseRules(double Bonus, double Feud, double Danger);
public sealed record PostMatchRules(double Star, double Scene, double Energy, double HeelOnFace, double OutOfCharacter, double FriendlyFaces, double FriendlyHeels, double Logic, double FaceSave, double HeelSave, double RealTeamSplit,
    double Short, double Long, double TwoRunIns, double Luck, double Injury, double HeatFollow, double AttackerMomentum, double VictimMomentum, double SaverMomentum, double Talk, double TalkFrom, double TalkLimit,
    Dictionary<string, SceneRules> Scenes, Dictionary<string, ResponseRules> Responses);
public sealed record PreSceneRules(double Base, double Feud, double From, double To, double Talk);
public sealed record PreMatchRules(double Star, double Scene, double Energy, double Talk, double TalkFrom, double TalkLimit, double InterviewGood, double InterviewBad, double HeelOnFace, double OutOfCharacter, double Opposites,
    double FriendlyFaces, double FriendlyHeels, double Logic, double TwoGuests, double Short, double Long, double Luck, double HeatFollow, double OverBase, double OverAttitude, double OverMax, double HurtPoints, double Excuse, double Refuse,
    double Comeback, double AttackerMomentum, double VictimMomentum, double TalkMomentum, double TalkMomentumFrom, Dictionary<string, PreSceneRules> Scenes);
/// <summary>What one answer to an effort request means: the pace given, and points of quality, morale and resentment.</summary>
public sealed record OutcomeRules(double Actual, double Points, double Morale, double Resentment);
/// <summary>The effort system, Section 20 of the design.</summary>
public sealed record EffortRules(double WillEthic, double WillAttitude, double Show, double Title, double Feud, double FeudMax, double Climax, double OccasionSoft, double OccasionOver, double Career, double CareerAge,
    double MoraleUp, double MoraleDown, double Friend, double Enemy, double Resentment, double TemperTop, double TemperMin, double Status, double StatusGap, double StatusRung, double StatusStar,
    double StatusEthic, double Body, double BodyFrom, double Swing, double DemandNormal, double DemandMaximum, double AboveFrom, double AboveChance, double EagerFrom, double ReluctantFrom,
    double HoldsFrom, double CoastFrom, double VolunteerFrom, double VolunteerChance, double VolunteerCareer, double LightFrom, double LightChance, double Gain, double Loss, double Chemistry,
    double RoomMinutes, double RoomLong, double LossMinutes, double CapacityAbility, double CapacityStamina, double CapacityPsychology, double CapacityBody, double CapacityCentre, double
    CapacityWidth, double CapacityTired, double CapacityMin, double EnduranceStamina, double EndurancePsychology, double EnduranceBody, double EnduranceFrom, double EnduranceWidth, double
    Strain, double Botch, double TiredBotch, double ClashGap, double Clash, double Comedy, double ComedyFrom, double ComedyMin, double ComedyMax, double ComedyChemistry, double ComedyLetdown,
    double SquashGap, double SquashGood, double SquashBad, double SquashLength, double Letdown, double LetdownFrom, double Injury, double InjuryMinutes, double InjuryShort, double InjuryLong,
    double InjuryStamina, double InjuryStaminaRate, double InjuryTired, double InjuryLimit, double ConflictBase, double ConflictProfessional, double ConflictAttitude, double ConflictMorale,
    double ConflictResentment, double ConflictMax, double ConflictCost, Dictionary<string, OutcomeRules> Outcomes, Dictionary<string, double> Shows,
    double WillBase = 0, double BigShow = 0, double BigShowFrom = 0.5);
/// <summary>Fatigue comes and goes in days. Condition wears down and recovers over months.</summary>
public sealed record FitnessRules(bool Split, double FatigueWeight, double EffortUp, double EffortDown, double EffortLong, double TiredFrom, double TiredCost, double Wear, double WearTired, double InjuryWear, double
    InjuryWeek, double Recover, double RecoverStamina, double RecoverShare, double ConditionRecover, double[]? Levels = null)
{
    static readonly double[] Usual = [25, 40, 55];
    /// <summary>Tiredness in words: 0 low, 1 medium, 2 high, 3 exhausted. The number itself is never shown to the player.</summary>
    public int Level(double fatigue) => (Levels ?? Usual).Count(x => fatigue >= x);
}
/// <summary>Rules taken from the EWR manual: similar styles, stiffness, morale, age, tweeners and enemies.</summary>
public sealed record EwrRules(double StyleMatch, double StyleEven, double Morale, double MoraleBotch, double LooksFakeFrom, double LooksFakeRate, double TooStiffFrom, double TooStiffInjury, double HighSpotsInjury,
    double AgeFrom, double AgeRecovery, double FonzFactor, double SuperstarOver, bool TweenersActAsHeels, double Enemies);
public sealed record WeightRules(double Wq, double Cr, double Be);
public sealed record DisasterRules(double Threshold, double Rate);
public sealed record MatchTypeRules(double Brawling, double Technical, double Speed, double Stiffness, double Offset, double BaseMinutes, string Trait, string[] Finishers,
    bool Core = false, bool Bookable = true, bool NoDq = false, string? NeedsFinisher = null, double Spectacle = 0, double Sustain = 1, double BotchRisk = 0, double InjuryFactor = 1, string? CleanLabel = null, double Toll = 1)
{
    /// <summary>The ratings this match rewards most, biggest first.</summary>
    public IReadOnlyList<string> KeyRatings => new[] { ("Brawling", Brawling), ("Technical", Technical), ("Speed", Speed), ("Stiffness", Stiffness) }
        .Where(x => !Core && x.Item2 >= 0.25).OrderByDescending(x => x.Item2).Select(x => x.Item1).ToList();
}
/// <summary>How much a special match gains or loses from wrestlers who suit it or don't.</summary>
public sealed record SpecialtyRules(double Effect, double Centre, double Width, double Great, double Good, double Poor, double Bad, double SoftCap);
/// <summary>How many sides there are and how many wrestlers are on each.</summary>
public sealed record MatchStyle(string Name, int[] Sides, double Spectacle = 0)
{
    public int Wrestlers => Sides.Sum();
}
public sealed record TeamRules(double HideWeak, double DrawFade, double TagRest, double TagRestCap, double MultiRest, double ExtraMinutes, double Teamwork, double Crowding, double ExtraStarFrom, double ExtraStar, double ExtraStarCap,
    double Backup, double MultiExcuse, double WorkFloor, double MultiWork, double ExtraBotch, double Established, double Stablemates, double Related, double Strangers, double MissingFinisher);
public sealed record ContributionRules(double Execution, double Selling, double Psychology, double Experience);
public sealed record PairRules(double Low, double High, double CarryRate, double CarryCap);
/// <summary>How far short of someone's best style a match may fall before it costs anything (tolerance), and what it costs after that.</summary>
public sealed record FloorSpan(double Floor, double Span, double Tolerance = 0);
public sealed record ChemistryRules(double Effect, double SynergyWeight, double SynergyPeak, double SynergyWidth, double RelationshipWeight, double Blood, double Loyalty,
    double HistoryWeight, double HistoryPerMatch, double HistoryCap, double HiddenSd, double SenseSd);
public sealed record LengthRules(double Base, double Stamina, double AbilityFloor, double Psychology, double Quality, double MinWeight, double StoryBase, double StoryPsychology,
    double Title, double Main, double MaxShareOfSustain, double Depth, double ShortPenalty, double ShortPower, double LongPenalty, double LongRate, double LongPsychology);
public sealed record ConditionRules(double Floor, double Span, double Morale);
public sealed record DrawRules(double Popularity, double Charisma, double Momentum, double SuperstarLook, double High, double Low);
public sealed record InterestRules(double DrawScale, double Base, double Feud, double Rematch, int RematchMax, double TypeRepeat, int TypeRepeatMax);
public sealed record AlignmentRules(double HeelFace, double Tweener, double FaceFace, double HeelHeel);
public sealed record CrowdRules(double GateBase, double FatigueDrag, double SlotShort, double SlotOver, double Follow, double FollowMargin, double FinishPop, double FinishNeutral, double SoftCap,
    double HotFrom = 101, double HotPoor = 40, double HotGreat = 90);
public sealed record CrowdUpdateRules(double HeatFollow, double FatigueSlows, double HeatDrift, double HeatHome, double FatigueRate, double FatigueBase, double FatigueCr,
    double QuietDrift, double QuietLoss, double QuietRest, double StartHeat, double StartFatigue,
    StartHeatRules[]? StartHeats = null, double StartSwing = 0);
/// <summary>How excited the crowd is when the doors open, by the size of the show. The night's own dice move it around the usual value, inside the range.</summary>
public sealed record StartHeatRules(string Name, double From, double Low, double High, double Usual);
public sealed record BookingWeightRules(double Finish, double Story, double Result, double Storyline, double Purpose);
public sealed record FinishRules(double Base, double None, double Build, double Blowoff, double Excuse);
public sealed record FinishAdjustRules(double Signature, double TypeFit, double TitleUnclean, double Repeat);
public sealed record StoryRules(double Base, double Psychology, double FitLimit);
public sealed record ResultRules(double Base, double Popularity, double Momentum, double FreeUpset, double UpsetRate, double MismatchFree, double MismatchRate, double ElevateExcuse, double ExcuseCap);
/// <summary>
/// A no contest is judged by three things: whether it helps the story, how big the event is, and how often the fans have been left without a winner lately.
/// Pointless and Purposeful are the finish scores on weekly television at either end. The parts of the story (Building, Heat up to FullHeat, FightsOn) add up to at most 1. FeudEnding replaces both when the feud was meant to end here.
/// </summary>
/// <param name="Best">The most a no contest can score. A real winner is always at least a little better.</param>
/// <param name="FeudEndingCrowd">Crowd points lost when a feud is left without its ending, on any show.</param>
/// <param name="StoryEases">How much of the crowd's disappointment at a big event a good story takes away.</param>
/// <param name="Repeated">Finish points lost after 0, 1, 2, 3 or more recent matches without a winner.</param>
/// <param name="RepeatedCrowd">Crowd points lost for the same reason.</param>
/// <param name="Events">What each size of event expects. Sizes in between are worked out from their neighbours.</param>
public sealed record NoContestRules(double Pointless, double Purposeful, double FeudEnding, double FeudEndingCrowd, double Best, double Building, double Heat, double FullHeat, double FightsOn, double StoryEases, double[] Repeated, double[] RepeatedCrowd, NoContestEvent[] Events);
public sealed record NoContestEvent(double Importance, double Finish, double Crowd);
/// <param name="Cost">Final rating points a match has to lose to its place on the card before it is worth a warning.</param>
/// <param name="WeakSide">How far below the biggest name a side has to be to get the blame alone.</param>
public sealed record SpotRules(double Cost, double WeakSide);

/// <summary>Seeing it all before, in crowd points taken off after everything else.</summary>
/// <param name="SameMatch">For opponents who already fought tonight, by how many times.</param>
/// <param name="Unsettled">How much of that counts when nobody really won the first time, because then a rematch makes sense.</param>
/// <param name="Wrestled">For everyone in the match having wrestled once already tonight.</param>
/// <param name="SpecialFree">Special matches earlier in the night that cost nothing.</param>
/// <param name="Special">For each one after that.</param>
/// <param name="SpecialLoved">How much of it counts when this crowd loves this kind of match.</param>
public sealed record TonightRules(double[] SameMatch, double Unsettled, double Wrestled, double WrestledMax, int SpecialFree, double Special, double SpecialMax, double SpecialLoved);
/// <summary>Partners, Section 25 of the design. Experience and chemistry are two separate numbers, so nothing is counted twice.</summary>
/// <param name="Full">Teamwork at 100 experience, on the same scale as TeamRules.Strangers. Everyone climbs from where they start as strangers, stablemates or family.</param>
/// <param name="Chemistry">How much the hidden chemistry between partners moves their wrestling at most.</param>
/// <param name="Steady">How much of the extra risk of a mistake in a tag match is gone at 100 experience.</param>
/// <param name="FinisherPoints">The most a team finisher that suits the pair adds to the ending.</param>
/// <param name="FinisherFrom">The average rating where that starts. It is full at 100.</param>
/// <param name="FinisherStyles">Which rating each style of finisher asks for.</param>
/// <param name="Most">The most that experience and chemistry can add together. Without it there is no shared limit.</param>
/// <param name="Unsure">How far the staff can stay wrong about a pair's chemistry, however often they see them.</param>
/// <param name="KnownPer">This much experience from before the game counts as one match the staff has seen.</param>
/// <param name="Shows">Chemistry this strong, good or bad, can be noticed in a match.</param>
public sealed record PartnerRules(double Full, double Chemistry, double Steady, double FinisherPoints, double FinisherFrom, Dictionary<string, string> FinisherStyles, double Most = 1, double Unsure = 0.12, double KnownPer = 10, double Shows = 0.35)
{
    /// <summary>The chemistry that still counts for a pair with this teamwork, so the two together stay under the limit.</summary>
    public double Within(double teamwork, double chemistry, double effect) => Chemistry <= 0 ? chemistry : Math.Min(chemistry, ((1 + Most) / (1 + effect * teamwork) - 1) / Chemistry);

    /// <summary>Teamwork for this much experience, 0 to 100. The first matches together teach the most.</summary>
    public double Teamwork(double start, double experience) => start + (Full - start) * (1 - Math.Pow(1 - Calc.Clamp(experience) / 100, 2));

    public double Finisher(string? style, IReadOnlyList<Worker> team)
    {
        if (style == null || !FinisherStyles.TryGetValue(style, out string? rating)) return 0;
        double suits = team.Average(w => rating switch { "brawling" => w.Brawling, "speed" => w.Speed, "technical" => w.Technical, _ => 0 });
        return FinisherPoints * Calc.Clamp((suits - FinisherFrom) / (100 - FinisherFrom), 0, 1);
    }
}
/// <summary>Stables, Section 26 of the design. A stable's name only helps members who are less popular than it is, and only when at least two of them appear together. It changes how big a name counts, so it can't be added on top of anything.</summary>
/// <param name="Fewest">Members a stable needs before its name counts.</param>
/// <param name="Leader">Share of its popularity that comes from the leader. Second is the share of each of the next two, and Rest the share of everybody else together.</param>
/// <param name="Pull">How much of the difference with the stable a smaller name gets, up to PullMax.</param>
/// <param name="ReputationMax">How far what they did together can move the stable's popularity, up or down.</param>
/// <param name="NightMax">The most one show can move the reputation.</param>
/// <param name="Drift">What is forgotten in a week when they aren't seen together.</param>
public sealed record StableRules(int Fewest, double Leader, double Second, double Rest, double Pull, double PullMax, double ReputationMax, double Win, double Loss, double Title, double GoodAngle, double GoodFrom, double BadAngle, double BadBelow, double NightMax, double Drift)
{
    public double Popularity(double leader, IEnumerable<double> others, double reputation)
    {
        var rest = others.OrderDescending().ToList();
        double sum = Leader * leader, share = Leader;
        foreach (double x in rest.Take(2)) { sum += Second * x; share += Second; }
        if (rest.Count > 2) { sum += Rest * rest.Skip(2).Average(); share += Rest; }
        return Calc.Clamp(sum / share + reputation);
    }
    /// <summary>The reputation after a show. The further it already is from zero, the harder it is to push it further, so it settles at how well they usually do instead of always ending at the limit.</summary>
    public double Moved(double reputation, double points)
    {
        points = Math.Clamp(points, -NightMax, NightMax);
        return Math.Clamp(reputation + points * (points * reputation > 0 ? Math.Max(0, 1 - Math.Abs(reputation) / ReputationMax) : 1), -ReputationMax, ReputationMax);
    }
    public double Extra(double stable, double own) => Calc.Clamp((stable - own) * Pull, 0, PullMax);
}
public sealed record StorylineRules(double NoFeud, double Base, double Advance, double Rematch, int RematchMax);
public sealed record LuckRules(double Performance, double ConsistencyBase, double ConsistencyEffect, double ShowMood, double SegmentMood, double DrawLimit, double FinalLimit);
public sealed record EventRules(double BotchBase, double BotchConsistency, double BotchRisk, double BotchStandardFactor, double BotchMin, double BotchMax, double Magic, double MagicMin, double MagicMax,
    double InjuryBase, double InjuryStiffness, double InjuryCondition, double InjuryWq, double InjuryWeeksMin, double InjuryWeeksMax);
public sealed record AfterRules(double CostBase, double CostStiffness, double CostCeiling, double CostStamina, double CostCarry, double RecoveryPerDay, double MomentumKeep, double MomentumResult,
    double MomentumCr, double OverRate, double UsualBase, double UsualPopularity, double OverResult, double OverGiant, double OverGiantLoss, double OverLimit,
    MoraleRules? Morale = null);
/// <summary>What a match does to someone's mood, on top of how they felt about the effort request.</summary>
public sealed record MoraleRules(double QualityFrom, double Quality, double QualityMin, double QualityMax, double Win, double CleanLoss, double CleanLossGap, double CleanLossMax, double Forced, double Unhappy, double Hurt, double Limit);
public sealed record ShowRatingRules(double MainEvent);
/// <summary>
/// Everything on a show has an intensity from 0 to 1. Above Calm it tires the crowd, below Calm it lets them recover. Match intensity comes from the pace the wrestlers really worked at, the length, the match type and how worked up the crowd got.
/// Endurance is what a big event adds. Curve makes a slightly tired crowd cost little and an exhausted one cost a lot. A match shorter than FollowMinutes moves the excitement less. The wind rules decide how far an eagerly awaited match can push the crowd's tiredness aside.
/// </summary>
public sealed record PacingRules(double Calm, double Tire, double Rest, double RestSpan, double Full, double Base, double Pace, double Comedy, double LongFrom, double Long, double ReactFrom, double React, double Toll,
    double Endurance, double EnduranceFrom, double Wind, double WindFrom, double WindFull, double FollowMinutes, double Curve, Dictionary<string, double> Scenes);
/// <summary>The rules a full night adds to a scene: repeats, talking twice in a row, long waits for a match, backstage settings and what it does to the people in it.</summary>
public sealed record SegmentRules(double SamePerson, double InARow, double DryMinutes, double DryLoss, double FullMinutes, double Backstage, double Mood, double Delivery, double DeliveryFrom, double DeliveryLimit, double NeverClose,
    double Over, double OverFrom, double OverLimit, double TalkFatigue, double FightFatigue, double FeudFrom);
public sealed record AudienceRules(double Smartness, Dictionary<string, double> Tastes);
