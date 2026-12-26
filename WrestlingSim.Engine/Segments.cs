namespace WrestlingSim.Engine;

/// <summary>The interviews and angles that can stand on their own on a card.</summary>
public enum SegmentType { Interview, Promo, Confrontation, Challenge, ContractSigning, StareDown, Handshake, Entrance, Attack, Brawl, Interruption, Betrayal, Alliance, Celebration, Tantrum }

/// <summary>One interview or angle, and where it falls in the night.</summary>
public sealed record Segment
{
    public required SegmentType Type { get; init; }
    /// <summary>Who does it.</summary>
    public required IReadOnlyList<Worker> Lead { get; init; }
    /// <summary>Who it is with, who it happens to, or who it is about.</summary>
    public IReadOnlyList<Worker> Other { get; init; } = [];
    public PostResponse Response { get; init; }
    public IReadOnlyList<Worker> Savers { get; init; } = [];
    public double Minutes { get; init; } = 5;
    public bool Backstage { get; init; }
    /// <summary>How much sense it makes for the newcomers to get involved, -1 to 1.</summary>
    public double Logic { get; init; }
    /// <summary>How close the two sides were before a betrayal, -1 to 1.</summary>
    public double Closeness { get; init; }
    public bool RealTeam { get; init; }
    public bool CanRunOver { get; init; }

    /// <summary>How many talking segments the most heard person here has already had tonight.</summary>
    public int HeardBefore { get; init; }
    public string HeardWho { get; init; } = "";
    /// <summary>The segment just before this one was also talking.</summary>
    public bool AfterTalking { get; init; }
    /// <summary>Minutes since there was any wrestling.</summary>
    public double DryMinutes { get; init; }
}

/// <param name="Talk">Points from the microphone work.</param>
/// <param name="HeatLost">Crowd heat lost to waiting too long for a match.</param>
/// <param name="Hurt">Everyone who starts a later match tonight in pain.</param>
public sealed record SegmentResult(double Rating, IReadOnlyList<PostReason> Reasons, double FeudHeat, double Talk, IReadOnlyList<MomentumChange> Momentum, IReadOnlyDictionary<int, double> Popularity, IReadOnlyDictionary<int, double> Fatigue,
    IReadOnlyDictionary<int, int> InjuryWeeks, IReadOnlyList<Worker> Hurt, int MinutesOver, Worker? RanOver, double HeatLost, Crowd CrowdAfter);

public sealed partial class MatchEngine
{
    public static bool Talks(SegmentType t) => t is SegmentType.Interview or SegmentType.Promo or SegmentType.Confrontation or SegmentType.Challenge or SegmentType.ContractSigning or SegmentType.Interruption;
    public static bool Fights(SegmentType t) => t is SegmentType.Attack or SegmentType.Brawl or SegmentType.Betrayal;
    /// <summary>These only make sense with a second person or side.</summary>
    public static bool NeedsOther(SegmentType t) => t is not (SegmentType.Interview or SegmentType.Promo or SegmentType.Entrance or SegmentType.Celebration or SegmentType.Tantrum);
    /// <summary>These can be about someone, or about nobody in particular.</summary>
    public static bool MayHaveOther(SegmentType t) => t is SegmentType.Interview or SegmentType.Promo or SegmentType.Tantrum;
    /// <summary>The other side is really there. Someone who is only talked about or challenged can be anywhere.</summary>
    public static bool OtherIsThere(SegmentType t) => NeedsOther(t) && t != SegmentType.Challenge;
    public static bool HasResponse(SegmentType t) => t is SegmentType.Attack or SegmentType.Betrayal;

    static PreScene? Pre(SegmentType t) => t switch
    {
        SegmentType.Interview => PreScene.Interview, SegmentType.Promo => PreScene.Promo, SegmentType.Confrontation => PreScene.WarOfWords, SegmentType.Challenge => PreScene.OpenChallenge, SegmentType.ContractSigning => PreScene.ContractSigning,
        SegmentType.StareDown => PreScene.StareDown, SegmentType.Handshake => PreScene.Handshake, SegmentType.Entrance => PreScene.Entrance, SegmentType.Interruption => PreScene.RunInConfronts, _ => null
    };
    static PostScene Post(SegmentType t) => t switch
    {
        SegmentType.Attack => PostScene.LoserAttacks, SegmentType.Brawl => PostScene.PullApart, SegmentType.Betrayal => PostScene.LosersSplit, SegmentType.Alliance => PostScene.RunInJoins, SegmentType.Celebration => PostScene.Celebrate, _ => PostScene.Tantrum
    };

    /// <summary>The time a segment can fill before it drags.</summary>
    public (double From, double To) Room(SegmentType t) => Pre(t) is { } a ? (cfg.PreMatch.Scenes[Snake(a)].From, cfg.PreMatch.Scenes[Snake(a)].To) : (cfg.PostMatch.Scenes[Snake(Post(t))].From, cfg.PostMatch.Scenes[Snake(Post(t))].To);

