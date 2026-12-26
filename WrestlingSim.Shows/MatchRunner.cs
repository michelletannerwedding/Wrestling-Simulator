using WrestlingSim.Data;
using WrestlingSim.Engine;

namespace WrestlingSim.Shows;

/// <summary>Where and when a match happens. The match test leaves most of this alone; a show fills it in from the card.</summary>
public sealed record MatchContext
{
    public required Luck Luck { get; init; }
    /// <summary>Dice for things that belong to the whole night, such as who turns up late or refuses to lose. The match's own dice when null.</summary>
    public Luck? NightLuck { get; init; }
    /// <summary>Decides who has hidden chemistry with whom. It must stay the same for a whole save.</summary>
    public required string Seed { get; init; }
    public bool Personalities { get; init; } = true;
    public double ShowImportance { get; init; } = 0.3;
    /// <summary>The promotion whose crowd is watching. Worked out from the wrestlers when null.</summary>
    public string? Home { get; init; }
    /// <summary>The crowd as the last segment left it. A fresh crowd when null.</summary>
    public Crowd? Crowd { get; init; }
    /// <summary>How each wrestler is tonight: fatigue, mood and momentum.</summary>
    public Func<Worker, Worker> Tonight { get; init; } = w => w;
    public double Slot { get; init; } = 0.6;
    public bool MainEvent { get; init; }
    public int SameTypeTonight { get; init; }
    public int SameFinishTonight { get; init; }
    public double MetTonight { get; init; }
    public double WrestledTonight { get; init; }
    public int SpecialsTonight { get; init; }
    /// <summary>Recent matches without a winner, when the game knows. Otherwise the booker says so in the plan.</summary>
    public int? RecentNoWinner { get; init; }
    /// <summary>Feud heat these opponents built up earlier in this show.</summary>
    public double FeudTonight { get; init; }
    /// <summary>Everyone who was beaten up earlier in this show.</summary>
    public IReadOnlySet<int>? AttackedTonight { get; init; }
    /// <summary>The belt that is on the line, as it is when the bell rings.</summary>
    public Belt? Belt { get; init; }
    public TitleRules TitleRules { get; init; } = new();
    public (double Counts, string Why)? TitleSpot { get; init; }
    public DateOnly Date { get; init; }
    /// <summary>The show is on the air, so nobody can stop it by refusing. They can only do as told, badly.</summary>
    public bool OnAir { get; init; }
}

/// <summary>Someone who won't lose, and what to say about it.</summary>
public sealed record Objection(Worker Worker, string Title, string Why, string LetWin);

/// <summary>Everything that came out of one match. When there is an objection, the match has not happened.</summary>
public sealed record MatchOutcome
{
    public Objection? Objection { get; init; }
    public Booking Booking { get; init; } = null!;
    public MatchResult Result { get; init; } = null!;
    public (PreMatch Plan, PreResult Result)? Opener { get; init; }
    public (PostMatch Plan, PostResult Result)? Scene { get; init; }
    /// <summary>What happened to the belt, when one was on the line.</summary>
    public TitleOutcome? Title { get; init; }
    public Crowd CrowdBefore { get; init; } = null!;
    public Crowd CrowdAfter { get; init; } = null!;
    public IReadOnlyDictionary<int, AfterMatch> After { get; init; } = new Dictionary<int, AfterMatch>();
    /// <summary>Trouble and refusals only. Fans never saw these.</summary>
    public IReadOnlyList<string> Backstage { get; init; } = [];
    public ResultCard Card { get; init; } = null!;
}

/// <summary>Runs one match from the refusals to the aftermath. The match test and the show both come through here, so they can never rate a match differently.</summary>
public sealed class MatchRunner(World world, MatchEngine engine)
{
    readonly MatchWords _words = new(world);
    readonly MatchReport _report = new(world, engine, new(world));
    public MatchReport Reports => _report;
    EngineConfig Cfg => engine.Config;
    public MatchWords Words => _words;

