using WrestlingSim.Data;
using WrestlingSim.Engine;

namespace WrestlingSim.Shows;

/// <summary>Where and when an interview or angle happens.</summary>
public sealed record AngleContext(Luck? Luck, Crowd Crowd, Func<Worker, Worker> Tonight, NightLog Log);

/// <summary>Everything that came out of one interview or angle.</summary>
public sealed record AngleOutcome(AnglePlan Plan, Segment Segment, SegmentResult Result, Crowd CrowdBefore, AngleCard Card)
{
    public double Minutes => Segment.Minutes + Result.MinutesOver;
}

/// <summary>Runs one interview or angle and writes down what happened. Every sentence comes from the plan or the result.</summary>
public sealed class AngleRunner(World world, MatchEngine engine)
{
    readonly MatchWords _words = new(world);

    List<Worker> People(IEnumerable<int> ids) => ids.Where(id => id != 0).Distinct().Select(world.Person).ToList();
    string Side(IReadOnlyList<Worker> w) => w.Count == 0 ? "?" : _words.SideName(w);
    public string Describe(AnglePlan p) => MatchWords.AngleTitle(p.Type, Side(People(p.People)), People(p.People).Count > 1, Side(People(p.Others)));

    public Segment Build(AnglePlan p, AngleContext c)
    {
        var (lead, other, savers) = (People(p.People).Select(c.Tonight).ToList(), People(p.Others).Select(c.Tonight).ToList(), People(p.Savers).Select(c.Tonight).ToList());
        (lead, other) = (world.Together(lead, engine.Config), world.Together(other, engine.Config));
        var voices = lead.Concat(MatchEngine.OtherIsThere(p.Type) ? other : []).ToList();
        var heard = voices.MaxBy(w => c.Log.Heard(w.Id));
        if (!MatchEngine.HasResponse(p.Type)) savers = [];
        return new()
        {
            Type = p.Type, Lead = lead, Other = other, Savers = savers, Response = MatchEngine.HasResponse(p.Type) ? p.Response : PostResponse.Nobody, Minutes = Math.Round(p.Minutes), Backstage = p.Backstage, CanRunOver = c.Luck != null,
            Logic = savers.Count > 0 ? world.Sense(savers, other, p.Response == PostResponse.FakeSave ? other : lead, engine.Config)
                : p.Type == SegmentType.Interruption ? world.Sense(lead, other, other, engine.Config) : p.Type == SegmentType.Alliance ? world.Link(lead, other, engine.Config) : 0,
            Closeness = p.Type == SegmentType.Betrayal ? world.Link(lead, other, engine.Config) : 0, RealTeam = p.Type == SegmentType.Betrayal && world.TeamName(lead.Concat(other).ToList()) != null,
            HeardBefore = heard == null ? 0 : c.Log.Heard(heard.Id), HeardWho = heard?.Name ?? "", AfterTalking = c.Log.AfterTalking, DryMinutes = c.Log.DryMinutes
        };
    }

    public AngleOutcome Run(AnglePlan p, AngleContext c)
    {
        var s = Build(p, c);
        var r = engine.Play(s, c.Crowd, c.Luck);
        return new(p, s, r, c.Crowd, Card(p, s, r, c.Crowd));
    }

    AngleCard Card(AnglePlan p, Segment s, SegmentResult r, Crowd before)
    {
        var reasons = r.Reasons.Where(x => Math.Abs(x.Points) >= 1 && x.Tag != "Score limit").ToList();
        List<ReasonLine> Lines(IEnumerable<PostReason> x) => x.OrderByDescending(y => Math.Abs(y.Points)).Take(5).Select(y => MatchWords.Line(y.Tag, y.Points)).ToList();
        string a = Side(s.Lead), b = Side(s.Other);
        string headline = MatchWords.AngleTitle(s.Type, a, s.Lead.Count > 1, b);
        string story = _words.AngleStory(p, s) + (r.RanOver == null ? "" : $" {r.RanOver.Name} went {MatchWords.Mins(r.MinutesOver)} over the time limit.");
        var after = r.CrowdAfter;

        var changes = new List<string>();
        if (Math.Abs(r.FeudHeat) >= 1 && s.Other.Count > 0) changes.Add($"{MatchWords.Feud(a, b)} {(r.FeudHeat > 0 ? "heated up" : "cooled down")} by {Math.Abs(r.FeudHeat):F0}.");
        if (r.Hurt.Count > 0) changes.Add($"{Side(r.Hurt)} will start any later match tonight hurt.");
        foreach (var w in s.Other.Concat(s.Lead)) if (r.InjuryWeeks.TryGetValue(w.Id, out int weeks)) changes.Add($"{w.Name} was injured and will miss {weeks} {(weeks == 1 ? "week" : "weeks")}.");
        if (p.Type == SegmentType.Challenge) changes.Add(p.ForLater ? $"{a} wants {b} at a later show." : $"{a} wants {b} tonight.");

        double up = after.Heat - before.Heat, rest = before.Fatigue - after.Fatigue;
        List<CrowdLine> crowd =
        [
            new("Heat before", $"{MatchReport.HeatWord(before.Heat)} ({before.Heat:F0})", "How excited they were going in"), new("Heat after", $"{MatchReport.HeatWord(after.Heat)} ({after.Heat:F0})", "How excited they were when it ended"),
            new("Energy before", MatchReport.EnergyWord(before.Fatigue), "Intense segments wear a crowd out"), new("Energy after", MatchReport.EnergyWord(after.Fatigue) + (rest >= 1 ? " (rested a little)" : rest <= -1 ? " (more tired)" : ""), "Calm segments let them breathe")
        ];
        string mood = up >= 3 ? "The crowd got louder" : up >= .75 ? "The crowd warmed up a little" : up <= -3 ? "The crowd cooled off" : up <= -.75 ? "The crowd cooled off a little" : "The crowd stayed about as excited as before";
        string breath = rest >= 1 ? up >= .75 ? ", and got some rest too." : ", but got some rest." : rest <= -1 ? ", and used up some energy." : ".";
        mood += breath;
        if (s.Backstage) mood += " It was shown from backstage, which moves the people in the building less.";
        if (r.HeatLost >= .5) mood += $" They had waited too long for a match, which cost {r.HeatLost:F0} heat.";

        return new(headline, $"{(p.Kind == SegmentKind.Interview ? "Interview" : "Angle")}, {(s.Backstage ? "backstage" : "in the ring")}, {MatchWords.Mins(s.Minutes + r.MinutesOver)}", $"{r.Rating:F0}", story,
            Lines(reasons.Where(x => x.Points > 0)), Lines(reasons.Where(x => x.Points < 0)), crowd, mood, changes, Impact(s, r), Notes(s, r));
    }

