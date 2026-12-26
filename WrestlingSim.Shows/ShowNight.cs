using WrestlingSim.Data;
using WrestlingSim.Engine;

namespace WrestlingSim.Shows;

/// <summary>Everything about the night that stays the same while a card is booked and run.</summary>
public sealed class ShowNight(World world, MatchEngine engine, ShowConfig config, ShowInfo show, string seed, NightHistory? history = null)
{
    public World World => world;
    public MatchEngine Engine => engine;
    public ShowConfig Config => config;
    public ShowInfo Show => show;
    public string Seed => seed;
    /// <summary>What earlier shows left behind. Null for a show that isn't part of a longer game.</summary>
    public NightHistory? History => history;
    public MatchRunner Runner { get; } = new(world, engine);
    public AngleRunner Angles { get; } = new(world, engine);
    /// <summary>One line that names a segment, such as "Bret Hart vs Steve Austin".</summary>
    public string Title(CardSegment s) => s.Match != null ? Runner.Describe(s.Match) : Angles.Describe(s.Angle!);
    public double TopOver => world.TopOver[show.Promotion];
    string Rules => engine.Config.Dice;

    /// <summary>One roll per wrestler for the whole night, so moving or rebooking a match never changes who shows up in a mood.</summary>
    public Luck NightLuck => new(seed, show.LuckId, "night", Rules);

    /// <summary>How the crowd arrives. It depends on the size of the show, with a little luck that is fixed for this save.</summary>
    public Crowd OpeningCrowd => engine.OpeningCrowd(TopOver, show.Promotion, show.Importance, NightLuck);

    /// <summary>Where a match stands on the card: what the crowd expects there, and what it has already seen tonight.</summary>
    public MatchContext Context(ShowCard card, int index, Func<Worker, Worker>? tonight = null, Crowd? crowd = null, NightLog? log = null, IReadOnlySet<string>? canceled = null)
    {
        var matches = card.Segments.Select((s, i) => (s, i)).Where(x => x.s.Match != null).ToList();
        int place = matches.FindIndex(x => x.i == index);
        var plan = card.Segments[index].Match!;
        var belt = BeltAt(card, index);
        // A match that was called off was never seen, so it can't make a later one feel old.
        var before = matches.Take(place).Where(x => x.s.Missing == null && canceled?.Contains(x.s.Key) != true).Select(x => x.s.Match!).ToList();
        return new()
        {
            Luck = new(seed, show.LuckId, card.Segments[index].Key, Rules), NightLuck = NightLuck, Seed = seed, ShowImportance = show.Importance, Home = show.Promotion, Crowd = crowd, Tonight = tonight ?? (w => w),
            Slot = engine.SlotExpectation(place, matches.Count), MainEvent = place == matches.Count - 1,
            SameTypeTonight = before.Count(p => p.MatchType == plan.MatchType), SameFinishTonight = before.Count(p => p.Finish == plan.Finish),
            MetTonight = before.Sum(p => Met(p, plan)), WrestledTonight = plan.Wrestlers.Select(id => (double)before.Count(p => p.Wrestlers.Contains(id))).DefaultIfEmpty(0).Average(), SpecialsTonight = before.Count(p => !engine.Config.MatchTypes[p.MatchType].Core),
            FeudTonight = log?.Between(plan.Sides) ?? 0, AttackedTonight = log?.Attacked, RecentNoWinner = history?.NoWinner(plan),
            Belt = belt != null && Titles.Problem(belt, plan, world) == null ? belt : null, TitleRules = config.Titles, Date = show.Date, TitleSpot = Titles.Spot(config.Titles, place == matches.Count - 1, (place + 1) * 2 <= matches.Count, show.IsEvent)
        };
    }

    // ----- Belts -----
    /// <summary>The promotion's belts as they are before the show. Empty for a show that isn't part of a longer game.</summary>
    public IReadOnlyList<Belt> Belts => history?.Belts ?? [];

    /// <summary>The belt this match is booked for, as it will be by then when everything before it goes as booked. Null when no belt is on the line.</summary>
    public Belt? BeltAt(ShowCard card, int index)
    {
        if (card.Segments[index].Match?.TitleId is not { } id || Belts.FirstOrDefault(b => b.Id == id) is not { } belt) return null;
        foreach (var s in card.Segments.Take(index))
            if (s.Match is { } p && p.TitleId == id && s.Missing == null && Titles.Problem(belt, p, world) == null) belt = belt with { Holders = Titles.Planned(belt, p).Holders };
        return belt;
    }

