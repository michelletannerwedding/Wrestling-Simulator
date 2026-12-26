namespace WrestlingSim.Engine;

public enum PostScene
{
    None, Celebrate, Handshake, HelpUp, Snub, StareDown, LoserAttacks, WinnerAttacks, PullApart, Tantrum, CallOut, LosersSplit, WinnersSplit,
    InterfererAttacksLoser, InterfererAttacksWinner, InterfererCelebrates, WinnerTurns, LoserTurns,
    RunInAttacksWinner, RunInAttacksLoser, RunInAttacksEveryone, RunInChallenges, RunInJoins
}

/// <summary>How a beating ends.</summary>
public enum PostResponse { Nobody, Officials, FightsBack, Save, FakeSave }

public sealed record PostMatch
{
    public required PostScene Scene { get; init; }
    public PostResponse Response { get; init; }
    public double Minutes { get; init; } = 2;
    /// <summary>People who were not in the match and come out afterwards.</summary>
    public IReadOnlyList<Worker> RunIns { get; init; } = [];
    public IReadOnlyList<Worker> Savers { get; init; } = [];
    /// <summary>How much sense the newcomers make, -1 to 1.</summary>
    public double Logic { get; init; }
    /// <summary>The partners who split were a real team.</summary>
    public bool RealTeam { get; init; }
    /// <summary>A segment of its own on the card, with no match before it.</summary>
    internal StandAlone? Alone { get; init; }
}

public sealed record PostReason(string Tag, double Points);
public sealed record MomentumChange(Worker Worker, double Change);
public sealed record PostResult(double Rating, IReadOnlyList<PostReason> Reasons, double FeudHeat, Worker? FeudA, Worker? FeudB, IReadOnlyList<MomentumChange> Momentum,
    IReadOnlyDictionary<int, int> InjuryWeeks, Crowd CrowdAfter);

public sealed partial class MatchEngine
{
    static string Snake<T>(T value) where T : struct, Enum => System.Text.Json.JsonNamingPolicy.SnakeCaseLower.ConvertName(value.ToString());

    /// <summary>Beatings can be stopped, saved or made worse. Nothing else can.</summary>
    public static bool IsAttack(PostScene s) => s is PostScene.LoserAttacks or PostScene.WinnerAttacks or PostScene.LosersSplit or PostScene.WinnersSplit or PostScene.InterfererAttacksLoser or PostScene.InterfererAttacksWinner
        or PostScene.WinnerTurns or PostScene.LoserTurns or PostScene.RunInAttacksWinner or PostScene.RunInAttacksLoser or PostScene.RunInAttacksEveryone;

    public static bool NeedsRunIn(PostScene s) => s is PostScene.RunInAttacksWinner or PostScene.RunInAttacksLoser or PostScene.RunInAttacksEveryone or PostScene.RunInChallenges or PostScene.RunInJoins or PostScene.CallOut;
    public static bool NeedsSaver(PostScene s, PostResponse r) => IsAttack(s) && (r is PostResponse.Save or PostResponse.FakeSave);

    /// <summary>The losing side with the biggest star. In a match with several losers, they are the ones the scene is about.</summary>
    public static IReadOnlyList<Worker> MainLosers(Booking bk) => bk.Sides.Skip(1).MaxBy(s => s.Max(w => w.Over))!;

    /// <summary>Who does it, and who it happens to.</summary>
    public static (IReadOnlyList<Worker> Lead, IReadOnlyList<Worker> Other) Cast(Booking bk, PostMatch pm)
    {
        if (pm.Alone is { } own) return (own.Lead, own.Other);
        IReadOnlyList<Worker> w = bk.Winners, l = MainLosers(bk), i = bk.Interferers, r = pm.RunIns;
        // When partners split, the least popular one turns on the rest.
        (IReadOnlyList<Worker>, IReadOnlyList<Worker>) Split(IReadOnlyList<Worker> side) { var t = side.MinBy(x => x.Over)!; return ([t], side.Where(x => x != t).ToList()); }
        return pm.Scene switch
        {
            PostScene.LoserAttacks or PostScene.Tantrum => (l, w),
            PostScene.LosersSplit => Split(l),
            PostScene.WinnersSplit => Split(w),
            PostScene.InterfererAttacksLoser => (i, l),
            PostScene.InterfererAttacksWinner or PostScene.InterfererCelebrates => (i, w),
            PostScene.WinnerTurns => (w, i),
            PostScene.LoserTurns => (l, i),
            PostScene.RunInAttacksWinner or PostScene.RunInChallenges or PostScene.RunInJoins => (r, w),
            PostScene.RunInAttacksLoser => (r, l),
            PostScene.RunInAttacksEveryone => (r, w.Concat(l).ToList()),
            PostScene.CallOut => (w, r),
            _ => (w, l)
        };
    }

