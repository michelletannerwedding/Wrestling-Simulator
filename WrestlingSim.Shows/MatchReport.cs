using WrestlingSim.Data;
using WrestlingSim.Engine;

namespace WrestlingSim.Shows;

/// <summary>Everything that is known about one finished match, for the people who write about it.</summary>
public sealed record MatchFacts
{
    public required Booking Booking { get; init; }
    public required MatchResult Result { get; init; }
    /// <summary>The crowd just before the bell, after any opening scene.</summary>
    public required Crowd Crowd { get; init; }
    public required IReadOnlyDictionary<int, AfterMatch> After { get; init; }
    public (PreMatch Plan, PreResult Result)? Opener { get; init; }
    public (PostMatch Plan, PostResult Result)? Scene { get; init; }
    /// <summary>Rows, late arrivals and unhappy losers.</summary>
    public IReadOnlyList<string> Backstage { get; init; } = [];
    public TitleOutcome? Title { get; init; }
    /// <summary>Decides the hidden chemistry, so the agent can tell what he saw between partners.</summary>
    public string Seed { get; init; } = "";
}

/// <summary>
/// Writes about a finished match in plain words: how it ended, what the crowd was like, what it did to the wrestlers and what the road agent noticed. Every sentence comes from the booking or the result. Nothing is made up for colour.
/// </summary>
public sealed class MatchReport(World world, MatchEngine engine, MatchWords words)
{
    EngineConfig Cfg => engine.Config;
    static string Weeks(int n) => $"{n} {(n == 1 ? "week" : "weeks")}";
    static string Names(IEnumerable<Worker> w) => MatchWords.Join(w.Select(x => x.Name).ToList());

    // ----- How it ended -----
    /// <summary>The move that finished it: a team's finisher, or the signature move of one winner.</summary>
    (string Name, string Type)? Finisher(Booking bk)
    {
        // A team's own finisher comes before anything one of them does alone.
        if (Cfg.Partners != null && world.TeamOf(bk.Winners) is { Finisher: { } own } team) return (own, team.Style ?? "");
        if (!bk.UsesSignatureFinisher || bk.Winners.Count != 1 || !world.Finishers.TryGetValue(bk.Winners[0].Id, out var moves)) return null;
        return moves[Math.Min(bk.FinisherSlot, moves.Count - 1)];
    }

