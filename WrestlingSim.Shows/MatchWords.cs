using WrestlingSim.Data;
using WrestlingSim.Engine;

namespace WrestlingSim.Shows;

public sealed record SceneChoice(PostScene Value, string Label);
/// <summary>A side as the booker sees it: who is in it so far, how many places it has, and what to call it while it is empty.</summary>
public sealed record SideOnScreen(IReadOnlyList<Worker> Workers, int Size, string Title);

/// <summary>Turns bookings and results into plain sentences. The match test, the show and the saved records all use the same words.</summary>
public sealed class MatchWords(World world)
{
    public static string Mins(double m) => m == 1 ? "1 minute" : $"{m:F0} minutes";
    /// <summary>A match rating the way fans write it down, in quarter stars. 50 is two stars, and five stars need 97 or more.</summary>
    public static string Stars(double rating)
    {
        double q = Math.Clamp(Math.Floor((rating - 19) / 15.6 * 4 + 1e-9) / 4, 0, 5);
        int whole = (int)q;
        string part = (q - whole) switch { .25 => "¼", .5 => "½", .75 => "¾", _ => "" };
        return q == 0 ? "No stars" : $"{(whole == 0 ? "" : whole)}{part} {(q <= 1 ? "star" : "stars")}";
    }
    /// <summary>"Ladder match", but just "Street Fight".</summary>
    public static string Kind(string type) => type is "Street Fight" ? type : $"{type} match";
    public static string Signed(double p) => $"{(p > 0 ? "+" : "−")}{Math.Abs(p):F0}";
    public static ReasonLine Line(string tag, double points) => new(Capital(tag), Signed(points));
    /// <summary>Start a sentence with a capital, but leave a name such as nWo Sting the way he writes it.</summary>
    public static string Capital(string s) => s.Length > 1 && char.IsLower(s[0]) && char.IsUpper(s[1]) ? s : s.Length == 0 ? s : char.ToUpper(s[0]) + s[1..];
    /// <summary>Several matches in one line. Titles that hold an "and" of their own need something stronger than another one between them.</summary>
    public static string Titles(IReadOnlyList<string> s) => s.Any(x => x.Contains(" and ") || x.Contains(',')) ? string.Join("; ", s) : Join(s);
    /// <summary>A long list of names, cut off before it stops being readable.</summary>
    public static string Few(IReadOnlyList<string> s, int most = 6) => s.Count <= most + 1 ? Join(s) : $"{string.Join(", ", s.Take(most))} and {s.Count - most} others";
    public static string Join(IReadOnlyList<string> s) => s.Count == 0 ? "" : s.Count == 1 ? s[0] : $"{string.Join(", ", s.Take(s.Count - 1))} and {s[^1]}";

    /// <summary>A real team goes by its name, a big side by its biggest star.</summary>
    public string SideName(IReadOnlyList<Worker> side) => world.TeamName(side) ?? (side.Count <= 2 ? Join(side.Select(w => w.Name).ToList()) : $"Team {side.MaxBy(w => w.Over)!.Name}");

    public string Headline(Booking bk)
    {
        var sides = bk.Sides;
        var names = sides.Select(SideName).ToList();
        string[] count = ["", "", "two", "three", "four", "five", "six"];
        bool many = sides[0].Count > 1, teams = sides.Any(x => x.Count > 1);
        // Naming every team in a big match is hard to follow, so only the winners are named.
        bool crowded = sides.Count > 4 || sides.Count > 2 && teams;
        string group = teams ? "teams" : "wrestlers";
        string a = names[0], b = crowded ? $"{count[sides.Count - 1]} other {group}" : Join(names.Skip(1).ToList());
        string beat = many ? "beat" : "beats", who = Join(bk.Interferers.Select(w => w.Name).ToList());
        bool helped = bk.Interferers.Count > 0;
        if (bk.OffScript) return $"{a} {(many ? "go" : "goes")} off script and {beat} {b}";
        if (crowded && !bk.HasWinner)
            return char.ToUpper(count[sides.Count][0]) + count[sides.Count][1..] + $" {group} {(bk.Finish == Finish.Draw ? "go to a draw" : "fight to no contest")}";
        return bk.Finish switch
        {
            Finish.Clean => $"{a} {beat} {b}",
            Finish.Cheating => $"{a} {(many ? "cheat" : "cheats")} to beat {b}",
            Finish.Interference => $"{a} {beat} {b} with help from {who}",
            Finish.Backfire => $"{a} {beat} {b} after {who} {(bk.Interferers.Count > 1 ? "get" : "gets")} it wrong",
            Finish.Disqualification => $"{a} {beat} {b} by disqualification" + (helped ? $" after {who} {(bk.Interferers.Count > 1 ? "attack" : "attacks")}" : ""),
            Finish.Draw => $"{Join(names)} go to a draw",
            _ => helped ? $"{string.Join(" vs ", names)} is thrown out after {who} {(bk.Interferers.Count > 1 ? "attack" : "attacks")} everyone" : $"{string.Join(" vs ", names)} ends in no contest"
        };
    }