    List<ImpactCard> Impact(Segment s, SegmentResult r)
    {
        var cards = new List<ImpactCard>();
        foreach (var w in s.Lead.Concat(MatchEngine.OtherIsThere(s.Type) ? s.Other : []).Concat(s.Savers).DistinctBy(w => w.Id))
        {
            double fans = Math.Clamp(w.Over + r.Popularity.GetValueOrDefault(w.Id), 0, 100) - w.Over, momentum = Math.Clamp(w.Momentum + r.Momentum.Where(m => m.Worker.Id == w.Id).Sum(m => m.Change), -1, 1) - w.Momentum, tired = Math.Min(100, w.Fatigue + r.Fatigue.GetValueOrDefault(w.Id));
            int level = engine.Config.Fitness.Level(tired);
            bool hurt = r.InjuryWeeks.TryGetValue(w.Id, out int weeks);
            cards.Add(new(w.Name,
            [
                new("Popularity", Math.Abs(fans) < .05 ? "No change" : $"{(fans > 0 ? "+" : "−")}{Math.Abs(fans):F1}", fans >= .05, fans <= -.05), MatchReport.MomentumLine(momentum),
                new("Fatigue", MatchReport.FatigueWord(level), IsBad: level >= 2), hurt ? new("Injury", $"Out {weeks} {(weeks == 1 ? "week" : "weeks")}", IsBad: true) : new("Injury", "None")
            ], r.Hurt.Any(x => x.Id == w.Id) ? "Took a beating, and will feel it in any later match tonight." : "",
            $"Popularity {w.Over:F1} to {w.Over + fans:F1}. Momentum {w.Momentum:F2} to {w.Momentum + momentum:F2}. Fatigue {w.Fatigue:F1} to {tired:F1}."));
        }
        return cards;
    }

    static List<AgentNote> Notes(Segment s, SegmentResult r)
    {
        var notes = new List<AgentNote>();
        void Say(NoteKind kind, string text, params string[] names) => notes.Add(new(kind, names, text));
        foreach (var w in s.Other) if (r.InjuryWeeks.TryGetValue(w.Id, out int weeks)) Say(NoteKind.Injury, $"{w.Name} was hurt and will miss {weeks} {(weeks == 1 ? "week" : "weeks")}.", w.Name);
        // Name the voice that decided it: the best talker when it went well, the weakest when it didn't.
        var voices = MatchEngine.OtherIsThere(s.Type) ? new[] { s.Lead, s.Other } : [s.Lead];
        var talkers = voices.Select(v => v.MaxBy(w => w.Charisma)!).ToList();
        if (r.Talk >= 8) Say(NoteKind.Microphone, $"{talkers.MaxBy(w => w.Charisma)!.Name} was excellent on the microphone.", talkers.MaxBy(w => w.Charisma)!.Name);
        else if (r.Talk <= -4 && r.Rating < 70) Say(NoteKind.Struggled, $"{talkers.MinBy(w => w.Charisma)!.Name} struggled on the microphone.", talkers.MinBy(w => w.Charisma)!.Name);
        if (MatchEngine.Talks(s.Type) && s.HeardBefore >= 2) Say(NoteKind.Overexposed, $"The crowd had heard enough from {s.HeardWho} tonight.", s.HeardWho);
        if (r.RanOver is { } late) Say(NoteKind.RanLong, $"{late.Name} went {MatchWords.Mins(r.MinutesOver)} over the time limit.", late.Name);
        return notes;
    }
}
