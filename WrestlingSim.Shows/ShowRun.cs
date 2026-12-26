using WrestlingSim.Engine;

namespace WrestlingSim.Shows;

/// <summary>Someone booked for a match was hurt earlier tonight.</summary>
public sealed record InjuryProblem(CardSegment Segment, IReadOnlyList<Worker> Hurt);

/// <summary>What to do about it. For now the only answer the game gives is to cancel, but a changed segment (a replacement, another match, an angle) is already understood.</summary>
public abstract record InjuryAnswer
{
    public sealed record Cancel : InjuryAnswer;
    public sealed record UseInstead(CardSegment Segment) : InjuryAnswer;
}

public enum IncidentKind { Injury, Canceled, ChangeOfPlan, Backstage, Decision, Storyline, Title }
/// <summary>Something worth remembering. Fans and critics only know about the public ones.</summary>
public sealed record Incident(IncidentKind Kind, bool Public, string Text, string? Key = null, int? WorkerId = null);

/// <summary>One segment after it ran, with everything the save needs.</summary>
public sealed record RunSegment(CardSegment Booked, int Number, double Start, double Minutes, MatchOutcome? Outcome, string? Canceled, AngleOutcome? Angle = null)
{
    public bool Happened => Canceled == null;
    /// <summary>The crowd as this segment left it.</summary>
    public Crowd? CrowdAfter => Outcome?.CrowdAfter ?? Angle?.Result.CrowdAfter;
}

/// <summary>
/// Runs a card from first segment to last. Tiredness, mood, injuries and the crowd carry over from one segment to the next. Call Next until Done; if Problem is set, Answer it first.
/// </summary>
public sealed class ShowRun
{
    readonly ShowNight _night;
    readonly ShowCard _card;
    readonly Dictionary<int, Worker> _workers = [];
    readonly Dictionary<int, int> _hurt = [];
    readonly Dictionary<int, double> _over = [];
    readonly List<RunSegment> _done = [];
    readonly List<Incident> _incidents = [];
    readonly NightLog _log = new();
    CardSegment? _instead;
    Crowd _crowd;
    double _clock;
    int _next;
    /// <summary>The belts as they are right now, because one can change hands and be defended again the same night.</summary>
    readonly Dictionary<int, Belt> _belts;

    public ShowRun(ShowNight night, ShowCard card)
    {
        (_night, _card) = (night, card);
        _crowd = night.OpeningCrowd;
        _belts = night.Belts.ToDictionary(b => b.Id);
        foreach (var s in card.Segments) if (s.Match is { Insist: true } p) _incidents.Add(new(IncidentKind.Decision, false, $"Management ordered the ending of {night.Runner.Describe(p)}, after someone refused to lose.", s.Key));
        FindProblem();
    }

    public bool Done => _next >= _card.Segments.Count;
    public InjuryProblem? Problem { get; private set; }
    public IReadOnlyList<RunSegment> Segments => _done;
    public IReadOnlyList<Incident> Incidents => _incidents;
    /// <summary>How everyone who worked tonight feels now.</summary>
    public IReadOnlyDictionary<int, Worker> Workers => _workers;
    /// <summary>How popular everyone in a match is after tonight.</summary>
    public IReadOnlyDictionary<int, double> Popularity => _over;
    /// <summary>Weeks out for anyone who was hurt.</summary>
    public IReadOnlyDictionary<int, int> Injuries => _hurt;
    public IReadOnlyDictionary<int, Crowd> CrowdBefore => _crowds;
    readonly Dictionary<int, Crowd> _crowds = [];

    Worker Now(Worker w) => _workers.GetValueOrDefault(w.Id, w);
    /// <summary>What later segments remember about earlier ones.</summary>
    public NightLog Log => _log;
    string Name(int id) => _night.World.Person(id).Name;