    /// <summary>
    /// Rate an interview or angle. It scores exactly as the same scene around a match does, plus the rules that only matter over a whole night.
    /// </summary>
    public SegmentResult Play(Segment s, Crowd crowd, Luck? luck = null)
    {
        var g = cfg.Segments ?? throw new InvalidOperationException("These rules are from before interviews and angles.");
        if (s.Lead.Count == 0 || NeedsOther(s.Type) && s.Other.Count == 0) throw new ArgumentException("This segment needs someone who isn't there.");
        var there = s.Lead.Concat(OtherIsThere(s.Type) ? s.Other : []).ToList();
        bool talks = Talks(s.Type), fights = Fights(s.Type);

        var extra = new List<PostReason>();
        if (talks && s.HeardBefore > 0) extra.Add(new($"The crowd had already heard from {s.HeardWho} tonight", g.SamePerson * s.HeardBefore));
        if (talks && s.AfterTalking) extra.Add(new("More talking straight after talking", g.InARow));
        if (talks && g.Mood * (s.Lead.Average(w => w.Morale) - 50) is var mood && Math.Abs(mood) >= 0.5) extra.Add(new(mood > 0 ? "In good spirits" : "Not in the mood for it", mood));
        if (fights && Calc.Clamp(g.Delivery * (0.5 * s.Lead.Average(w => w.Brawling) + 0.5 * (s.Type == SegmentType.Brawl ? s.Other.Average(w => w.Brawling) : s.Other.Average(w => w.Selling)) - g.DeliveryFrom), -g.DeliveryLimit, g.DeliveryLimit) is var real)
            extra.Add(new(real > 0 ? "It looked like a real fight" : "It didn't look like a real fight", real));
        if (s.Type == SegmentType.Betrayal && s.Closeness <= 0 && !s.RealTeam) extra.Add(new("They were never close, so it meant little", g.NeverClose));

        // An interview, a promo and a challenge are carried by whoever is talking. In the rest every side has to hold its own.
        IReadOnlyList<IReadOnlyList<Worker>> voices = OtherIsThere(s.Type) ? [s.Lead, s.Other] : [s.Lead];
        var alone = new StandAlone(s.Lead, s.Other, extra, voices);
        var bk = new Booking { Sides = [s.Lead, s.Other] };
        double rating, feud; int over = 0; Worker? ranOver = null;
        IReadOnlyList<PostReason> reasons; IReadOnlyList<MomentumChange> momentum; IReadOnlyDictionary<int, int> injuries = new Dictionary<int, int>(); Crowd after;
        if (Pre(s.Type) is { } scene)
        {
            var r = Before(bk, new() { Scene = scene, Minutes = s.Minutes, Who = OtherIsThere(s.Type) ? [] : s.Lead, Guests = NeedsGuest(scene) ? s.Lead : [], Logic = s.Logic, CanRunOver = s.CanRunOver, Alone = alone }, crowd, luck);
            (rating, reasons, feud, momentum, over, ranOver, after) = (r.Rating, r.Reasons, r.FeudHeat, r.Momentum, r.MinutesOver, r.RanOver, r.CrowdAfter);
        }
        else
        {
            var r = After(bk, new() { Scene = Post(s.Type), Response = HasResponse(s.Type) ? s.Response : PostResponse.Nobody, Minutes = s.Minutes, Savers = s.Savers, Logic = s.Logic, RealTeam = s.RealTeam, Alone = alone }, crowd, luck);
            (rating, reasons, feud, momentum, injuries, after) = (r.Rating, r.Reasons, r.FeudHeat, r.Momentum, r.InjuryWeeks, r.CrowdAfter);
        }
        if (s.Other.Count == 0) feud = 0;
        double minutes = s.Minutes + over, full = Math.Min(1, minutes / g.FullMinutes), reach = full * (s.Backstage ? g.Backstage : 1);
        // Something short, or shown on the big screen from backstage, moves the people in the building less.
        double heat = crowd.Heat + (after.Heat - crowd.Heat) * reach, lost = g.DryLoss * (Math.Max(0, s.DryMinutes + minutes - g.DryMinutes) - Math.Max(0, s.DryMinutes - g.DryMinutes));
        lost = Math.Min(lost, heat);
        after = after with { Heat = Calc.Clamp(heat - lost) };

        double Fans(Worker w) => Calc.Clamp(g.Over * (rating - g.OverFrom) * full * (talks ? 1 : 0.5), -g.OverLimit, g.OverLimit);
        bool attacked = HasResponse(s.Type);
        var fans = (attacked ? s.Lead : there).Concat(s.Savers).DistinctBy(w => w.Id).ToDictionary(w => w.Id, Fans);
        var tired = there.Concat(s.Savers).DistinctBy(w => w.Id).ToDictionary(w => w.Id, _ => minutes * (fights ? g.FightFatigue : g.TalkFatigue));
        IReadOnlyList<Worker> hurt = attacked && s.Response is not (PostResponse.FightsBack or PostResponse.Save) ? s.Other : [];
        double talk = reasons.Where(r => r.Tag.Contains("microphone") || r.Tag.Contains("interviewer")).Sum(r => r.Points);
        return new(rating, reasons, feud, talk, momentum, fans, tired, injuries, hurt, over, ranOver, lost, after);
    }

    /// <summary>Anyone attacked earlier in the show starts this match hurt, exactly as if it had happened just before the bell.</summary>
    public Booking StartHurt(Booking bk, IEnumerable<int> attacked)
    {
        var ids = attacked.ToHashSet();
        var hurt = bk.Everyone.Where(w => ids.Contains(w.Id) && bk.BeatenDown.All(x => x.Id != w.Id)).ToList();
        return hurt.Count == 0 ? bk : bk with
        {
            BeatenDown = [.. bk.BeatenDown, .. hurt], HurtEarlier = hurt,
            Effort = [.. bk.Effort, .. hurt.Select(w => new Effort(w, -cfg.PreMatch.HurtPoints * 2 / bk.Everyone.Count(), $"{w.Name} was attacked earlier tonight"))]
        };
    }

    /// <summary>A feud that got hot tonight makes this match matter more, even if nobody booked it as part of one.</summary>
    public Booking AddFeud(Booking bk, double tonight) => tonight == 0 ? bk : bk with
    {
        FeudHeat = Calc.Clamp(bk.FeudHeat + tonight), FeudStage = bk.FeudStage == FeudStage.None && cfg.Segments is { } g && tonight >= g.FeudFrom ? FeudStage.Build : bk.FeudStage
    };
}