    public static IReadOnlyList<ReasonLine> TopReasons(IReadOnlyList<PostReason> reasons) =>
        reasons.Where(x => Math.Abs(x.Points) >= 1 && x.Tag != "Score limit").OrderByDescending(x => Math.Abs(x.Points)).Take(5).Select(x => Line(x.Tag, x.Points)).ToList();

    /// <summary>What a segment leaves behind: feud heat, crowd heat and momentum.</summary>
    public static List<string> Effects(double feud, Worker? a, Worker? b, Crowd before, Crowd after, IReadOnlyList<MomentumChange> momentum)
    {
        var effects = new List<string>();
        if (a != null && b != null && Math.Abs(feud) >= 1) effects.Add($"Feud between {a.Name} and {b.Name}: {Signed(feud)} heat");
        effects.Add($"Crowd heat: {before.Heat:F0} to {after.Heat:F0}");
        var up = momentum.Where(m => m.Change > 0).Select(m => m.Worker.Name).ToList(); var down = momentum.Where(m => m.Change < 0).Select(m => m.Worker.Name).ToList();
        if (up.Count is > 0 and <= 4) effects.Add($"Gains momentum: {Join(up)}");
        if (down.Count is > 0 and <= 4) effects.Add($"Loses momentum: {Join(down)}");
        return effects;
    }

    public string OpenerStory(Booking bk, PreMatch pm, IReadOnlyList<IReadOnlyList<Worker>> screen)
    {
        var (lead, other) = MatchEngine.Cast(bk, pm);
        // Read the names in the order they are on screen, so the story never gives the winner away.
        string all = screen.Count > 2 ? "Everyone in the match" : Join(screen.Select(s => SideName(s)).ToList()), a = SideName(lead), b = SideName(other), g = Join(pm.Guests.Select(w => w.Name).ToList());
        bool many = lead.Count > 1;
        return pm.Scene switch
        {
            PreScene.Interview => pm.Who.Count == 0 ? $"{all} {(screen.Count > 2 ? "is" : "are")} interviewed in the ring." : $"{a} {(many ? "are" : "is")} interviewed in the ring.",
            PreScene.Promo => $"{a} {(many ? "take" : "takes")} the microphone and {(many ? "talk" : "talks")} to the crowd.",
            PreScene.WarOfWords => $"{all} {(screen.Count > 2 ? "argues" : "argue")} on the microphones.",
            PreScene.OpenChallenge => $"{a} {(many ? "make" : "makes")} an open challenge, and {b} {(other.Count > 1 ? "answer" : "answers")}.",
            PreScene.ContractSigning => $"{all} {(screen.Count > 2 ? "signs" : "sign")} the contract in the ring.",
            PreScene.StareDown => screen.Count > 2 ? "Everyone in the match stares down the others." : $"{all} stare each other down.",
            PreScene.Handshake => $"{all} {(screen.Count > 2 ? "shakes" : "shake")} hands.",
            PreScene.Entrance => $"{a} {(many ? "get" : "gets")} a special entrance.",
            PreScene.Attack => $"{a} {(many ? "attack" : "attacks")} {b} before the bell.",
            PreScene.Brawl => $"{all} {(screen.Count > 2 ? "brawls" : "brawl")} before the bell.",
            PreScene.RunInConfronts => $"{g} {(many ? "come" : "comes")} out to confront {(screen.Count > 2 ? "everyone in the match" : all)}.",
            PreScene.RunInAttacks => $"{g} {(many ? "attack" : "attacks")} {b} before the bell.",
            _ => $"{g} {(many ? "take seats" : "takes a seat")} at ringside to watch."
        };
    }