    void FindProblem()
    {
        Problem = null;
        if (Done || _card.Segments[_next].Match is not { } p) return;
        var hurt = p.Wrestlers.Where(_hurt.ContainsKey).Select(id => _night.World.Workers[id]).ToList();
        if (hurt.Count > 0) Problem = new(_card.Segments[_next], hurt);
    }

    public void Answer(InjuryAnswer answer)
    {
        if (Problem is not { } problem) return;
        Problem = null;
        if (answer is InjuryAnswer.UseInstead other) { _instead = other.Segment with { Key = problem.Segment.Key }; return; }
        string title = Title(problem.Segment), who = MatchWords.Join(problem.Hurt.Select(w => w.Name).ToList());
        string why = $"Canceled, because {who} {(problem.Hurt.Count > 1 ? "were" : "was")} hurt earlier in the show.";
        _done.Add(new(problem.Segment, _next + 1, _clock, 0, null, why));
        _incidents.Add(new(IncidentKind.Canceled, true, $"Segment {_next + 1} ({title}) was canceled, because {who} {(problem.Hurt.Count > 1 ? "were" : "was")} hurt earlier in the show.", problem.Segment.Key));
        _next++;
        FindProblem();
    }

    /// <summary>One word for how a match was decided, such as Pinfall.</summary>
    public string Method(MatchOutcome o) => _night.Runner.Reports.Method(o.Booking);

    string Title(CardSegment s) => _night.Title(s);

    /// <summary>Run one segment.</summary>
    public void Next()
    {
        if (Done) return;
        if (Problem != null) throw new InvalidOperationException("Someone is hurt. Answer the problem before going on.");
        var s = _instead ?? _card.Segments[_next];
        _instead = null;
        if (s.Angle != null) { NextAngle(s); return; }
        var plan = Without(s.Match!, s.Key);
        var ctx = _night.Context(_card, _next, Now, _crowd, _log, _done.Where(d => !d.Happened).Select(d => d.Booked.Key).ToHashSet()) with { OnAir = true, Belt = OnTheLine(plan, s.Key) };
        _crowds[_next] = _crowd;
        var o = _night.Runner.Run(plan, ctx);
        double minutes = plan.TotalMinutes + (o.Opener?.Result.MinutesOver ?? 0);
        _done.Add(new(s with { Match = plan }, _next + 1, _clock, minutes, o, null));
        _clock += minutes;
        Carry(o, s.Key);
        if (o.Title is { } t)
        {
            _belts[t.After.Id] = t.After;
            _incidents.Add(new(IncidentKind.Title, true, _night.Runner.Reports.TitleStory(t, o.Booking), s.Key));
        }
        _crowd = _night.Break(o.CrowdAfter, _card.Segments.Count);
        _next++;
        FindProblem();
    }

    /// <summary>The belt for this match as it is now. When an earlier match didn't go as booked, the champion can be someone who isn't in this one. Then it goes ahead without a title.</summary>
    Belt? OnTheLine(MatchPlan p, string key)
    {
        if (p.TitleId is not { } id || !_belts.TryGetValue(id, out var belt)) return null;
        if (Titles.Problem(belt, p, _night.World) is not { } wrong) return belt;
        _incidents.Add(new(IncidentKind.ChangeOfPlan, false, $"The {belt.Title} wasn't on the line in segment {_next + 1} after all. {wrong}", key));
        return null;
    }