    /// <summary>Moves that only win by holding someone's shoulders down. They can't put anyone through a table or keep them down for a ten count.</summary>
    static readonly string[] PinOnly = ["Roll Up", "Roll-Up", "Rollup", "Cradle", "Casita", "Magistral", "Small Package", "Crucifi", "Schoolboy", "Victory Roll", "Backslide", "Sunset Flip"];
    static bool OnlyPins(string move) => PinOnly.Any(x => move.Contains(x, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The deciding moment, told only in ways this kind of match can be won. A signature move is named only when it can really cause that: a hold makes people quit, a slam puts them through a table.
    /// </summary>
    string Decider(Booking bk)
    {
        string w = words.SideName(bk.Winners), l = bk.Sides.Count == 2 ? words.SideName(bk.Sides[1]) : "";
        bool many = bk.Winners.Count > 1, team = bk.Sides.Count == 2 && bk.Sides[1].Count > 1, open = bk.Sides.Count > 2;
        string foe = open ? "one of the others" : team ? $"one of {(bk.Sides[1].Count > 2 ? $"{l}'s side" : l)}" : l;
        var move = Finisher(bk);
        static string The(string name) => name.StartsWith("The ") ? name : $"the {name}";
        string with = move is { } m ? $" with {The(m.Name)}" : many && bk.Winners.Any(x => x.FinisherTypes.Count > 0) ? " with one of their signature moves" : "";
        bool tap = move?.Type == "Submission";
        string knocked = tap || move is { } k && OnlyPins(k.Name) ? "" : move is { } big ? $" after {The(big.Name)}" : with == "" ? "" : " after one of their signature moves";
        string pin = tap && bk.MatchType != "Falls Count Anywhere" ? $"{w} made {foe} submit to {The(move!.Value.Name)}" : $"{w} pinned {foe}{(tap ? "" : with)}";
        return bk.MatchType switch
        {
            "Submission" => tap ? pin : $"{w} made {foe} submit",
            "I Quit" => $"{w} made {foe} say \"I quit\"" + (tap ? $" in {The(move!.Value.Name)}" : ""),
            "Two Out of Three Falls" => $"{w} won two falls" + (tap ? $", with {foe} submitting to {The(move!.Value.Name)} in the last one" : move is { } two ? $", the last one with {The(two.Name)}" : ""),
            "Iron Man" => $"{w} won more falls than {(open ? "anyone else" : l)}",
            "Ladder" or "Tables, Ladders and Chairs" => $"{w} climbed the ladder and grabbed the prize",
            "Tables" => $"{w} put {foe} through a table" + (knocked == "" ? "" : knocked.Replace(" after ", " with ")),
            "Last Man Standing" => $"{w} kept {foe} down for the count of ten" + knocked,
            "First Blood" => $"{w} made {foe} bleed first",
            "Casket" => $"{w} shut {foe} in the casket",
            _ => pin
        };
    }

    /// <summary>How the match was decided, as one word for the records.</summary>
    public string Method(Booking bk) => bk.Finish switch
    {
        Finish.Draw => "Time limit", Finish.NoContest => "No contest", Finish.Disqualification => "Disqualification",
        _ => bk.MatchType switch
        {
            "Submission" => "Submission", "I Quit" => "Opponent quit", "Two Out of Three Falls" or "Iron Man" => "Falls", "Ladder" or "Tables, Ladders and Chairs" => "Climbed the ladder", "Tables" => "Through a table",
            "Last Man Standing" => "Ten count", "First Blood" => "First blood", "Casket" => "Shut in the casket", "Falls Count Anywhere" => "Pinfall", _ => Finisher(bk)?.Type == "Submission" ? "Submission" : "Pinfall"
        }
    };

    public string Recap(MatchFacts f)
    {
        var bk = f.Booking;
        string w = words.SideName(bk.Winners), l = bk.Sides.Count == 2 ? words.SideName(bk.Sides[1]) : "the others", who = Names(bk.Interferers), time = $" after {MatchWords.Mins(Math.Round(bk.Minutes))}";
        bool help = bk.Interferers.Count > 0, two = bk.Interferers.Count > 1, wm = bk.Winners.Count > 1, lm = bk.Sides.Count > 2 || bk.Sides[1].Count > 1;
        var text = new List<string>();
        var before = bk.BeatenDown.Where(x => bk.HurtEarlier.All(y => y.Id != x.Id)).ToList();
        if (bk.HurtEarlier.Count > 0) text.Add($"{Names(bk.HurtEarlier)} came in hurt after being attacked earlier in the show.");
        if (before.Count > 0) text.Add($"{Names(before)} {(before.Count > 1 ? "were" : "was")} attacked before the bell and started hurt.");
        if (bk.Requested == EffortLevel.Light && bk.Light == LightKind.Comedy) text.Add("The match was played for laughs.");
        if (bk.Requested == EffortLevel.Light && bk.Light == LightKind.Squash && bk.HasWinner) text.Add($"{w} dominated from the start.");
        string end = Decider(bk);
        // "Down for the count of ten after the Chokeslam after 12 minutes" says "after" twice.
        string at = end.Contains(" after ") ? $", {MatchWords.Mins(Math.Round(bk.Minutes))} in" : time;
        switch (bk.Finish)
        {
            case Finish.Clean: text.Add($"{end}{at}. It was a clean finish{(bk.OffScript ? "" : ", with no cheating or outside help")}."); break;
            case Finish.Cheating: text.Add($"{end}{at}, but cheated to do it."); break;
            case Finish.Interference: text.Add($"With help from {who}, who interfered, {end}{at}."); break;
            case Finish.Backfire: text.Add($"{who} interfered to help {l}, but it backfired. {w} took advantage and {end[(w.Length + 1)..]}{at}."); break;
            case Finish.Disqualification:
                text.Add(help ? $"{who} attacked {w}{time}, so {l} {(lm ? "were" : "was")} disqualified and {w} won." : $"{l} {(lm ? "were" : "was")} disqualified{time}, so {w} won."); break;
            case Finish.Draw: text.Add($"The time limit ran out{time}, with nobody able to win. It was a draw."); break;
            default: text.Add(help ? $"{who} attacked everyone{time}, and the referee threw the match out. Nobody won." : $"The match ended{time} without a winner. It was a no contest."); break;
        }
        if (f.Title is { } t) text.Add(TitleStory(t, bk));
        else if (bk.TitleMatch) text.Add("This was a test of a title match, so no belt changed hands.");
        if (f.Result.Events.Contains("botch")) text.Add("One move went visibly wrong along the way.");
        foreach (var x in bk.Everyone) if (f.Result.InjuryWeeks.TryGetValue(x.Id, out int weeks)) text.Add($"{x.Name} was hurt during the match and will miss {Weeks(weeks)}.");
        return string.Join(" ", text);
    }

    // ----- The belt -----
    /// <summary>What became of the belt, in one sentence.</summary>
    public string TitleStory(TitleOutcome t, Booking bk)
    {
        string Side(IReadOnlyList<int> ids) => words.SideName(ids.Select(world.Person).ToList());
        bool many = t.After.IsTag;
        return t.Result switch
        {
            TitleResult.Defense => $"{Side(t.After.Holders)} kept the {t.Before.Title}.",
            TitleResult.Change => $"{Side(t.After.Holders)} {(many ? "are" : "is")} the new {t.Before.Champion}.",
            TitleResult.Vacant => $"The {t.Before.Title} is still vacant, because the match had no clear winner.",
            _ => $"{Side(t.After.Holders)} {(many ? "keep" : "keeps")} the {t.Before.Title}, {(!bk.HasWinner ? "because nobody won" : bk.Winners.Any(w => t.After.Holders.Contains(w.Id)) ? "but winning by disqualification doesn't count as a defense" : "because it can't change hands on a disqualification")}."
        };
    }

    public BeltCard Belt(TitleOutcome t, Booking bk) => new($"{MatchWords.Capital(t.Before.Title)}", TitleStory(t, bk), $"Image {t.Before.Image:F1} to {t.After.Image:F1}",
        [.. t.Why, .. t.Lift.Select(x => new ReasonLine($"Popularity the belt gave {world.Person(x.Key).Name}", Titles.Signed(x.Value))).Where(x => x.Points != "0")]);

    // ----- The crowd -----
    public static string EnergyWord(double tired) => tired >= 50 ? "Worn out" : tired >= 30 ? "Tired" : tired >= 15 ? "Slightly tired" : "Fresh";
    public static string HeatWord(double x) => x >= 85 ? "Electric" : x >= 70 ? "Hot" : x >= 55 ? "Warm" : x >= 40 ? "Quiet" : "Dead";
    static string ReactionWord(double x) => x >= 85 ? "Huge" : x >= 70 ? "Loud" : x >= 55 ? "Good" : x >= 40 ? "Mild" : "Silence";
    static string HeatPhrase(double x) => x >= 85 ? "electric" : x >= 70 ? "hot" : x >= 55 ? "warm" : x >= 40 ? "quiet" : "dead";

    /// <summary>How the crowd arrives, in words.</summary>
    public static string Arrival(double heat) => HeatPhrase(heat);

    public (IReadOnlyList<CrowdLine> Lines, string Story) CrowdReport(MatchFacts f)
    {
        double heat = f.Crowd.Heat, tired = f.Crowd.Fatigue, mood = f.Result.MoodLuck, cr = f.Result.Actual.Cr;
        string rest = EnergyWord(tired), temper = mood >= 1 ? "Easy to please" : mood <= -1 ? "Hard to please" : "Normal";
        List<CrowdLine> lines =
        [
            new("Heat before the bell", $"{HeatWord(heat)} ({heat:F0})", "How excited they were going in"),
            new("Energy left", rest, "Long shows wear a crowd out"),
            new("Mood", temper + (Math.Abs(mood) >= 1 ? $" ({MatchWords.Signed(mood)})" : ""), "A little luck. It changes from match to match"),
            new("Reaction to the match", $"{ReactionWord(cr)} ({cr:F0})", "What the wrestlers got out of them")
        ];
        string before = heat >= 70 ? $"The crowd was already {HeatPhrase(heat)} when the match began" : heat < 55 ? "The crowd was quiet when the match began" : "The crowd was in reasonable voice when the match began";
        bool loud = cr >= 70, flat = cr < 55;
        string story = heat < 55 ? loud ? $"{before}, and the match won them over." : flat ? $"{before} and never really woke up." : $"{before} and warmed to it."
            : heat >= 70 ? loud ? $"{before} and stayed loud." : flat ? $"{before}, but the match lost them." : $"{before}, then cooled off a little."
            : loud ? $"{before} and got louder as it went on." : flat ? $"{before}, but the match didn't hold them." : $"{before} and stayed that way.";
        if (mood <= -1 && loud) story += " They were hard to please, so that reaction was earned.";
        else if (mood <= -1) story += " They were hard to please, which didn't help.";
        else if (mood >= 1 && loud) story += " They were easy to please, which helped.";
        bool woke = tired >= 30 && f.Result.Factors.Any(x => x.Key == "tired" && x.Tag.Contains("eased"));
        if (tired >= 30) story += woke ? " The show had tired them, but this was a match they had been waiting for." : loud ? " They managed it even though the show had tired them." : " The show had tired them.";
        return (lines, story);
    }

    // ----- What it changed -----
    internal static ImpactLine MomentumLine(double x) => new("Momentum", x >= .15 ? "Rising fast" : x >= .04 ? "Rising" : x <= -.15 ? "Falling fast" : x <= -.04 ? "Slipping" : "Steady", x >= .04, x <= -.04);
    internal static string FatigueWord(int level) => level switch { 0 => "Low", 1 => "Medium", 2 => "High", _ => "Exhausted" };

    public IReadOnlyList<ImpactCard> Impact(MatchFacts f, IEnumerable<int> order)
    {
        var bk = f.Booking;
        var moves = (f.Opener?.Result.Momentum ?? []).Concat(f.Scene?.Result.Momentum ?? []).GroupBy(m => m.Worker.Id).ToDictionary(g => g.Key, g => (g.First().Worker, Change: g.Sum(m => m.Change)));
        int Out(int id) => Math.Max(f.Result.InjuryWeeks.GetValueOrDefault(id), f.Scene?.Result.InjuryWeeks.GetValueOrDefault(id) ?? 0);
        ImpactLine Injury(int id) => Out(id) is > 0 and var n ? new("Injury", $"Out {Weeks(n)}", IsBad: true) : new("Injury", "None");
        static ImpactLine Momentum(double x) => MomentumLine(x);
        var cards = new List<ImpactCard>();
        foreach (var w in order.Select(id => bk.Everyone.First(x => x.Id == id)))
        {
            var a = f.After[w.Id];
            double momentum = Math.Clamp(a.Momentum + moves.GetValueOrDefault(w.Id).Change, -1, 1) - w.Momentum, fatigue = Math.Min(100, w.Fatigue + a.FatigueGained), popularity = Math.Clamp(w.Over + a.OverChange, 0, 100) - w.Over, morale = Math.Clamp(w.Morale + a.MoraleChange, 0, 100) - w.Morale;
            int level = Cfg.Fitness.Level(fatigue);
            cards.Add(new(w.Name,
            [
                new("Popularity", Math.Abs(popularity) < .05 ? "No change" : $"{(popularity > 0 ? "+" : "−")}{Math.Abs(popularity):F1}", popularity >= .05, popularity <= -.05),
                Momentum(momentum),
                new("Morale", Math.Abs(morale) < .5 ? "No change" : MatchWords.Signed(morale), morale >= .5, morale <= -.5),
                new("Fatigue", FatigueWord(level), IsBad: level >= 2),
                new("Condition", a.ConditionLost < .5 ? "No change" : MatchWords.Signed(-a.ConditionLost), IsBad: a.ConditionLost >= .5),
                Injury(w.Id)
            ], Why(f, w, popularity, morale),
            $"Popularity {w.Over:F1} to {w.Over + popularity:F1}. Momentum {w.Momentum:F2} to {w.Momentum + momentum:F2}. Morale {w.Morale:F1} to {w.Morale + morale:F1}. Fatigue {w.Fatigue:F1} to {fatigue:F1}. Condition {w.Condition:F1} to {Math.Max(0, w.Condition - a.ConditionLost):F1}."));
        }
        // Anyone who only ran in or interfered. The game works out momentum and injuries for them, and nothing else yet.
        foreach (var (id, (w, change)) in moves.Where(m => bk.Everyone.All(x => x.Id != m.Key)))
            cards.Add(new(w.Name, [Momentum(change), Injury(id)], "Not in the match, so only momentum and injuries are worked out.", $"Momentum {w.Momentum:F2} to {Math.Clamp(w.Momentum + change, -1, 1):F2}."));
        return cards;
    }

    /// <summary>The real reason behind the bigger changes.</summary>
    string Why(MatchFacts f, Worker w, double popularity, double morale)
    {
        var (bk, res) = (f.Booking, f.Result);
        bool won = bk.HasWinner && bk.Winners.Any(x => x.Id == w.Id), lost = bk.HasWinner && !won;
        double top = f.Crowd.TopOver, mine = MatchEngine.Popularity(w, top), theirs = (won ? bk.Sides.Skip(1).SelectMany(s => s) : lost ? bk.Winners : bk.Everyone.Where(x => x.Id != w.Id)).Max(x => MatchEngine.Popularity(x, top));
        var why = new List<string>();
        if (popularity >= .2) why.Add(won && theirs > mine + 5 ? "Beat a bigger star" : lost ? "Gained fans in defeat" : won ? "Won, and the crowd responded" : "The crowd responded");
        else if (popularity <= -.2) why.Add(lost && theirs < mine - 5 ? "Lost to a smaller name" : won ? "Won, but the crowd expected more" : lost ? "Lost, and the crowd expected more" : "The crowd expected more");
        var job = bk.Effort.Where(e => e.Key == "job" && e.Worker.Id == w.Id).ToList();
        double asked = bk.Work.FirstOrDefault(r => r.Worker.Id == w.Id)?.MoraleChange ?? 0;
        if (morale <= -.5) why.Add(job.Count > 0 ? "Unhappy about being told to lose" : res.InjuryWeeks.ContainsKey(w.Id) ? "Down about the injury" : asked <= -1 ? "Didn't like the effort you asked for" : lost && bk.Finish == Finish.Clean && theirs < mine - 10 ? "Hated losing cleanly to a smaller name" : "Disappointed with the match");
        else if (morale >= .5) why.Add(res.Actual.Final >= 70 ? "Proud of the match" : won ? "Pleased to win" : "In better spirits");
        return why.Count == 0 ? "" : string.Join(". ", why) + ".";
    }

    // ----- The road agent -----
    /// <summary>Match ratings the road agent goes by: a decent match, one that clearly went well, and a really good one.</summary>
    const double Decent = 50, WentWell = 60, GoodMatch = 70;

    /// <summary>The most telling things from this match, most important first. Nothing is said about ordinary things.</summary>
    public IReadOnlyList<AgentNote> Notes(MatchFacts f, int most = 4)
    {
        var (bk, res) = (f.Booking, f.Result);
        var notes = new List<AgentNote>();
        var all = bk.Everyone.ToList();
        // A remark has to agree with how the match turned out. After a good one the agent says what would have made it better, and leaves out what never showed.
        double final = Math.Round(res.Actual.Final);   // the number on screen
        bool good = final >= GoodMatch;
        void Say(NoteKind kind, string text, params IEnumerable<string> names) => notes.Add(new(kind, names.ToList(), text));
        void Each(NoteKind kind, IEnumerable<Worker> who, string one, string many)
        {
            var list = who.ToList();
            if (list.Count > 0) Say(kind, list.Count > 3 ? $"Several of them {many}." : $"{Names(list)} {(list.Count == 1 ? one : many)}.", list.Select(x => x.Name));
        }
        IEnumerable<Worker> By(Func<WorkRate, bool> test) => bk.Work.Where(test).Select(r => r.Worker);

        if (bk.OffScript) Say(NoteKind.OffScript, $"{Names(bk.Winners)} {(bk.Winners.Count > 1 ? "were" : "was")} booked to lose, but ignored the plan and won.", bk.Winners.Select(x => x.Name));
        foreach (var w in all.Concat(f.Scene?.Plan is { } p ? p.RunIns.Concat(p.Savers) : []).DistinctBy(x => x.Id))
        {
            if (res.InjuryWeeks.TryGetValue(w.Id, out int weeks)) Say(NoteKind.Injury, $"{w.Name} was hurt in the match and will miss {Weeks(weeks)}.", w.Name);
            if (f.Scene?.Result.InjuryWeeks.TryGetValue(w.Id, out int later) == true) Say(NoteKind.Injury, $"{w.Name} was hurt in the scene afterwards and will miss {Weeks(later)}.", w.Name);
        }
        foreach (string n in f.Backstage.Where(n => !n.Contains("ignored the plan"))) Say(n.Contains("to lose") || n.Contains("as ordered") ? NoteKind.Refusal : NoteKind.Trouble, n, all.Where(w => n.StartsWith(w.Name)).Select(w => w.Name));
        Each(NoteKind.Conflict, By(r => r.Conflict), "had angry words with management afterwards", "had angry words with management afterwards");

        // Effort: only what was out of the ordinary.
        Each(NoteKind.AboveAndBeyond, By(r => r.Outcome == WorkOutcome.AboveAndBeyond), "gave more than you asked for", "gave more than you asked for");
        Each(NoteKind.Unwilling, By(r => r.Outcome == WorkOutcome.Frustrated), "was annoyed at being asked for maximum effort, and it showed", "were annoyed at being asked for maximum effort, and it showed");
        Each(NoteKind.Unwilling, By(r => r.Outcome == WorkOutcome.HoldsBack), "held back instead of giving maximum effort", "held back instead of giving maximum effort");
        Each(NoteKind.Unwilling, By(r => r.Outcome == WorkOutcome.Reluctant), "gave some of the extra effort you asked for, but not all of it", "gave some of the extra effort you asked for, but not all of it");
        Each(NoteKind.Coasted, By(r => r.Outcome is WorkOutcome.Coasts or WorkOutcome.CoastsBadly), "coasted through the match", "coasted through the match");
        Each(NoteKind.PushedTooHard, By(r => r.Actual > 2 && r.Points <= -1 && r.Outcome is (WorkOutcome.Agrees or WorkOutcome.Eager)), "tried to push harder, but couldn't get more out of the match", "tried to push harder, but couldn't get more out of the match");
        if (!good && bk.Effort.Any(e => e.Tag.Contains("same page"))) Say(NoteKind.Mismatch, "They were working at different speeds.");

        // Bodies.
        Each(NoteKind.CameInTired, all.Where(w => Cfg.Fitness.Level(w.Fatigue) >= 2), "was tired before the match even started", "were tired before the match even started");
        Each(NoteKind.Exhausted, all.Where(w => Cfg.Fitness.Level(w.Fatigue) < 3 && Cfg.Fitness.Level(w.Fatigue + f.After[w.Id].FatigueGained) >= 3), "had very little left by the end", "had very little left by the end");
        double limit = res.Detail.SustainableMinutes;
        if (bk.Minutes > limit * 1.1) Say(NoteKind.TooLong, $"{(good ? "It would have been even better a little shorter." : "It went too long.")} About {Math.Max(1, Math.Floor(limit)):F0} minutes is as much as they can fill.");
        else if (bk.Minutes < res.Detail.MinimumMinutes * .85) Say(NoteKind.TooShort, $"{(good ? "It would have been even better with more time." : "It was too short to tell a story.")} They needed about {Math.Ceiling(res.Detail.MinimumMinutes):F0} minutes.");

        // How they worked together, and whether the match type was right. Chemistry is a hint, never a number.
        string pair = all.Count == 2 ? Names(all) : "This group";
        if (bk.Chemistry >= .45 && final >= Decent) Say(NoteKind.Chemistry, $"{pair} {(all.Count == 2 ? "work" : "works")} very well together. It is worth booking again.", all.Count == 2 ? all.Select(x => x.Name) : []);
        else if (bk.Chemistry <= -.45 && final < WentWell) Say(NoteKind.NoChemistry, $"{pair} never found a rhythm together. I'd keep them apart.", all.Count == 2 ? all.Select(x => x.Name) : []);
        // Partners who really clicked, or really didn't. The staff only says so when the match showed it and it fits what they have seen so far.
        if (Cfg.Partners is { } partners && f.Seed != "") foreach (var side in bk.Sides.Where(s => s.Count == 2))
        {
            double click = world.Partnership(side, Cfg, f.Seed), known = world.Experience(side[0].Id, side[1].Id), think = world.Impression(side[0].Id, side[1].Id, Cfg, f.Seed, 1)?.Mean ?? 0;
            string team = words.SideName(side);
            if (click >= partners.Shows && think > .08 && final >= Decent) Say(NoteKind.Partners, known < 20 ? $"For partners with so little experience, {team} worked surprisingly well together." : $"{team} showed excellent chemistry as a team.", side.Select(w => w.Name));
            else if (click <= -partners.Shows && think < -.08 && final < WentWell) Say(NoteKind.NotPartners, known >= 50 ? $"Even after all their matches together, {team} still don't click as a team." : $"{team} struggled to work together as a team.", side.Select(w => w.Name));
        }
        if (!Cfg.MatchTypes[bk.MatchType].Core)
        {
            string a = "AEIOU".Contains(bk.MatchType[0]) ? "an" : "a", kind = $"{a} {MatchWords.Kind(bk.MatchType)}";
            Each(NoteKind.Suited, all.Where(w => engine.Suits(w, bk.MatchType) == Suitability.Great), $"was made for {kind}", $"were made for {kind}");
            if (!good) Each(NoteKind.Unsuited, all.Where(w => engine.Suits(w, bk.MatchType) == Suitability.Bad), $"was completely out of place in {kind}", $"were completely out of place in {kind}");
            if (!good) Each(NoteKind.Unsuited, all.Where(w => engine.Suits(w, bk.MatchType) == Suitability.Poor), $"struggled with {kind}", $"struggled with {kind}");
        }

        // Better or worse than it should have been.
        double surprise = res.Actual.Final - res.Expected.Final;
        if (res.Events.Contains("botch")) Say(NoteKind.Botch, "A visible botch hurt the match.");
        if (res.Events.Contains("magic")) Say(NoteKind.Better, final >= Decent ? "It was one of those nights when everything works." : "It turned out better than I expected from them.");
        else if (surprise >= 3.5) Say(NoteKind.Better, "It turned out better than I expected from them.");
        else if (surprise <= -3.5 && !res.Events.Contains("botch") && res.InjuryWeeks.Count == 0) Say(NoteKind.Worse, good ? "It was a good match, but they can do even better." : "It was an off night. They are better than this.");

        double finish = res.Factors.First(x => x.Key == "finish").Value;
        bool judged = bk.Finish == Finish.NoContest && engine.Config.NoContest != null;
        if (judged && finish < 50) Say(NoteKind.Finish, MatchWords.NoContestTrouble(bk, engine.StorySense(bk), false) + ".");
        else if (judged && engine.StorySense(bk) >= 0.7) Say(NoteKind.Finish, "The no contest kept the feud going.");
        else if (finish < 50) Say(NoteKind.Finish, good ? bk.SameFinishTonight > 0 && bk.Finish != Finish.Clean ? "It was a good match, but the crowd had already seen that ending tonight." : "It was a good match, but the ending could have been better." : bk.SameFinishTonight > 0 && bk.Finish != Finish.Clean ? "The finish fell flat. The crowd had already seen that ending tonight." : "The finish fell flat with the crowd.");
        else if (finish >= 92) Say(NoteKind.Finish, "The finish was exactly right.");
        if (res.Factors.Any(x => x.Key == "same_match" && x.Effect <= -8)) Say(NoteKind.SeenBefore, "The crowd had already seen them fight tonight.");
        else if (res.Factors.Any(x => x.Key == "specials" && x.Effect <= -5)) Say(NoteKind.SeenBefore, "Another special match didn't feel special any more.");
        if (bk.Purpose != Purpose.None) { double job = res.Factors.First(x => x.Key == "purpose").Value; if (job < 45) Say(NoteKind.Purpose, good ? "It was a good match, but it didn't do the job you booked it for." : "It didn't do the job you booked it for."); else if (job >= 75) Say(NoteKind.Purpose, final >= Decent ? "It did exactly what you booked it for." : "It wasn't much of a match, but it did what you booked it for."); }

        if (notes.Count == 0 && bk.Requested == EffortLevel.Maximum && bk.Work.All(r => r.Actual >= 2.8)) Say(NoteKind.Effort, "They gave the maximum effort you asked for.");
        if (notes.Count == 0) Say(NoteKind.Nothing, "Nothing unusual to report.");
        return notes.OrderBy(n => n.Kind).Take(most + notes.Count(n => n.Kind <= NoteKind.Conflict)).ToList();
    }

    static readonly Dictionary<NoteKind, string> Together = new()
    {
        [NoteKind.AboveAndBeyond] = "Gave more than you asked for", [NoteKind.Unwilling] = "Didn't give the effort you asked for", [NoteKind.Coasted] = "Coasted tonight", [NoteKind.PushedTooHard] = "Can't get more out of a match by pushing harder",
        [NoteKind.Exhausted] = "Had very little left afterwards", [NoteKind.CameInTired] = "Went into a match already tired", [NoteKind.Suited] = "In the right kind of match", [NoteKind.Unsuited] = "In the wrong kind of match",
        [NoteKind.Microphone] = "Excellent on the microphone", [NoteKind.Struggled] = "Struggled on the microphone", [NoteKind.Overexposed] = "The crowd heard too much from"
    };
    static readonly HashSet<NoteKind> Skip = [NoteKind.Nothing, NoteKind.Effort, NoteKind.Injury];

    /// <summary>The whole night in one list. The same thing from several matches becomes one line, so nothing is said twice.</summary>
    public static List<string> Night(IEnumerable<(string Title, IReadOnlyList<AgentNote> Notes)> matches, int most = 12)
    {
        var all = matches.SelectMany(m => m.Notes.Select(n => (m.Title, Note: n))).Where(x => !Skip.Contains(x.Note.Kind)).ToList();
        var lines = new List<string>();
        foreach (var g in all.GroupBy(x => x.Note.Kind).OrderBy(g => g.Key))
        {
            var titles = g.Select(x => x.Title).Distinct().ToList();
            if (titles.Count > 1 && Together.TryGetValue(g.Key, out var label) && g.All(x => x.Note.Names.Count > 0)) lines.Add(MatchWords.Stop($"{label}: {MatchWords.Few(g.SelectMany(x => x.Note.Names).Distinct().ToList())}"));
            else if (g.Where(x => x.Note.Names.Count == 0).GroupBy(x => x.Note.Text).Where(s => s.Count() > 1).ToList() is { Count: > 0 } same)
            {
                // The same remark about several matches is made once, with the matches named.
                lines.AddRange(same.Select(s => MatchWords.Stop($"{s.Key.TrimEnd('.')}: {MatchWords.Titles(s.Select(x => x.Title).ToList())}")));
                lines.AddRange(g.Where(x => same.All(s => s.Key != x.Note.Text)).Select(Alone));
            }
            else lines.AddRange(g.Select(Alone));
        }
        return lines.Distinct().Take(most).ToList();

        static string Alone((string Title, AgentNote Note) x) => x.Note.Names.Count > 0 && x.Note.Kind is not (NoteKind.Suited or NoteKind.Unsuited) ? x.Note.Text : $"{x.Title}: {x.Note.Text}";
    }
}
