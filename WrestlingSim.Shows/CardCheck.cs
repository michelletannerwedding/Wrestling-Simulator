using WrestlingSim.Engine;

namespace WrestlingSim.Shows;

/// <summary>Something to say about the card. A stop has to be fixed before the show can start, anything else is only advice.</summary>
public sealed record CardNote(bool Stops, string Text, string? Key = null)
{
    /// <summary>Show rating points this will take off, when that is already certain.</summary>
    public double Cost { get; init; }
}

/// <summary>Reads a card the way a road agent would.</summary>
public static class CardCheck
{
    static string Many(double n, string one) => $"{n:F0} {one}{(Math.Round(n) == 1 ? "" : "s")}";

    /// <summary>
    /// What the road agent expects from each segment, in a word or two, by segment key. The guess knows the names, the time, the crowd and how tired everyone will be. It leaves out luck, hidden chemistry and who will really make an effort, so it can be wrong.
    /// </summary>
    public static Dictionary<string, string> Guesses(ShowNight night, ShowCard card)
    {
        var expected = new Dictionary<string, (double Rating, bool Match)>();
        Read(night, card, expected);
        return expected.ToDictionary(x => x.Key, x => Guess(x.Value.Rating, x.Value.Match));
    }

    static string Guess(double rating, bool match)
    {
        string what = match ? "match" : "segment";
        return rating switch { >= 88 => $"Could steal the show", >= 78 => $"Should be a great {what}", >= 68 => $"Should be a very good {what}", >= 57 => $"Should be a good {what}", >= 45 => $"Should be an average {what}", _ => $"Likely to be a weak {what}" };
    }