    void NextAngle(CardSegment s)
    {
        _crowds[_next] = _crowd;
        var plan = s.Angle!;
        var gone = plan.Everyone.Where(_hurt.ContainsKey).ToList();
        if (gone.Count > 0)
        {
            List<int> Left(List<int> x) => x.Where(id => !_hurt.ContainsKey(id)).ToList();
            string who = MatchWords.Join(gone.Select(Name).ToList()), was = gone.Count > 1 ? "were" : "was";
            plan = plan with { People = Left(plan.People), Others = MatchEngine.OtherIsThere(plan.Type) ? Left(plan.Others) : plan.Others, Savers = Left(plan.Savers) };
            if (plan.Savers.Count == 0 && plan.Response is PostResponse.Save or PostResponse.FakeSave) plan = plan with { Response = PostResponse.Officials };
            if (plan.Missing() != null)
            {
                _done.Add(new(s, _next + 1, _clock, 0, null, $"Canceled, because {who} {was} hurt earlier in the show."));
                _incidents.Add(new(IncidentKind.Canceled, true, $"Segment {_next + 1} ({Title(s)}) was canceled, because {who} {was} hurt earlier in the show.", s.Key));
                _next++;
                FindProblem();
                return;
            }
            foreach (int id in gone) _incidents.Add(new(IncidentKind.ChangeOfPlan, false, $"{Name(id)} was hurt earlier, so segment {_next + 1} ({_night.Angles.Describe(plan)}) went ahead without them.", s.Key, id));
        }
        var o = _night.Angles.Run(plan, _night.Context(s.Key, Now, _crowd, _log));
        var r = o.Result;
        _done.Add(new(s with { Angle = plan }, _next + 1, _clock, o.Minutes, null, null, o));
        _clock += o.Minutes;
        foreach (var (id, tired) in r.Fatigue)
        {
            var before = Now(_night.World.Person(id));
            _over[id] = Math.Clamp(_over.GetValueOrDefault(id, before.Over) + r.Popularity.GetValueOrDefault(id), 0, 100);
            _workers[id] = before with { Fatigue = Math.Clamp(before.Fatigue + tired, 0, 100) };
        }
        Momentum(r.Momentum);
        Injured(r.InjuryWeeks, s.Key);
        _log.Angle(o.Segment, r);
        if (o.Segment.Other.Count > 0) Story(r.FeudHeat, Side(o.Segment.Lead), Side(o.Segment.Other), s.Key);
        if (plan.Type == SegmentType.Challenge) _incidents.Add(new(IncidentKind.Storyline, true, $"{Side(o.Segment.Lead)} challenged {Side(o.Segment.Other)} to a match {(plan.ForLater ? "at a later show" : "tonight")}.", s.Key));
        _crowd = _night.Break(r.CrowdAfter, _card.Segments.Count);
        _next++;
        FindProblem();
    }

    string Side(IReadOnlyList<Worker> side) => _night.Runner.Words.SideName(side);

    void Momentum(IEnumerable<MomentumChange> changes)
    {
        foreach (var c in changes)
        {
            var before = Now(_night.World.Person(c.Worker.Id));
            _workers[c.Worker.Id] = before with { Momentum = Math.Clamp(before.Momentum + c.Change, -1, 1) };
        }
    }

    void Injured(IEnumerable<KeyValuePair<int, int>> injuries, string key)
    {
        foreach (var (id, weeks) in injuries)
        {
            _hurt[id] = Math.Max(_hurt.GetValueOrDefault(id), weeks);
            _incidents.Add(new(IncidentKind.Injury, true, $"{Name(id)} was hurt and will miss {weeks} {(weeks == 1 ? "week" : "weeks")}.", key, id));
        }
    }

    void Story(double heat, string a, string b, string key) { if (Math.Abs(heat) >= 1) _incidents.Add(new(IncidentKind.Storyline, true, $"{MatchWords.Feud(a, b)} {(heat > 0 ? "heated up" : "cooled down")}.", key)); }