    public List<Worker> People(IEnumerable<int> ids) => ids.Where(id => id != 0).Select(world.Person).ToList();
    public string Home(IEnumerable<Worker> w) => w.Select(world.HomeOf).FirstOrDefault(h => h != null) ?? "WWF";
    public MatchStyle Style(MatchPlan p) => Cfg.MatchStyles.First(s => s.Name == p.Style);
    public string Describe(MatchPlan p) => _words.Versus(p.Sides.Select(s => (IReadOnlyList<Worker>)People(s)).ToList());

    PreMatch? Opener(MatchPlan p, MatchContext c)
    {
        if (p.Opener == PreScene.None) return null;
        List<Worker> Get(IEnumerable<int> ids) => People(ids).Select(c.Tonight).ToList();
        var who = MatchEngine.NeedsWho(p.Opener) && p.OpenerSide >= 0 ? Get(p.Sides[p.OpenerSide]) : [];
        var rest = Get(p.Sides.SelectMany(s => s)).Where(w => who.All(x => x.Id != w.Id)).ToList();
        var guests = Get(p.Guests);
        double logic = guests.Count == 0 ? 0 : p.Opener == PreScene.RunInAttacks ? world.Sense(guests, rest, who, Cfg) : world.Sense(guests, rest, rest, Cfg);
        return new PreMatch { Scene = p.Opener, Minutes = Math.Round(p.OpenerMinutes), Who = who, Guests = guests, Logic = logic, CanRunOver = c.Personalities };
    }

    /// <summary>The plan as the engine wants it, with the winning side first.</summary>
    public Booking Build(MatchPlan p, MatchContext c)
    {
        var order = p.Decided ? p.Sides.Select((s, i) => (s, i)).OrderByDescending(x => x.i == p.Winner).Select(x => x.s) : p.Sides;
        var sides = order.Select(s => (IReadOnlyList<Worker>)world.Together(People(s).Select(c.Tonight).ToList(), Cfg)).ToList();
        var helpers = People(p.Interferers).Select(c.Tonight).ToList();
        var finish = !p.HasInterference ? p.Finish : p.Interference switch
        {
            InterferenceKind.CausesDq => Finish.Disqualification, InterferenceKind.Backfires => Finish.Backfire, InterferenceKind.DoubleOut => Finish.NoContest, _ => Finish.Interference
        };
        // Interference makes more sense when the person has a link to the side they are helping.
        IReadOnlyList<Worker> others = sides.Skip(1).SelectMany(s => s).ToList();
        var (helped, targets) = finish == Finish.Interference ? (sides[0], others) : (others, sides[0]);
        helpers = world.Together(helpers, Cfg, helped);
        var bk = new Booking
        {
            Sides = sides, MatchType = p.MatchType, Minutes = Math.Round(p.Minutes), Finish = finish, StyleSpectacle = Style(p).Spectacle, Interferers = helpers,
            InterferenceLogic = helpers.Count == 0 || finish == Finish.NoContest ? 0 : world.Sense(helpers, helped, targets, Cfg),
            Chemistry = world.OpponentChemistry(sides, Cfg, c.Seed), Teamwork = world.Teamwork(sides, Cfg), Familiar = Cfg.Partners == null ? 0 : world.Familiar(sides), PartnerChemistry = Cfg.Partners == null ? 0 : world.PartnerChemistry(sides, Cfg, c.Seed),
            TeamFinish = TeamFinish(sides),
            Bonds = world.Bonds(sides.SelectMany(s => s).ToList()), Requested = p.Effort, Light = p.Light, ShowImportance = c.ShowImportance,
            TitleMatch = c.Belt != null || p.TitlePrestige > 0, TitlePrestige = c.Belt?.Weight ?? p.TitlePrestige, FeudHeat = p.FeudHeat, FeudStage = p.FeudStage, Purpose = p.Purpose, Instruction = p.Instruction,
            Slot = c.Slot, MainEvent = c.MainEvent, SameTypeTonight = c.SameTypeTonight, SameFinishTonight = c.SameFinishTonight, MetTonight = c.MetTonight, WrestledTonight = c.WrestledTonight, SpecialsTonight = c.SpecialsTonight,
            RecentNoWinner = c.RecentNoWinner ?? p.RecentNoWinner, FightsOn = p.Scene is PostScene.PullApart or PostScene.LoserAttacks or PostScene.WinnerAttacks
        };
        bk = engine.AddFeud(bk, c.FeudTonight);
        return Opener(p, c) is { } pm ? bk with { BeatenDown = MatchEngine.BeatenDown(bk, pm) } : bk;
    }