    public static List<CardNote> Read(ShowNight night, ShowCard card, Dictionary<string, (double Rating, bool Match)>? expected = null)
    {
        var (show, cfg, w, engine, runner) = (night.Show, night.Config, night.Config.Warnings, night.Engine, night.Runner);
        var stops = new List<CardNote>(); var notes = new List<CardNote>();
        int ready = card.Segments.Count(s => s.Match != null && s.Missing == null);
        var log = new NightLog();
        for (int i = 0; i < card.Segments.Count; i++) if (card.Segments[i].Missing is { } m) stops.Add(new(true, $"Segment {i + 1} is unfinished: {char.ToLower(m[0])}{m[1..]}.", card.Segments[i].Key));
        // Hurt on an earlier show. They can still talk, but not wrestle or fight.
        if (night.History is { Out.Count: > 0 } past)
            for (int i = 0; i < card.Segments.Count; i++)
            {
                var s = card.Segments[i];
                if (s.Angle is { } a && !MatchEngine.Fights(a.Type)) continue;
                foreach (int id in s.Everyone.Where(past.Out.ContainsKey)) stops.Add(new(true, $"Segment {i + 1}: {night.World.Person(id).Name} is hurt and can't {(s.Match != null ? "be in a match" : "fight")} before {ShowInfo.ShortDate(past.Out[id])}.", s.Key));
            }
        for (int i = 0; i < card.Segments.Count; i++)
            if (card.Segments[i] is { Match.TitleId: not null, Missing: null } s)
            {
                // A belt from before it was given up, or from a saved card that is older than the belt.
                if (night.BeltAt(card, i) is not { } belt) stops.Add(new(true, $"Segment {i + 1}: the title this match was for is gone. Choose another one, or none.", s.Key));
                else if (Titles.Problem(belt, s.Match!, night.World) is { } wrong) stops.Add(new(true, $"Segment {i + 1}: {(wrong.StartsWith("The ") ? "the " + wrong[4..] : wrong)}", s.Key));
            }
        if (ready < show.FewestMatches) stops.Add(new(true, $"{show.Name} needs at least {Many(show.FewestMatches, "match")[..^1]}es. You have {ready}."));
        double over = card.Minutes - show.Minutes, empty = -over, free = cfg.Rating.EmptyFree * show.Minutes;
        if (over > show.Overrun) stops.Add(new(true, $"The card is {Many(over, "minute")} too long. The most it can run over is {show.Overrun:F0}."));
        else if (over > 0) notes.Add(new(false, $"The show will run {Many(over, "minute")} over. That is allowed, up to {show.Overrun:F0}."));
        double cost = ShowRating.EmptyCost(cfg, show.Minutes, empty);
        if (card.Segments.Count > 0 && empty > free + 0.5)
            notes.Add(new(false, $"{Many(empty, "minute")} {(Math.Round(empty) == 1 ? "is" : "are")} empty. {(cost >= 0.5 ? $"That will take about {Many(cost, "point")} off the show rating" : "That will lower the show rating slightly")}. Up to {Math.Floor(free):F0} empty minutes cost nothing.") { Cost = cost });

        // Walk through the night without luck to see who will be tired by when.
        var fatigue = new Dictionary<int, double>(); var matches = new Dictionary<int, int>(); var seen = new Dictionary<int, int>();
        Worker Tired(Worker x) => fatigue.TryGetValue(x.Id, out double f) ? x with { Fatigue = Math.Min(100, x.Fatigue + f) } : x;
        var crowd = night.OpeningCrowd;
        var names = new List<(int Index, double Draw)>();
        var last = new HashSet<int>();
        bool worn = false;
        string? talking = null;
        // Interviews and angles are walked through in the same way.
        void Angle(int i, string key, AnglePlan p)
        {
            string at = $"Segment {i + 1}";
            var seg = night.Angles.Build(p, night.Context(key, Tired, crowd, log) with { Luck = null });
            var r = engine.Play(seg, crowd);
            if (expected != null) expected[key] = (r.Rating, false);
            var (from, to) = engine.Room(p.Type);
            if (seg.Minutes > to) notes.Add(new(false, $"{at}: {Many(seg.Minutes, "minute")} is long for this. It starts to drag after {to:F0}.", key));
            else if (seg.Minutes < from) notes.Add(new(false, $"{at}: this needs at least {Many(from, "minute")} to work.", key));
            if (r.Talk <= -4) notes.Add(new(false, $"{at}: this could be hard work for someone without much charisma.", key));
            if (MatchEngine.Talks(p.Type) && seg.HeardBefore > 0) notes.Add(new(false, $"{at}: the crowd will already have heard from {seg.HeardWho} {(seg.HeardBefore == 1 ? "once" : $"{seg.HeardBefore} times")} tonight.", key));
            if (p.Type == SegmentType.Betrayal && seg.Closeness <= 0 && !seg.RealTeam) notes.Add(new(false, $"{at}: they aren't close, so a betrayal won't mean much.", key));
            if (p is { Type: SegmentType.Challenge, ForLater: false } && !card.Segments.Skip(i + 1).Any(x => x.Match is { } m && m.Sides.Any(a => a.Intersect(p.People).Any(id => id != 0)) && m.Sides.Any(b => b.Intersect(p.Others).Any(id => id != 0))))
                notes.Add(new(false, $"{at}: the challenge is for tonight, but that match isn't on the card after this.", key));
            foreach (var (id, f) in r.Fatigue) fatigue[id] = fatigue.GetValueOrDefault(id) + f;
            double dry = log.DryMinutes;
            log.Angle(seg, r);
            if (log.TalkingRun >= w.Talking)
            {
                // A longer run replaces the note about the shorter one.
                notes.RemoveAll(n => n.Key == talking && n.Text.Contains("talking segments in a row"));
                notes.Add(new(false, $"{at}: that makes {log.TalkingRun} talking segments in a row.", key));
                talking = key;
            }
            if (dry <= engine.Config.Segments!.DryMinutes && log.DryMinutes > engine.Config.Segments.DryMinutes) notes.Add(new(false, $"{at}: the crowd will have waited {log.DryMinutes:F0} minutes for a match by the end of this. They get restless after {engine.Config.Segments.DryMinutes:F0}.", key));
            crowd = night.Break(r.CrowdAfter, card.Segments.Count);
        }
        for (int i = 0; i < card.Segments.Count; i++)
        {
            var s = card.Segments[i];
            foreach (int id in s.Everyone) seen[id] = seen.GetValueOrDefault(id) + 1;
            string at = $"Segment {i + 1}";
            if (s.Angle is { } angle && s.Missing == null) { Angle(i, s.Key, angle); last = []; continue; }
            if (s.Match is not { } p || s.Missing != null) { last = []; continue; }
            if (p.Wrestlers.Where(id => id != 0).GroupBy(id => id).FirstOrDefault(g => g.Count() > 1) is { } twice) { last = []; notes.Add(new(true, $"{at}: {night.World.Person(twice.Key).Name} is in this match twice.", s.Key)); continue; }
            var ctx = night.Context(card, i, Tired, crowd, log);
            var hurt = p.Wrestlers.Where(log.Attacked.Contains).Select(id => night.World.Workers[id].Name).ToList();
            if (hurt.Count > 0) notes.Add(new(false, $"{at}: {MatchWords.Join(hurt)} will start hurt after the attack earlier in the show.", s.Key));
            if (crowd.Fatigue >= w.WornOut && engine.Config.Pacing != null && !worn) { worn = true; notes.Add(new(false, $"{at}: the crowd will be worn out by now. A short, easy match or an interview before it would let them recover.", s.Key)); }
            // The road agent doesn't know who clicks with whom, so nothing here may depend on it. For partners he goes by what the staff has seen.
            var bk = runner.Build(p, ctx);
            bk = bk with { Chemistry = 0, PartnerChemistry = engine.Config.Partners == null ? 0 : night.World.SeenChemistry(bk.Sides, engine.Config, ctx.Seed) };
            foreach (var r in runner.Risks(p, ctx).Where(r => r.Chance >= w.Refusal && !p.Insist).Take(1)) notes.Add(new(false, $"{at}: {MatchWords.RiskText(r)}", s.Key));
            foreach (var x in bk.Everyone)
            {
                matches[x.Id] = matches.GetValueOrDefault(x.Id) + 1;
                if (x.Fatigue >= w.Tired) notes.Add(new(false, $"{at}: {x.Name} will already be {(engine.Config.Fitness.Level(x.Fatigue) >= 3 ? "exhausted" : "tired")} from earlier tonight.", s.Key));
                else if (last.Contains(x.Id)) notes.Add(new(false, $"{at}: {x.Name} wrestles twice in a row, with no time to rest.", s.Key));
            }
            var (slot, closes) = night.LikelySpot(card, i);
            var spot = bk with { Slot = slot, MainEvent = closes };
            foreach (string warning in engine.Preview(spot, crowd, 0, 0).Warnings.Where(t => !t.Contains("crowd may be tired")))
            {
                string text = warning == MatchEngine.SmallNames && engine.Config.Spot != null ? "" : warning == MatchEngine.WeakFinish && bk.Finish == Finish.NoContest && engine.Config.NoContest != null ? MatchWords.NoContestTrouble(bk, engine.StorySense(bk), true) : warning;
                if (text != "") notes.Add(new(false, $"{at}: {text}.", s.Key));
            }
            if (engine.TooSmall(spot, crowd) is { } small)
            {
                string place = closes ? "the main event" : "this spot", who = small.Weak.Count == 0 ? "" : runner.Words.SideName(small.Weak);
                string why = !small.Names ? $"the names are big enough for {place}, but something else holds it back: {small.Why}" : who == "" ? $"these names are small for {place}" : $"{who} {(small.Weak.Count > 1 ? "aren't big enough names" : "isn't a big enough name")} for {place}";
                notes.Add(new(false, $"{at}: {why}. It could cost the match about {Many(small.Cost, "point")}.", s.Key));
            }
            double again = engine.SeenBeforeCost(bk, show.Promotion, "same_match"), many = engine.SeenBeforeCost(bk, show.Promotion, "specials");
            if (again >= 1) notes.Add(new(false, $"{at}: {(ctx.MetTonight >= .95 ? "they already fought" : ctx.MetTonight >= .3 && engine.Config.Tonight!.Unsettled is var u && Math.Abs(ctx.MetTonight - u) < .01 ? "they already fought without a real winner" : "some of them already fought")} tonight. It could cost the match about {Many(again, "point")}.", s.Key));
            if (many >= 1) notes.Add(new(false, $"{at}: this is special match number {ctx.SpecialsTonight + 1} tonight. They feel less special each time, and it could cost about {Many(many, "point")}.", s.Key));
            if (p.MatchType != "Standard" && ctx.SameTypeTonight >= w.SameType) notes.Add(new(false, $"{at}: this is {p.MatchType} match number {ctx.SameTypeTonight + 1} tonight, and the crowd has seen enough of them.", s.Key));
            if (p.Finish != Finish.Clean && ctx.SameFinishTonight >= w.SameFinish) notes.Add(new(false, $"{at}: the crowd has already seen {ctx.SameFinishTonight} matches end this way tonight.", s.Key));
            var work = engine.Work(bk, night.TopOver);
            var res = engine.Evaluate(MatchEngine.With(bk, work), crowd);
            if (expected != null) expected[s.Key] = (engine.Evaluate(bk, crowd).Actual.Final, true);
            foreach (var (id, after) in engine.After(MatchEngine.With(bk, work), res, crowd)) fatigue[id] = fatigue.GetValueOrDefault(id) + after.FatigueGained;
            crowd = night.Break(res.CrowdAfter, card.Segments.Count);
            log.Match([]);
            names.Add((i, bk.Sides.Average(x => x.Max(y => MatchEngine.Popularity(y, night.TopOver)))));
            last = bk.Everyone.Select(x => x.Id).ToHashSet();
        }
        foreach (var (id, n) in matches.Where(x => x.Value >= w.Matches)) notes.Add(new(false, $"{night.World.Workers[id].Name} wrestles {n} times tonight. That is hard on the body, and the crowd will tire of it."));
        foreach (var (id, n) in seen.Where(x => x.Value >= w.Appearances && matches.GetValueOrDefault(x.Key) < w.Matches)) notes.Add(new(false, $"{night.World.Person(id).Name} appears in {n} segments tonight. The crowd may tire of it."));
        if (names.Count >= show.FewestMatches && names.Count > 1 && empty <= w.NearlyFull * show.Minutes && names[^1] is var end && names.SkipLast(1).MaxBy(x => x.Draw) is var big && big.Draw - end.Draw > w.MainEventGap)
            notes.Add(new(false, night.IsFull(card) ? $"Segment {big.Index + 1} has much bigger names than the last match. The last match is the main event, and counts the most."
                : $"If no match follows segment {end.Index + 1}, it is the main event and counts the most. Segment {big.Index + 1} has much bigger names.", card.Segments[end.Index].Key));
        return [.. stops, .. notes.DistinctBy(n => n.Text)];
    }
}