    /// <summary>Remember the talking, the feuds and the beatings around a match for the rest of the night.</summary>
    void Remember(MatchOutcome o)
    {
        var talked = new List<int>();
        if (o.Opener is { } pre)
        {
            var (lead, other) = MatchEngine.Cast(o.Booking, pre.Plan);
            if (_night.Engine.Config.PreMatch.Scenes[System.Text.Json.JsonNamingPolicy.SnakeCaseLower.ConvertName(pre.Plan.Scene.ToString())].Talk > 0) talked.AddRange((MatchEngine.NeedsWho(pre.Plan.Scene) && pre.Plan.Who.Count > 0 || MatchEngine.NeedsGuest(pre.Plan.Scene) ? lead : lead.Concat(other)).Select(w => w.Id));
            _log.Feud(lead, other, pre.Result.FeudHeat); _log.Beaten(MatchEngine.BeatenDown(o.Booking, pre.Plan));
        }
        _log.Match(talked);
        if (o.Scene is { } post)
        {
            var (lead, other) = MatchEngine.Cast(o.Booking, post.Plan);
            _log.Feud(lead, other, post.Result.FeudHeat);
            if (MatchEngine.IsAttack(post.Plan.Scene) && post.Plan.Response is not (PostResponse.FightsBack or PostResponse.Save)) _log.Beaten(other);
        }
    }

    /// <summary>Anyone hurt earlier can't run in, interfere or make a save. The match goes on without them.</summary>
    MatchPlan Without(MatchPlan p, string key)
    {
        var gone = p.Guests.Concat(p.Interferers).Concat(p.RunIns).Concat(p.Savers).Where(_hurt.ContainsKey).Distinct().ToList();
        if (gone.Count == 0) return p;
        List<int> Left(List<int> x) => x.Where(id => !_hurt.ContainsKey(id)).ToList();
        p = p with { Guests = Left(p.Guests), Interferers = Left(p.Interferers), RunIns = Left(p.RunIns), Savers = Left(p.Savers) };
        if (MatchEngine.NeedsGuest(p.Opener) && p.Guests.Count == 0) p = p with { Opener = PreScene.None };
        if (p.HasInterference && p.Interferers.Count == 0)
            p = p with { Finish = p.Decided ? Finish.Clean : Finish.NoContest, Scene = p.Scene is PostScene.InterfererAttacksLoser or PostScene.InterfererAttacksWinner or PostScene.InterfererCelebrates or PostScene.WinnerTurns or PostScene.LoserTurns ? PostScene.None : p.Scene };
        if (MatchEngine.NeedsRunIn(p.Scene) && p.RunIns.Count == 0) p = p with { Scene = PostScene.None };
        if (MatchEngine.NeedsSaver(p.Scene, p.Response) && p.Savers.Count == 0) p = p with { Response = PostResponse.Officials };
        foreach (int id in gone) _incidents.Add(new(IncidentKind.ChangeOfPlan, false, $"{Name(id)} was hurt earlier, so segment {_next + 1} ({_night.Runner.Describe(p)}) went ahead without them getting involved.", key, id));
        return p;
    }

    void Carry(MatchOutcome o, string key)
    {
        var moods = o.Booking.Work.ToDictionary(r => r.Worker.Id);
        foreach (var w in o.Booking.Everyone)
        {
            var a = o.After[w.Id];
            var before = Now(_night.World.Workers[w.Id]);
            // New popularity counts from tomorrow. Tonight the crowd still sees them as they arrived.
            _over[w.Id] = Math.Clamp(_over.GetValueOrDefault(w.Id, before.Over) + a.OverChange, 0, 100);
            _workers[w.Id] = before with
            {
                Fatigue = Math.Clamp(before.Fatigue + a.FatigueGained, 0, 100), Condition = Math.Clamp(before.Condition - a.ConditionLost, 0, 100), Momentum = a.Momentum,
                Morale = Math.Clamp(before.Morale + a.MoraleChange, 0, 100), Resentment = Math.Clamp(before.Resentment + (moods.TryGetValue(w.Id, out var m) ? m.ResentmentChange : 0), 0, 10)
            };
        }
        Momentum((o.Opener?.Result.Momentum ?? []).Concat(o.Scene?.Result.Momentum ?? []));
        Injured(o.Result.InjuryWeeks.Concat(o.Scene?.Result.InjuryWeeks ?? new Dictionary<int, int>()), key);
        Remember(o);
        foreach (string note in o.Backstage) _incidents.Add(new(o.Booking.OffScript && note.Contains("ignored the plan") ? IncidentKind.ChangeOfPlan : IncidentKind.Backstage, false, note, key));
        if (o.Opener is { Result: { FeudA: { } a1, FeudB: { } b1 } } pre) Story(pre.Result.FeudHeat, a1.Name, b1.Name, key);
        if (o.Scene is { Result: { FeudA: { } a2, FeudB: { } b2 } } post) Story(post.Result.FeudHeat, a2.Name, b2.Name, key);
    }

