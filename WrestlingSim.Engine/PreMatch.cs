namespace WrestlingSim.Engine;

public enum PreScene
{
    None, Interview, Promo, WarOfWords, OpenChallenge, ContractSigning, StareDown, Handshake, Entrance, Attack, Brawl, RunInConfronts, RunInAttacks, RunInWatches
}

public sealed record PreMatch
{
    public required PreScene Scene { get; init; }
    /// <summary>The time limit the booker gives the segment.</summary>
    public double Minutes { get; init; } = 3;
    /// <summary>The side that does it, or that it happens to. Empty means everyone in the match.</summary>
    public IReadOnlyList<Worker> Who { get; init; } = [];
    /// <summary>People who are not in the match but take part before it.</summary>
    public IReadOnlyList<Worker> Guests { get; init; } = [];
    /// <summary>How much sense the guests make, -1 to 1.</summary>
    public double Logic { get; init; }
    /// <summary>Wrestlers with a poor attitude can talk past their time limit.</summary>
    public bool CanRunOver { get; init; }
    /// <summary>A segment of its own on the card, with no match after it.</summary>
    internal StandAlone? Alone { get; init; }
}

/// <summary>What a segment on its own adds to a scene: exactly who does it, who it is aimed at, and points from the rest of the night.</summary>
internal sealed record StandAlone(IReadOnlyList<Worker> Lead, IReadOnlyList<Worker> Other, IReadOnlyList<PostReason> Extra, IReadOnlyList<IReadOnlyList<Worker>> Talkers);

public sealed record PreResult(double Rating, IReadOnlyList<PostReason> Reasons, double FeudHeat, Worker? FeudA, Worker? FeudB, IReadOnlyList<MomentumChange> Momentum,
    int MinutesOver, Worker? RanOver, Crowd CrowdAfter);

public sealed partial class MatchEngine
{
    public static bool NeedsGuest(PreScene s) => s is PreScene.RunInConfronts or PreScene.RunInAttacks or PreScene.RunInWatches;
    /// <summary>One side has to be picked for these.</summary>
    public static bool NeedsWho(PreScene s) => s is PreScene.Interview or PreScene.Promo or PreScene.OpenChallenge or PreScene.Entrance or PreScene.Attack or PreScene.RunInAttacks;
    /// <summary>An interview can also be with everyone at once.</summary>
    public static bool CanBeEveryone(PreScene s) => s == PreScene.Interview;

    /// <summary>Who does it, and who it is aimed at.</summary>
    public static (IReadOnlyList<Worker> Lead, IReadOnlyList<Worker> Other) Cast(Booking bk, PreMatch pm)
    {
        if (pm.Alone is { } own) return (own.Lead, own.Other);
        IReadOnlyList<Worker> Rivals(IReadOnlyList<Worker> side) => bk.Sides.Where(s => !s.Any(w => side.Any(x => x.Id == w.Id))).MaxBy(s => s.Max(w => w.Over)) ?? [];
        if (pm.Scene == PreScene.RunInAttacks) return (pm.Guests, pm.Who);
        if (NeedsGuest(pm.Scene)) return (pm.Guests, bk.Everyone.ToList());
        return NeedsWho(pm.Scene) && pm.Who.Count > 0 ? (pm.Who, Rivals(pm.Who)) : (bk.Sides[0], bk.Sides.Skip(1).SelectMany(s => s).ToList());
    }

    /// <summary>Anyone attacked before the bell starts the match hurt.</summary>
    public static IReadOnlyList<Worker> BeatenDown(Booking bk, PreMatch pm) => pm.Scene is PreScene.Attack or PreScene.RunInAttacks ? Cast(bk, pm).Other : [];