    public string SceneStory(PostMatch pm, IReadOnlyList<Worker> lead, IReadOnlyList<Worker> other, string label)
    {
        string a = SideName(lead), b = SideName(other), run = Join(pm.RunIns.Select(w => w.Name).ToList()), save = Join(pm.Savers.Select(w => w.Name).ToList());
        string text = pm.Scene switch
        {
            PostScene.CallOut => $"{a} {(lead.Count > 1 ? "call" : "calls")} out {run}",
            PostScene.RunInAttacksWinner or PostScene.RunInAttacksLoser => $"{run} {(pm.RunIns.Count > 1 ? "come" : "comes")} out and {(pm.RunIns.Count > 1 ? "attack" : "attacks")} {b}",
            PostScene.RunInAttacksEveryone => $"{run} {(pm.RunIns.Count > 1 ? "come" : "comes")} out and {(pm.RunIns.Count > 1 ? "attack" : "attacks")} everyone",
            PostScene.RunInChallenges => $"{run} {(pm.RunIns.Count > 1 ? "come" : "comes")} out to challenge {b}",
            PostScene.RunInJoins => $"{run} {(pm.RunIns.Count > 1 ? "come" : "comes")} out and {(pm.RunIns.Count > 1 ? "join" : "joins")} forces with {b}",
            PostScene.LosersSplit or PostScene.WinnersSplit => $"{a} turns on {b}",
            _ => label
        };
        if (!MatchEngine.IsAttack(pm.Scene)) return Stop(text);
        return text + pm.Response switch
        {
            PostResponse.Officials => ", until officials break it up.",
            PostResponse.FightsBack => $", but {b} {(other.Count > 1 ? "fight" : "fights")} back.",
            PostResponse.Save => $", until {save} {(pm.Savers.Count > 1 ? "make" : "makes")} the save.",
            PostResponse.FakeSave => $". {save} {(pm.Savers.Count > 1 ? "run" : "runs")} out to help, then {(pm.Savers.Count > 1 ? "join" : "joins")} in on the attack.",
            _ => ", and nobody stops it."
        };
    }

    string Name(IReadOnlyList<Worker> side, string empty) => side.Count == 0 ? empty : SideName(side);

    /// <summary>The scenes that make sense after this ending, using real names. Interference is null when nobody interferes.</summary>
    public List<SceneChoice> Scenes(IReadOnlyList<SideOnScreen> sides, int winner, bool decided, InterferenceKind? interference, IReadOnlyList<Worker> interferers)
    {
        var win = decided ? sides[winner] : sides[0];
        var rest = sides.Where(s => s != win).ToList();
        var lose = rest.All(s => s.Workers.Count > 0) ? rest.MaxBy(s => s.Workers.Max(w => w.Over))! : rest[0];
        string w = Name(win.Workers, decided ? "The winner" : win.Title), l = Name(lose.Workers, decided ? "The loser" : lose.Title);
        bool ws = win.Size > 1, ls = lose.Size > 1;
        string V(bool many, string one, string more) => many ? more : one;
        List<SceneChoice> all = [new(PostScene.None, "Nothing, the show moves on")];
        void Add(PostScene s, string text) => all.Add(new(s, text));
        if (decided) Add(PostScene.Celebrate, $"{w} {V(ws, "celebrates", "celebrate")}");
        Add(PostScene.Handshake, $"{w} and {l} shake hands");
        if (decided) { Add(PostScene.HelpUp, $"{w} {V(ws, "helps", "help")} {l} up"); Add(PostScene.Snub, $"{l} {V(ls, "refuses", "refuse")} a handshake"); }
        Add(PostScene.StareDown, $"{w} and {l} stare each other down");
        Add(PostScene.LoserAttacks, $"{l} {V(ls, "beats", "beat")} up {w}");
        Add(PostScene.WinnerAttacks, decided ? $"{w} {V(ws, "keeps", "keep")} beating up {l}" : $"{w} {V(ws, "beats", "beat")} up {l}");
        Add(PostScene.PullApart, "They keep brawling until they are pulled apart");
        if (decided) Add(PostScene.Tantrum, $"{l} {V(ls, "throws", "throw")} a tantrum");
        if (ls) Add(PostScene.LosersSplit, decided ? "The losing team turns on each other" : $"{l} turn on each other");
        if (ws) Add(PostScene.WinnersSplit, decided ? "The winning team turns on each other" : $"{w} turn on each other");
        if (interference != null)
        {
            string i = Name(interferers, "Whoever interfered");
            bool many = interferers.Count > 1;
            Add(PostScene.InterfererAttacksLoser, $"{i} {V(many, "beats", "beat")} up {l}");
            Add(PostScene.InterfererAttacksWinner, $"{i} {V(many, "beats", "beat")} up {w}");
            if (decided && interference == InterferenceKind.Helps) Add(PostScene.InterfererCelebrates, $"{i} {V(many, "celebrates", "celebrate")} with {w}");
            Add(PostScene.WinnerTurns, $"{w} {V(ws, "attacks", "attack")} {i}");
            Add(PostScene.LoserTurns, $"{l} {V(ls, "attacks", "attack")} {i}");
        }
        Add(PostScene.CallOut, $"{w} {V(ws, "calls", "call")} someone out");
        Add(PostScene.RunInAttacksWinner, $"Someone new attacks {w}");
        Add(PostScene.RunInAttacksLoser, $"Someone new attacks {l}");
        Add(PostScene.RunInAttacksEveryone, "Someone new attacks everyone");
        Add(PostScene.RunInChallenges, $"Someone new challenges {w}");
        Add(PostScene.RunInJoins, $"Someone new joins forces with {w}");
        return all;
    }