    /// <summary>The results, once every segment is over.</summary>
    public ShowReport Report()
    {
        var show = _night.Show;
        var ran = _done.Where(d => d.Outcome != null).ToList();
        var shown = _done.Where(d => d.Happened).ToList();
        double used = shown.Sum(d => d.Minutes);
        var segments = _done.Select(d => new SegmentReport { Key = d.Booked.Key, Number = d.Number, Title = Title(d.Booked), Start = d.Start, Minutes = d.Minutes, MainEvent = d == ran.LastOrDefault(), Card = d.Outcome?.Card, Angle = d.Angle?.Card, Canceled = d.Canceled }).ToList();
        var basis = new ShowReport { Show = show.Name, When = show.When, Rating = 0, Verdict = "The show fell apart", Crowd = $"The crowd arrived {MatchReport.Arrival(_night.OpeningCrowd.Heat)} ({_night.OpeningCrowd.Heat:F0} heat).", Used = used, Available = show.Minutes, Segments = segments, Pulse = Pulse(shown), Stories = Stories(), Titles = _done.Where(d => d.Outcome?.Title != null).Select(d => TitleLine(d.Outcome!)).ToList() };
        if (ran.Count == 0) return basis;

        var main = ran[^1];
        var order = new List<Watched>();
        foreach (var d in shown)
        {
            string title = Title(d.Booked);
            if (d.Angle is { } angle) { order.Add(new(title, angle.Result.Rating, angle.Minutes, true, true)); continue; }
            if (d.Outcome!.Opener is { } pre) order.Add(new($"Before {title}", pre.Result.Rating, pre.Plan.Minutes + pre.Result.MinutesOver, true));
            if (d != main) order.Add(new(title, d.Outcome.Result.Actual.Final, d.Booked.Match!.Minutes, false));
            if (d.Outcome.Scene is { } post) order.Add(new($"After {title}", post.Result.Rating, post.Plan.Minutes, true));
        }
        var verdict = ShowRating.Judge(_night.Config.MainEvent, main.Outcome!.Booking, main.Outcome.Result);
        var seen = shown.SelectMany(d => d.Booked.Everyone).GroupBy(id => id).ToDictionary(g => g.Key, g => g.Count());
        double empty = Math.Max(0, show.Minutes - used);
        var score = ShowRating.Rate(_night.Config, order, main.Outcome.Result.Actual.Final, main.Booked.Match!.Minutes, verdict, show.Minutes, empty, seen.Values);
        var parts = new List<ReasonLine> { new(order.Count > 0 ? $"Main event, {_night.Config.Rating.MainEvent:P0} of the rating".Replace(" %", "%") : "Main event", $"{score.MainPart:F0}") };
        if (order.Count > 0) parts.Add(new($"The rest of the card, {1 - _night.Config.Rating.MainEvent:P0} of the rating".Replace(" %", "%"), $"{score.CardPart:F0}"));
        void Off(string text, double points) { if (points >= 0.5) parts.Add(new(text, MatchWords.Signed(-points))); }
        Off("The main event fell short of what the crowd expected", verdict.Penalty);
        Off($"{empty:F0} minutes were empty", score.Empty);
        Off("Too much talking for the amount of wrestling", score.Talk);
        var often = seen.Where(x => x.Value > _night.Config.Rating.RepeatFree).OrderByDescending(x => x.Value).Select(x => Name(x.Key)).ToList();
        if (often.Count > 0) Off($"{(often.Count > 3 ? "Several people were" : MatchWords.Join(often) + (often.Count > 1 ? " were" : " was"))} on the show too often", score.Repeats);

        string F(double x) => $"{x:F0}";
        var best = ran.MaxBy(d => d.Outcome!.Result.Actual.Final)!; var loud = ran.MaxBy(d => d.Outcome!.Result.Actual.Cr)!;
        var awards = new List<Award> { new("Match of the night", Title(best.Booked), F(best.Outcome!.Result.Actual.Final)), new("Biggest crowd reaction", Title(loud.Booked), F(loud.Outcome!.Result.Actual.Cr)) };
        if (order.Where(x => x.IsScene).MaxBy(x => x.Rating) is { } talked) awards.Insert(1, new("Best interview or angle", talked.Title, F(talked.Rating)));
        var worst = ran.Select(d => (T: Title(d.Booked), R: d.Outcome!.Result.Actual.Final)).Concat(order.Where(x => x.IsScene).Select(x => (T: x.Title, R: x.Rating))).MinBy(x => x.R);
        if (ran.Count + order.Count(x => x.IsScene) > 1) awards.Add(new("Weakest part of the show", worst.T, F(worst.R)));
        // Who the fans think more or less of after tonight, when it is enough to notice.
        var moved = _over.Select(x => (Name: Name(x.Key), Change: x.Value - _night.World.Person(x.Key).Over)).ToList();
        if (moved.Where(x => x.Change >= .5).OrderByDescending(x => x.Change).FirstOrDefault() is { Name: not null } up) awards.Add(new("Won over the most fans", up.Name, $"+{up.Change:F1}"));
        if (moved.Where(x => x.Change <= -.5).OrderBy(x => x.Change).FirstOrDefault() is { Name: not null } down) awards.Add(new("Lost the most fans", down.Name, $"−{-down.Change:F1}"));
        return basis with
        {
            Rating = Math.Round(score.Rating, 1), Verdict = ShowRating.Word(score.Rating), MainEvent = verdict.Word, MainEventWhy = verdict.Why, Parts = parts, Sum = Sum(score, used, empty, often), Awards = awards,
            Injuries = _incidents.Where(i => i.Kind is IncidentKind.Injury or IncidentKind.Canceled).Select(i => i.Text).ToList(),
            Agent = [.. _incidents.Where(i => i.Kind == IncidentKind.ChangeOfPlan && !i.Text.Contains("ignored the plan")).Select(i => i.Text).Distinct(), .. MatchReport.Night(shown.Select(d => (Title(d.Booked), d.Outcome?.Card.Agent ?? d.Angle!.Card.Agent)))]
        };
    }