    /// <summary>
    /// How much of a rematch this is, 0 to 1. The same two people count in full; one of them having been in a big tag match against the other hardly counts. When the first match had no real winner, a rematch the same night makes sense and counts for less.
    /// </summary>
    double Met(MatchPlan earlier, MatchPlan now)
    {
        static HashSet<(int, int)> Pairs(MatchPlan p) => p.Sides.SelectMany((s, i) => p.Sides.Skip(i + 1).SelectMany(o => s.SelectMany(a => o.Where(b => a != 0 && b != 0).Select(b => (Math.Min(a, b), Math.Max(a, b)))))).ToHashSet();
        var (was, will) = (Pairs(earlier), Pairs(now));
        double both = was.Intersect(will).Count();
        if (both == 0) return 0;
        bool settled = earlier.Decided && earlier.Finish != Finish.Disqualification && !(earlier.HasInterference && earlier.Interference == InterferenceKind.CausesDq);
        return Math.Min(both / was.Count, both / will.Count) * (settled ? 1 : engine.Config.Tonight?.Unsettled ?? 1);
    }

    /// <summary>There is no room left for another match, so the last one really is the main event.</summary>
    public bool IsFull(ShowCard card) => show.Minutes - card.Minutes <= config.Warnings.MainEventRoom * show.Minutes;

    /// <summary>
    /// The place a match is likely to end up in, for warnings only. While there is room for more, nobody knows yet which match will be last. So the rest of the card is guessed from the time that is left, and no match is judged as the main event.
    /// </summary>
    public (double Slot, bool MainEvent) LikelySpot(ShowCard card, int index)
    {
        int count = card.Segments.Count(s => s.Match != null), place = card.Segments.Take(index).Count(s => s.Match != null);
        if (IsFull(card)) return (engine.SlotExpectation(place, count), place == count - 1);
        int likely = (int)Math.Clamp(Math.Round(count * show.Minutes / Math.Max(1, card.Minutes)), count + 1, Math.Max(count + 1, 8));
        return (engine.SlotExpectation(place, likely), false);
    }

    public AngleContext Context(string key, Func<Worker, Worker> tonight, Crowd crowd, NightLog log) => new(new(seed, show.LuckId, key, Rules), crowd, tonight, log);

    /// <summary>Let the crowd rest during the commercials after a segment.</summary>
    public Crowd Break(Crowd c, int segments) => segments < 2 ? c : c with { Fatigue = Math.Max(0, c.Fatigue - config.BreakRest * show.Breaks / (segments - 1)) };

    // ----- The meeting before the show -----
    public sealed record Problem(CardSegment Segment, int Number, Objection Objection)
    {
        /// <summary>Cheating saves face for the loser. It is no use when the winner already cheats.</summary>
        public bool CanProtect => Segment.Match!.Finish != Finish.Cheating;
    }

    /// <summary>Everyone who won't go along with the card as it stands, at most one for each match.</summary>
    public List<Problem> Problems(ShowCard card) => card.Segments.Select((s, i) => (s, i)).Where(x => x.s.Match != null && x.s.Missing == null)
        .Select(x => (x.s, x.i, No: Runner.WhoObjects(x.s.Match!, Context(card, x.i)))).Where(x => x.No != null).Select(x => new Problem(x.s, x.i + 1, x.No!)).ToList();

    public static MatchPlan LetWin(MatchPlan p, int workerId)
    {
        p = p with { Winner = p.Sides.FindIndex(s => s.Contains(workerId)), Insist = false };
        // Someone on their own has no partner to turn on.
        return p.Scene == PostScene.WinnersSplit && p.Sides[p.Winner].Count < 2 || p.Scene == PostScene.LosersSplit && p.Sides.Where((_, i) => i != p.Winner).All(s => s.Count < 2) ? p with { Scene = PostScene.None } : p;
    }
    public static MatchPlan Protect(MatchPlan p) => p with { Finish = Finish.Cheating, Interferers = [], Scene = p.Scene is PostScene.InterfererAttacksLoser or PostScene.InterfererAttacksWinner or PostScene.InterfererCelebrates or PostScene.WinnerTurns or PostScene.LoserTurns ? PostScene.None : p.Scene };
    public static MatchPlan Order(MatchPlan p) => p with { Insist = true };
}