    public static string RiskText(JobRisk r) => $"{r.Worker.Name} {(r.Chance >= 0.5 ? "will probably refuse" : r.Chance >= 0.2 ? "might refuse" : "may not like it, and could refuse")} to lose: {r.Why}.";

    public static string EffortName(EffortLevel effort, LightKind light) => effort switch
    {
        EffortLevel.Light => light switch { LightKind.Comedy => "light effort (comedy)", LightKind.Squash => "light effort (squash)", _ => "light effort" }, EffortLevel.Maximum => "maximum effort", _ => "normal effort"
    };

    /// <summary>What was booked, for the line under the match on the card.</summary>
    public string PlanText(MatchPlan p)
    {
        List<Worker> Get(List<int> ids) => ids.Where(id => id != 0).Select(id => world.Person(id)).ToList();
        var win = Get(p.Sides[p.Winner]);
        string w = win.Count == 0 ? "The winner" : SideName(win), v = p.Sides[p.Winner].Count > 1 ? "win" : "wins", who = Join(Get(p.Interferers).Select(x => x.Name).ToList()) is { Length: > 0 } n ? n : "someone";
        string end = p.Finish switch
        {
            Finish.Clean => $"{w} {v}", Finish.Cheating => $"{w} {v} by cheating", Finish.Disqualification => $"{w} {v} by disqualification", Finish.Draw => "time-limit draw", Finish.NoContest => "no contest",
            _ => p.Interference switch { InterferenceKind.Backfires => $"{w} {v} after {who} interferes and it backfires", InterferenceKind.CausesDq => $"{w} {v} by disqualification when {who} attacks", InterferenceKind.DoubleOut => $"no contest when {who} attacks everyone", _ => $"{w} {v} with help from {who}" }
        };
        string extra = (p.Opener != PreScene.None, p.Scene != PostScene.None) switch { (true, true) => ", scenes before and after", (true, false) => ", scene before the bell", (false, true) => ", scene after the bell", _ => "" };
        return $"{(p.MatchType == "Standard" ? "" : Kind(p.MatchType) + ", ")}{(p.Effort == EffortLevel.Normal ? "" : EffortName(p.Effort, p.Light) + ", ")}{end}{extra}" is var t ? Capital(t) : "";
    }

    /// <summary>Why a no contest won't go down well, for the road agent.</summary>
    public static string NoContestTrouble(Booking bk, double sense, bool before) => bk.FeudStage == FeudStage.Blowoff || bk.Purpose == Purpose.EndFeud ? before ? "a no contest would leave this feud without its ending" : "The no contest left the feud without its ending"
        : bk.RecentNoWinner >= 2 ? before ? "one more match between them without a winner will frustrate the crowd" : "The crowd is tired of seeing them fight without a winner"
        : bk.ShowImportance >= 0.4 ? before ? "fans at a show this big will want a winner" : "Fans at a show this big wanted a winner"
        : sense < 0.4 ? before ? "a no contest needs a reason. Building a feud would give it one" : "The no contest didn't lead anywhere" : before ? "the crowd may not like the no contest" : "The no contest fell flat with the crowd";