    /// <summary>The crowd after each segment. The first line is how they arrived.</summary>
    List<CrowdPoint> Pulse(List<RunSegment> shown)
    {
        static CrowdPoint At(string number, string title, Crowd c) => new(number, title, Math.Round(c.Heat), MatchReport.HeatWord(c.Heat), MatchReport.EnergyWord(c.Fatigue));
        return [At("", "Doors open", _night.OpeningCrowd), .. shown.Select(d => At($"{d.Number}", Title(d.Booked), d.CrowdAfter!))];
    }

    string TitleLine(MatchOutcome o)
    {
        var t = o.Title!;
        string story = _night.Runner.Reports.TitleStory(t, o.Booking), from = t is { Result: TitleResult.Change, Before.IsVacant: false } ? $" {MatchWords.Stop($"The title was held by {Side(t.Before.Holders.Select(_night.World.Person).ToList())}")}" : "";
        return $"{story}{from}";
    }

    /// <summary>What the night did to each feud, biggest change first. Several members of one side are told as one story.</summary>
    List<string> Stories() => _done.Where(d => d.Happened).SelectMany(d => Changes(d)).GroupBy(x => string.CompareOrdinal(x.A, x.B) < 0 ? (x.A, x.B) : (x.B, x.A)).Select(g => (g.First().A, g.First().B, Heat: g.Sum(x => x.Heat)))
        .Where(x => Math.Abs(x.Heat) >= 1).OrderByDescending(x => Math.Abs(x.Heat)).Take(6).Select(x => $"{MatchWords.Feud(x.A, x.B)} {(x.Heat > 0 ? "heated up" : "cooled down")} by {Math.Abs(x.Heat):F0}.").ToList();