    /// <summary>What the winners' team finisher adds, when it suits them.</summary>
    double TeamFinish(IReadOnlyList<IReadOnlyList<Worker>> sides) => Cfg.Partners is { } rules && world.TeamOf(sides[0]) is { } team ? rules.Finisher(team.Style, sides[0]) : 0;

    /// <summary>Everyone who might refuse to lose, most likely first.</summary>
    public List<JobRisk> Risks(MatchPlan p, MatchContext c)
    {
        var bk = Build(p, c);
        return engine.JobRisks(bk, world.TopOver[c.Home ?? Home(bk.Everyone)]).OrderByDescending(r => r.Chance).ToList();
    }

    /// <summary>The first person who refuses to lose, or null when everyone goes along with it.</summary>
    public Objection? WhoObjects(MatchPlan p, MatchContext c)
    {
        var bk = Build(p, c);
        double top = world.TopOver[c.Home ?? Home(bk.Everyone)];
        var no = engine.Backstage(bk, top, c.NightLuck ?? c.Luck, p.Insist).Refusals;
        return no.Count == 0 ? null : Object(bk, no[0], top);
    }

    public MatchOutcome Run(MatchPlan p, MatchContext c)
    {
        var bk = Build(p, c);
        var screen = p.Sides.Select(s => (IReadOnlyList<Worker>)People(s)).ToList();
        string home = c.Home ?? Home(screen.SelectMany(s => s));
        double top = world.TopOver[home];
        var luck = c.Luck;
        var notes = new List<string>();
        if (c.Personalities)
        {
            var night = engine.Backstage(bk, top, c.NightLuck ?? luck, p.Insist);
            if (c.OnAir && night.Refusals.Count > 0) night = engine.Backstage(bk, top, c.NightLuck ?? luck, true);
            if (night.Refusals.Count > 0) return new() { Objection = Object(bk, night.Refusals[0], top) };
            notes.AddRange(night.Notes);
            bk = bk with { Effort = night.Effort, BotchFactor = night.BotchFactor };
            if (night.OffScript is { } rebel)
                {
                bk = bk with { Sides = bk.Sides.OrderByDescending(s => s.Contains(rebel)).ToList(), Finish = Finish.Clean, OffScript = true, Interferers = [], InterferenceLogic = 0 };
                bk = bk with { TeamFinish = TeamFinish(bk.Sides) };
            }
        }
        var backstage = notes.ToList();
        var work = engine.Work(bk, top, luck, c.Personalities);
        bk = MatchEngine.With(bk, work);
        if (c.AttackedTonight is { Count: > 0 } attacked) bk = engine.StartHurt(bk, attacked);
        var rows = backstage.ToList();
        backstage.AddRange(work.Rates.Where(r => r.Conflict).Select(r => $"{r.Worker.Name} had angry words with management afterwards."));
        var start = c.Crowd ?? engine.OpeningCrowd(top, home, c.ShowImportance, luck);
        var crowd = start;
        SegmentCard? before = null;
        (PreMatch, PreResult)? openerDone = null;
        if (Opener(p, c) is { } opener)
        {
            var pre = engine.Before(bk, opener, crowd, luck);
            before = OpenerCard(bk, opener, pre, crowd, screen);
            bk = engine.Carry(bk, opener, pre);
            crowd = pre.CrowdAfter;
            openerDone = (opener, pre);
        }
        var res = engine.Evaluate(bk, crowd, luck);
        // The four strongest reasons each way, plus effort whenever it mattered, because the booker chose it.
        var (allGood, allBad) = res.Reasons(50);
        List<Factor> Pick(List<Factor> all) => all.Where(f => Math.Abs(f.Effect) >= 1.5 || f.Key is "effort" or "comedy" or "squash" or "letdown").Where((f, i) => i < 4 || f.Key is "effort" or "comedy" or "squash" or "letdown").Take(6).ToList();
        var (good, bad) = (Pick(allGood), Pick(allBad));
        var fits = bk.Everyone.Zip(res.SpecialtyPoints, (w, x) => new FitLine(w.Name, Math.Abs(x) < 1 ? "Neutral" : MatchWords.Signed(x), x >= 1, x <= -1)).ToList();
        var shape = Style(p).Sides;
        string kind = shape is [1, 1] ? MatchWords.Kind(p.MatchType) : $"{p.MatchType}, {string.Join(" vs ", shape)}";
        var after = engine.After(bk, res, crowd);
        var title = c.Belt is { } belt ? Titles.Judge(c.TitleRules, belt, bk, res.Actual.Final, c.Date, p.TitleOnDq, c.TitleSpot) : null;
        // What the belt does for a champion comes on top of what the match did.
        if (title is { Lift.Count: > 0 }) after = after.ToDictionary(x => x.Key, x => title.Lift.TryGetValue(x.Key, out double up) ? x.Value with { OverChange = x.Value.OverChange + up } : x.Value);
        var (aftermath, scene) = Aftermath(p, c, bk, res, luck);
        var facts = new MatchFacts { Booking = bk, Result = res, Crowd = crowd, After = after, Opener = openerDone, Scene = scene, Backstage = rows, Title = title, Seed = c.Seed };
        var (crowdLines, crowdStory) = _report.CrowdReport(facts);
        var card = new ResultCard(_words.Headline(bk), $"{kind}, {MatchWords.Mins(p.Minutes)}, {MatchWords.EffortName(p.Effort, p.Light)}, {home} crowd", $"{res.Actual.Final:F0}", res.Actual.Wq, res.Actual.Cr, res.Actual.Be,
            good.Select(f => MatchWords.Line(f.Tag, f.Effect)).ToList(), bad.Select(f => MatchWords.Line(f.Tag, f.Effect)).ToList(), "",
            $"Suited to this match ({MatchWords.Join(Cfg.MatchTypes[p.MatchType].KeyRatings.DefaultIfEmpty("all-round").Select(x => x.ToLowerInvariant()).ToList())})", fits, before, aftermath, [])
        {
            Recap = _report.Recap(facts), CrowdLines = crowdLines, CrowdStory = crowdStory, Impact = _report.Impact(facts, screen.SelectMany(s => s).Select(w => w.Id)), Agent = _report.Notes(facts),
            Belt = title == null ? null : _report.Belt(title, bk)
        };
        return new()
        {
            Booking = bk, Result = res, Opener = openerDone, Scene = scene, CrowdBefore = start, CrowdAfter = scene?.Item2.CrowdAfter ?? res.CrowdAfter, After = after, Backstage = backstage, Card = card, Title = title
        };
    }