    // ----- Interviews and angles -----
    /// <summary>End a sentence, even after a name like Pierroth Jr.</summary>
    public static string Stop(string text) => text.EndsWith('.') ? text : text + ".";
    /// <summary>Two names joined by "and" on each side would run together, so those are told apart.</summary>
    public static string Feud(string a, string b) => a.Contains(" and ") ? $"The feud between {b} and the team of {a}" : b.Contains(" and ") ? $"The feud between {a} and the team of {b}" : $"The feud between {a} and {b}";
    /// <summary>What the people doing it do, after "Nobody picked to".</summary>
    public static string Role(SegmentType t) => t switch
    {
        SegmentType.Interview => "be interviewed", SegmentType.Promo => "talk", SegmentType.Confrontation => "start the argument", SegmentType.Challenge => "make the challenge", SegmentType.ContractSigning => "sign the contract", SegmentType.StareDown => "stare them down",
        SegmentType.Handshake => "offer a hand", SegmentType.Entrance => "make the entrance", SegmentType.Attack => "attack", SegmentType.Brawl => "start the brawl", SegmentType.Interruption => "interrupt", SegmentType.Betrayal => "turn on them",
        SegmentType.Alliance => "join forces", SegmentType.Celebration => "celebrate", _ => "throw the tantrum"
    };
    public static string OtherRole(SegmentType t) => t switch
    {
        SegmentType.Confrontation => "to argue with", SegmentType.Challenge => "to be challenged", SegmentType.ContractSigning => "to sign with them", SegmentType.StareDown => "to stare back", SegmentType.Handshake => "to shake hands with", SegmentType.Attack => "to be attacked",
        SegmentType.Brawl => "to brawl with", SegmentType.Interruption => "to be interrupted", SegmentType.Betrayal => "to be betrayed", _ => "to join forces with"
    };

    /// <summary>Headings over the people in the segment editor.</summary>
    public static string LeadTitle(SegmentType t) => t switch
    {
        SegmentType.Interview => "Who is interviewed", SegmentType.Promo => "Who talks", SegmentType.Confrontation => "One side", SegmentType.Challenge => "Who makes the challenge", SegmentType.ContractSigning or SegmentType.StareDown or SegmentType.Handshake or SegmentType.Brawl => "One side",
        SegmentType.Entrance => "Who gets the entrance", SegmentType.Attack => "Who attacks", SegmentType.Interruption => "Who interrupts", SegmentType.Betrayal => "Who turns", SegmentType.Alliance => "Who joins", SegmentType.Celebration => "Who celebrates", _ => "Who throws the tantrum"
    };
    public static string OtherTitle(SegmentType t) => t switch
    {
        SegmentType.Interview or SegmentType.Promo or SegmentType.Tantrum => "Who it is about (optional)", SegmentType.Challenge => "Who they want", SegmentType.Attack => "Who gets attacked", SegmentType.Interruption => "Who is talking", SegmentType.Betrayal => "Who gets betrayed",
        SegmentType.Alliance => "Who they join", _ => "The other side"
    };

    /// <summary>The segment in a few words, for the card and the results.</summary>
    public static string AngleTitle(SegmentType t, string a, bool many, string b) => t switch
    {
        SegmentType.Interview => $"Interview with {a}", SegmentType.Promo => $"{a} promo", SegmentType.Confrontation => $"{a} and {b} argue", SegmentType.Challenge => $"{a} {(many ? "challenge" : "challenges")} {b}",
        SegmentType.ContractSigning => $"{a} and {b} sign a contract", SegmentType.StareDown => $"{a} and {b} stare each other down", SegmentType.Handshake => $"{a} and {b} shake hands", SegmentType.Entrance => $"Special entrance for {a}",
        SegmentType.Attack => $"{a} {(many ? "attack" : "attacks")} {b}", SegmentType.Brawl => $"{a} and {b} brawl", SegmentType.Interruption => $"{a} {(many ? "interrupt" : "interrupts")} {b}", SegmentType.Betrayal => $"{a} {(many ? "turn" : "turns")} on {b}",
        SegmentType.Alliance => $"{a} {(many ? "join" : "joins")} forces with {b}", SegmentType.Celebration => $"{a} {(many ? "celebrate" : "celebrates")}", _ => $"{a} {(many ? "throw" : "throws")} a tantrum"
    };