    IEnumerable<(string A, string B, double Heat)> Changes(RunSegment d)
    {
        if (d.Angle is { } x && x.Segment.Other.Count > 0) yield return (Side(x.Segment.Lead), Side(x.Segment.Other), x.Result.FeudHeat);
        if (d.Outcome?.Opener is { Result: { FeudA: { } a, FeudB: { } b } } pre) yield return (a.Name, b.Name, pre.Result.FeudHeat);
        if (d.Outcome?.Scene is { Result: { FeudA: { } p, FeudB: { } q } } post) yield return (p.Name, q.Name, post.Result.FeudHeat);
    }

    /// <summary>The rating written out as a sum that adds up on screen.</summary>
    List<SumLine> Sum(ShowScore s, double used, double empty, List<string> often)
    {
        var r = _night.Config.Rating;
        double available = _night.Show.Minutes, total = Math.Round(s.Rating, 1);
        var off = new List<(string Label, string Detail, double Points)>();
        void Off(string label, string detail, double points) { if (Math.Round(points, 1) > 0) off.Add((label, detail, Math.Round(points, 1))); }
        Off("Empty time", $"{empty:F0} of {available:F0} minutes had nothing on. The first {Math.Floor(r.EmptyFree * available):F0} are free.", s.Empty);
        Off("Main event below expectations", s.Main.Why, s.Main.Penalty);
        Off("Too much talking", "There was too much talking for the amount of wrestling.", s.Talk);
        Off("Overused wrestlers", $"{MatchWords.Join(often)} {(often.Count > 1 ? "were" : "was")} in more than {r.RepeatFree} segments.", s.Repeats);
        double penalties = off.Sum(x => x.Points), main = Math.Round(s.MainPart * r.MainEvent, 1), rest = Math.Round(s.CardPart * (1 - r.MainEvent), 1);
        // Rounding can leave the lines a tenth apart from the total, so the biggest one takes up the difference. A show can't go below 0 or above 100.
        double slip = Math.Round(total + penalties - main - rest, 1);
        if (Math.Abs(slip) <= .3) rest = Math.Round(rest + slip, 1);
        var lines = new List<SumLine> { new("Main event", $"Rated {s.MainPart:F0}, and counts for {r.MainEvent * 100:F0}%", $"{main:F1}", true), new("Rest of the card", $"Averaged {s.CardPart:F0}, and counts for {(1 - r.MainEvent) * 100:F0}%", $"{rest:F1}", true) };
        lines.Add(new("Penalties", off.Count == 0 ? "None. The card was well built." : "", penalties > 0 ? $"−{penalties:F1}" : "0", true));
        if (off.Count > 0) lines.AddRange(off.Select(x => new SumLine(x.Label, x.Detail, $"−{x.Points:F1}")));
        lines.Add(new("Show rating", "", $"{total:F1}", true, true));
        return lines;
    }

    /// <summary>Run the whole card, canceling any match that loses a wrestler to injury.</summary>
    public static ShowRun All(ShowNight night, ShowCard card)
    {
        var run = new ShowRun(night, card);
        while (!run.Done) if (run.Problem != null) run.Answer(new InjuryAnswer.Cancel()); else run.Next();
        return run;
    }
}