    Objection Object(Booking bk, Worker w, double top)
    {
        var risk = engine.JobRisks(bk, top).First(r => r.Worker.Id == w.Id);
        return new(w, $"{w.Name} refuses to lose to {_words.SideName(bk.Winners)}", risk.Why == "" ? "It was just one of those nights." : $"{w.Name} {risk.Why}.", $"Let {_words.SideName(bk.Sides.First(s => s.Contains(w)))} win instead");
    }

    SegmentCard OpenerCard(Booking bk, PreMatch pm, PreResult r, Crowd crowd, List<IReadOnlyList<Worker>> screen)
    {
        var effects = MatchWords.Effects(r.FeudHeat, r.FeudA, r.FeudB, crowd, r.CrowdAfter, r.Momentum);
        var hurt = MatchEngine.BeatenDown(bk, pm);
        if (hurt.Count > 0) effects.Add($"{_words.SideName(hurt)} {(hurt.Count > 1 ? "start" : "starts")} the match hurt");
        string over = r.RanOver == null ? "" : $" {r.RanOver.Name} went {MatchWords.Mins(r.MinutesOver)} over the time limit.";
        return new SegmentCard(_words.OpenerStory(bk, pm, screen) + over, $"{r.Rating:F0}", MatchWords.TopReasons(r.Reasons), effects);
    }