    List<Worker> There(List<int> ids) => ids.Where(id => id != 0).Distinct().Select(world.Person).ToList();

    /// <summary>What was booked, for the line under the segment on the card.</summary>
    public string PlanText(AnglePlan p)
    {
        var (others, savers) = (There(p.Others), There(p.Savers));
        string about = MatchEngine.MayHaveOther(p.Type) && others.Count > 0 ? $", about {SideName(others)}" : p.Type == SegmentType.Challenge ? p.ForLater ? ", for a later show" : ", for tonight" : "";
        string save = savers.Count == 0 ? "someone" : SideName(savers);
        string end = !MatchEngine.HasResponse(p.Type) ? "" : p.Response switch
        {
            PostResponse.Officials => ", officials break it up", PostResponse.FightsBack => ", the victim fights back", PostResponse.Save => $", {save} {(savers.Count > 1 ? "make" : "makes")} the save", PostResponse.FakeSave => $", {save} {(savers.Count > 1 ? "fake" : "fakes")} a save", _ => ", nobody stops it"
        };
        return $"{(p.Kind == SegmentKind.Interview ? "Interview" : "Angle")}, {(p.Backstage ? "backstage" : "in the ring")}{about}{end}";
    }

    /// <summary>What happened, in a sentence or two.</summary>
    public string AngleStory(AnglePlan p, Segment s)
    {
        string a = SideName(s.Lead), b = s.Other.Count == 0 ? "" : SideName(s.Other), place = s.Backstage ? "backstage" : "in the ring", save = Join(s.Savers.Select(w => w.Name).ToList());
        bool many = s.Lead.Count > 1, them = s.Other.Count > 1;
        string about = b == "" ? "" : $" about {b}";
        string text = s.Type switch
        {
            SegmentType.Interview => $"{a} {(many ? "are" : "is")} interviewed {place}{about}", SegmentType.Promo => $"{a} {(many ? "take" : "takes")} the microphone {place} and {(many ? "talk" : "talks")}{(b == "" ? " to the crowd" : about)}",
            SegmentType.Confrontation => $"{a} and {b} argue {place}", SegmentType.Challenge => $"{a} {(many ? "stand" : "stands")} {place} and {(many ? "challenge" : "challenges")} {b} to a match {(p.ForLater ? "at a later show" : "tonight")}",
            SegmentType.ContractSigning => $"{a} and {b} sign the contract {place}", SegmentType.StareDown => $"{a} and {b} stare each other down {place}", SegmentType.Handshake => $"{a} and {b} shake hands {place}",
            SegmentType.Entrance => $"{a} {(many ? "get" : "gets")} a special entrance", SegmentType.Attack => $"{a} {(many ? "attack" : "attacks")} {b} {place}", SegmentType.Brawl => $"{a} and {b} brawl {place} until they are pulled apart",
            SegmentType.Interruption => $"{b} {(them ? "are" : "is")} talking {place} when {a} {(many ? "interrupt" : "interrupts")}", SegmentType.Betrayal => $"{a} {(many ? "turn" : "turns")} on {b} {place}",
            SegmentType.Alliance => $"{a} {(many ? "join" : "joins")} forces with {b} {place}", SegmentType.Celebration => $"{a} {(many ? "celebrate" : "celebrates")} {place}", _ => $"{a} {(many ? "throw" : "throws")} a tantrum {place}{about}"
        };
        if (!MatchEngine.HasResponse(s.Type)) return Stop(text);
        return text + s.Response switch
        {
            PostResponse.Officials => ", until officials break it up.", PostResponse.FightsBack => $", but {b} {(them ? "fight" : "fights")} back.", PostResponse.Save => $", until {save} {(s.Savers.Count > 1 ? "make" : "makes")} the save.",
            PostResponse.FakeSave => $". {save} {(s.Savers.Count > 1 ? "run" : "runs")} out to help, then {(s.Savers.Count > 1 ? "join" : "joins")} in on the attack.", _ => ", and nobody stops it."
        };
    }

    /// <summary>One line for the card, such as "Bret Hart vs Steve Austin".</summary>
    public string Versus(IReadOnlyList<IReadOnlyList<Worker>> sides) => string.Join(" vs ", sides.Select(s => s.Count == 0 ? "?" : SideName(s)));
}