    /// <summary>
    /// Rate what happens before the bell. It has its own rating. It reaches the match only through the crowd, the feud and anyone who was hurt.
    /// </summary>
    public PreResult Before(Booking bk, PreMatch pm, Crowd crowd, Luck? luck = null)
    {
        var p = cfg.PreMatch;
        if (pm.Scene == PreScene.None) return new(0, [], 0, null, null, [], 0, null, crowd);
        if (NeedsGuest(pm.Scene) && pm.Guests.Count == 0) throw new ArgumentException("This scene needs someone who isn't there.");
        var scene = p.Scenes[Snake(pm.Scene)];
        var (lead, other) = Cast(bk, pm);
        if (lead.Count == 0 || other.Count == 0 && pm.Alone == null) throw new ArgumentException("Pick who does this before the match.");
        bool everyone = pm.Who.Count == 0 && !NeedsGuest(pm.Scene), oneSided = NeedsWho(pm.Scene) && !everyone;

        var reasons = new List<PostReason>();
        double rating = 50;
        void Add(string tag, double points) { if (Math.Abs(points) < 1e-9) return; reasons.Add(new(tag, points)); rating += points; }

        // The people on show carry the scene. When one side is on its own, the other side barely counts.
        var draws = (oneSided && pm.Scene is not (PreScene.Attack or PreScene.RunInAttacks) ? lead : lead.Concat(other)).Select(w => Draw(w, crowd.TopOver)).ToList();
        double star = 0.6 * draws.Max() + 0.4 * draws.Average();
        Add(star >= 60 ? "Big names involved" : star < 45 ? "Not enough star power" : "Decent names involved", p.Star * (star - 50));
        Add((scene.Base >= 60, pm.Alone != null) switch { (true, false) => "An opener people talk about", (false, false) => "A solid opener", (true, true) => "The kind of segment people talk about", _ => "A solid segment" }, p.Scene * (scene.Base - 50) * 2);
        Add(crowd.Heat >= 50 ? "The crowd was warm" : "The crowd was quiet", p.Energy * (crowd.Heat * (1 - cfg.Crowd.FatigueDrag * crowd.Fatigue / 100) - 50));

        // Each side is as good on the microphone as its best talker. When more than one side talks, the weaker one matters most.
        var talkers = (pm.Alone?.Talkers ?? (NeedsGuest(pm.Scene) || oneSided ? [lead] : bk.Sides)).Select(s => s.MaxBy(w => w.Charisma)!).ToList();
        double talk = 0;
        if (scene.Talk > 0)
        {
            double voice = 0.6 * talkers.Min(w => w.Charisma) + 0.4 * talkers.Max(w => w.Charisma);
            talk = Calc.Clamp(p.Talk * (voice - p.TalkFrom), -p.TalkLimit, p.TalkLimit) * scene.Talk;
            // An interviewer covers for a weak talker, and holds a great one back a little.
            if (pm.Scene == PreScene.Interview) talk *= talk > 0 ? p.InterviewGood : p.InterviewBad;
            Add(talk > 0 ? "Great on the microphone" : pm.Scene == PreScene.Interview ? "The interviewer had to help" : "Struggled on the microphone", talk);
        }

        string a = SideDisposition(lead), b = SideDisposition(other);
        if (pm.Scene is PreScene.Attack or PreScene.RunInAttacks)
        {
            if (a == "Heel" && b == "Face") Add("A villain attacking a hero", p.HeelOnFace);
            else if (a == "Face" && b == "Face") Add("Out of character for a hero", p.OutOfCharacter);
        }
        else if (pm.Scene is PreScene.WarOfWords or PreScene.ContractSigning or PreScene.StareDown or PreScene.Brawl && a != b && a != "Tweener" && b != "Tweener") Add("A hero facing a villain", p.Opposites);
        if (pm.Scene == PreScene.Handshake)
        {
            if (a == "Face" && b == "Face") Add("Two heroes showing respect", p.FriendlyFaces);
            else if (a == "Heel" || b == "Heel") Add("Villains don't do respect", p.FriendlyHeels);
        }
        if (NeedsGuest(pm.Scene)) Add(pm.Logic > 0 ? "It made sense who came out" : "No clear reason for them to come out", p.Logic * pm.Logic);
        if (pm.Guests.Count > 1 && NeedsGuest(pm.Scene)) Add("More than one person came out", p.TwoGuests);

        foreach (var x in pm.Alone?.Extra ?? []) Add(x.Tag, x.Points);

        int over = 0;
        Worker? ranOver = null;
        if (luck != null && pm.CanRunOver && scene.Talk > 0)
        {
            var worst = talkers.MinBy(w => w.Attitude)!;
            if (luck.Uniform("runover") < p.OverBase + p.OverAttitude * (100 - worst.Attitude) / 100)
                (ranOver, over) = (worst, 1 + (int)(p.OverMax * luck.Uniform("runover_by") * 0.999));
        }
        double minutes = pm.Minutes + over;
        if (minutes > scene.To) Add("Went on too long", Math.Max(-30, p.Long * (minutes - scene.To)));
        if (minutes < scene.From) Add("Over too quickly", p.Short * (scene.From - minutes));
        if (luck != null) { double z = p.Luck * luck.Normal("pre", 2.5); Add(z > 0 ? "It came off well" : "It came off a little flat", z); }
        double cap = cfg.Crowd.SoftCap;
        double final = Calc.Clamp(rating > cap ? cap + (100 - cap) * (1 - Math.Exp(-(rating - cap) / (100 - cap))) : rating);
        if (final != rating) reasons.Add(new("Score limit", final - rating));

        var momentum = new List<MomentumChange>();
        if (pm.Scene is PreScene.Attack or PreScene.RunInAttacks)
        {
            momentum.AddRange(lead.Select(w => new MomentumChange(w, p.AttackerMomentum)));
            momentum.AddRange(other.Select(w => new MomentumChange(w, p.VictimMomentum)));
        }
        else if (Math.Abs(talk) >= p.TalkMomentumFrom) momentum.AddRange(talkers.Select(w => new MomentumChange(w, Math.Sign(talk) * p.TalkMomentum)));
        var u = cfg.CrowdUpdate;
        // Talking inside its best length costs nothing. Fighting and overlong talking tire the crowd before the match even starts.
        double tiring = scene.Talk > 0 ? Math.Max(0, minutes - scene.To) : 0.5 * minutes;
        var after = crowd with { Heat = Calc.Clamp(crowd.Heat + p.HeatFollow * (final - crowd.Heat)), Fatigue = cfg.Pacing == null ? Calc.Clamp(crowd.Fatigue + u.FatigueRate * tiring) : Tire(crowd, SceneIntensity(Snake(pm.Scene)) + (minutes > scene.To ? 0.3 : 0), minutes).Fatigue };
        return new(final, reasons, scene.Feud * (0.5 + final / 100), lead.MaxBy(w => w.Over), other.MaxBy(w => w.Over), momentum, over, ranOver, after);
    }

    /// <summary>Carry the segment into the match: more or less feud heat, and anyone who was attacked starts hurt.</summary>
    public Booking Carry(Booking bk, PreMatch pm, PreResult res)
    {
        var hurt = BeatenDown(bk, pm);
        return bk with
        {
            // Heat with an outsider belongs to a different feud.
            FeudHeat = NeedsGuest(pm.Scene) ? bk.FeudHeat : Calc.Clamp(bk.FeudHeat + res.FeudHeat),
            BeatenDown = hurt,
            Effort = [.. bk.Effort, .. hurt.Select(w => new Effort(w, -cfg.PreMatch.HurtPoints * 2 / bk.Everyone.Count(), $"{w.Name} was hurt before the bell"))]
        };
    }
}