    (SegmentCard?, (PostMatch, PostResult)?) Aftermath(MatchPlan p, MatchContext c, Booking bk, MatchResult res, Luck luck)
    {
        if (p.Scene == PostScene.None) return (null, null);
        // If the plan fell apart, there is no planned scene afterwards.
        if (bk.OffScript) return (new SegmentCard("The planned scene was scrapped, because the match did not end the way it was booked.", "–", [], []), null);
        // A new winner, or someone who can't make it, can leave a scene without the people it needs. The match still counts, so only the scene goes.
        var screen = p.Sides.Select((s, i) => new SideOnScreen(People(s), s.Count, "")).ToList();
        if (_words.Scenes(screen, p.Winner, p.Decided, p.HasInterference ? p.Interference : null, People(p.Interferers)).FirstOrDefault(x => x.Value == p.Scene)?.Label is not { } label)
            return (new SegmentCard("The planned scene was scrapped, because it no longer fitted the way the match ended.", "–", [], []), null);
        var pm = new PostMatch
        {
            Scene = p.Scene, Response = MatchEngine.IsAttack(p.Scene) ? p.Response : PostResponse.Nobody, Minutes = Math.Round(p.SceneMinutes),
            RunIns = People(p.RunIns).Select(c.Tonight).ToList(), Savers = People(p.Savers).Select(c.Tonight).ToList()
        };
        var (lead, other) = MatchEngine.Cast(bk, pm);
        if (lead.Count == 0 || other.Count == 0) return (new SegmentCard("The planned scene was scrapped, because it no longer fitted the way the match ended.", "–", [], []), null);
        double link = pm.Savers.Count > 0 ? world.Sense(pm.Savers, other, pm.Response == PostResponse.FakeSave ? other : lead, Cfg)
            : pm.Scene == PostScene.RunInAttacksWinner ? world.Sense(pm.RunIns, MatchEngine.MainLosers(bk), bk.Winners, Cfg)
            : pm.Scene == PostScene.RunInAttacksLoser ? world.Sense(pm.RunIns, bk.Winners, MatchEngine.MainLosers(bk), Cfg)
            : pm.Scene == PostScene.RunInJoins ? world.Link(pm.RunIns, bk.Winners, Cfg) : 0;
        pm = pm with { Logic = link, RealTeam = world.TeamName(lead.Concat(other).ToList()) != null };
        var r = engine.After(bk, pm, res.CrowdAfter, luck);
        var effects = MatchWords.Effects(r.FeudHeat, r.FeudA, r.FeudB, res.CrowdAfter, r.CrowdAfter, r.Momentum);
        foreach (var w in other) if (r.InjuryWeeks.TryGetValue(w.Id, out int weeks)) effects.Add($"{w.Name} was hurt and would miss {weeks} {(weeks == 1 ? "week" : "weeks")}");
        return (new SegmentCard(_words.SceneStory(pm, lead, other, label), $"{r.Rating:F0}", MatchWords.TopReasons(r.Reasons), effects), (pm, r));
    }
}