    /// <summary>Rate what happens after the bell. It has its own rating and never changes the rating of the match.</summary>
    public PostResult After(Booking bk, PostMatch pm, Crowd crowd, Luck? luck = null)
    {
        var p = cfg.PostMatch;
        var none = new Dictionary<int, int>();
        if (pm.Scene == PostScene.None) return new(0, [], 0, null, null, [], none, crowd);
        var scene = p.Scenes[Snake(pm.Scene)];
        bool attack = IsAttack(pm.Scene);
        var answer = attack ? p.Responses[Snake(pm.Response)] : new ResponseRules(0, 0, 0);
        var (lead, other) = Cast(bk, pm);
        if (lead.Count == 0 || other.Count == 0 && pm.Alone == null) throw new ArgumentException("This scene needs someone who isn't there.");
        bool saved = NeedsSaver(pm.Scene, pm.Response);
        if (saved && pm.Savers.Count == 0) throw new ArgumentException("Nobody has been picked to make the save.");

        var reasons = new List<PostReason>();
        double rating = 50;
        void Add(string tag, double points) { if (Math.Abs(points) < 1e-9) return; reasons.Add(new(tag, points)); rating += points; }
        var cast = lead.Concat(other).Concat(saved ? pm.Savers : []).ToList();
        var draws = cast.Select(w => Draw(w, crowd.TopOver)).ToList();
        double star = 0.6 * draws.Max() + 0.4 * draws.Average();
        Add(star >= 60 ? "Big names involved" : star < 45 ? "Not enough star power" : "Decent names involved", p.Star * (star - 50));
        Add(scene.Base >= 60 ? "A scene people talk about" : scene.Base > 50 ? "A solid scene" : "A simple scene", p.Scene * (scene.Base - 50) * 2);
        Add((crowd.Heat >= 50, pm.Alone != null) switch { (true, false) => "The crowd was still hot", (false, false) => "The crowd had gone quiet", (true, true) => "The crowd was warm", _ => "The crowd was quiet" }, p.Energy * (crowd.Heat * (1 - cfg.Crowd.FatigueDrag * crowd.Fatigue / 100) - 50));

        string a = SideDisposition(lead), b = SideDisposition(other);
        bool turn = pm.Scene is PostScene.LosersSplit or PostScene.WinnersSplit;
        if (attack && !turn)
        {
            if (a == "Heel" && b == "Face") Add("A villain attacking a hero", p.HeelOnFace);
            else if (a == "Face" && b == "Face") Add("Out of character for a hero", p.OutOfCharacter);
        }
        if (pm.Scene is PostScene.Handshake or PostScene.HelpUp)
        {
            if (a == "Face" && b == "Face") Add("Two heroes showing respect", p.FriendlyFaces);
            else if (a == "Heel") Add("Villains don't do respect", p.FriendlyHeels);
        }
        // These two are mostly talking, so charisma decides how well they go.
        if (pm.Scene is PostScene.CallOut or PostScene.RunInChallenges)
        {
            double talk = Calc.Clamp(p.Talk * (lead.Max(w => w.Charisma) - p.TalkFrom), -p.TalkLimit, p.TalkLimit);
            Add(talk > 0 ? "Great on the microphone" : "Struggled on the microphone", talk);
        }
        if (turn && pm.RealTeam) Add("A real team falling apart", p.RealTeamSplit);
        if (NeedsRunIn(pm.Scene) || saved) Add(pm.Logic > 0 ? "It made sense who came out" : "No clear reason for them to come out", p.Logic * pm.Logic);
        if (pm.RunIns.Count > 1 && NeedsRunIn(pm.Scene)) Add("More than one person came out", p.TwoRunIns);
        if (attack) Add(pm.Response switch
        {
            PostResponse.Officials => "Officials broke it up", PostResponse.FightsBack => "The victim fought back", PostResponse.Save => "The save", PostResponse.FakeSave => "The fake save", _ => "Nobody stopped it"
        }, answer.Bonus);
        if (attack && pm.Response == PostResponse.Save) { if (SideDisposition(pm.Savers) == "Face") Add("A hero to the rescue", p.FaceSave); else if (SideDisposition(pm.Savers) == "Heel") Add("An odd person to make the save", p.HeelSave); }
        foreach (var x in pm.Alone?.Extra ?? []) Add(x.Tag, x.Points);
        // A save or a fight back needs a little more time.
        double to = scene.To + (saved || attack && pm.Response == PostResponse.FightsBack ? 2 : 0), from = scene.From + (saved ? 1 : 0);
        if (pm.Minutes > to) Add("Went on too long", Math.Max(-30, p.Long * (pm.Minutes - to)));
        if (pm.Minutes < from) Add("Over too quickly", p.Short * (from - pm.Minutes));
        if (luck != null) { double z = p.Luck * luck.Normal("post", 2.5); Add(z > 0 ? "It came off well" : "It came off a little flat", z); }
        double cap = cfg.Crowd.SoftCap;
        double final = Calc.Clamp(rating > cap ? cap + (100 - cap) * (1 - Math.Exp(-(rating - cap) / (100 - cap))) : rating);
        if (final != rating) reasons.Add(new("Score limit", final - rating));

        var hurt = new Dictionary<int, int>();
        if (luck != null && attack)
            foreach (var w in other)
                if (luck.Uniform($"posthurt{w.Id}") < p.Injury * scene.Danger * answer.Danger)
                    hurt[w.Id] = InjuryWeeks(w, luck.Uniform($"postweeks{w.Id}"));
        var momentum = new List<MomentumChange>();
        if (attack)
        {
            momentum.AddRange(lead.Select(w => new MomentumChange(w, p.AttackerMomentum)));
            momentum.AddRange(other.Select(w => new MomentumChange(w, pm.Response == PostResponse.FightsBack ? 0 : p.VictimMomentum)));
            if (saved) momentum.AddRange(pm.Savers.Select(w => new MomentumChange(w, p.SaverMomentum)));
        }
        double feud = scene.Feud == 0 ? 0 : (scene.Feud + Math.Sign(scene.Feud) * answer.Feud) * (0.5 + final / 100);
        var u = cfg.CrowdUpdate;
        var after = crowd with { Heat = Calc.Clamp(crowd.Heat + p.HeatFollow * (final - crowd.Heat)), Fatigue = cfg.Pacing == null ? Calc.Clamp(crowd.Fatigue + u.FatigueRate * pm.Minutes * (attack ? 0.5 : -0.2)) : Tire(crowd, SceneIntensity(Snake(pm.Scene)), pm.Minutes).Fatigue };
        return new(final, reasons, feud, lead.MaxBy(w => w.Over), other.MaxBy(w => w.Over), momentum, hurt, after);
    }
}
