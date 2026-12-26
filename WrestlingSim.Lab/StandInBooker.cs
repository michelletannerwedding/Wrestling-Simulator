using WrestlingSim.Data;
using WrestlingSim.Engine;

namespace WrestlingSim.Lab;

/// <summary>A simple booker for testing. Its cards rise to the main event. It is not the game's real computer booker.</summary>
sealed class StandInBooker(World world, MatchEngine engine)
{
    static readonly Instruction[] Orders = Enum.GetValues<Instruction>().Where(i => i != Instruction.None).ToArray();

    public List<Booking> Card(string promotion, Random rng, int count = 8)
    {
        var ranked = world.Rosters[promotion].OrderByDescending(w => w.Over).ToList();
        var rank = ranked.Select((w, i) => (w.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var used = new HashSet<int>();
        var card = new List<Booking>();
        double top = world.TopOver[promotion];
        for (int i = count - 1; i >= 0; i--)          // the main event is booked first
        {
            double slot = engine.SlotExpectation(i, count), want = ranked.Count * (1 - slot) * 0.95;
            var free = ranked.Where(w => !used.Contains(w.Id)).Select(w => (w, d: Math.Abs(rank[w.Id] - want) + rng.NextDouble() * 8)).OrderBy(x => x.d).Select(x => x.w).ToList();
            if (free.Count < 2) break;
            Worker a = free[0], b = free[1];
            var foe = free.Skip(1).Take(7).FirstOrDefault(w => w.Disposition != a.Disposition && w.Disposition != "Tweener" && a.Disposition != "Tweener");
            if (foe != null && rng.NextDouble() < 0.85) b = foe;
            used.Add(a.Id); used.Add(b.Id);
            bool main = i == count - 1, feud = rng.NextDouble() < (i >= count - 3 ? 0.75 : 0.35);
            if (rng.NextDouble() < 0.35) (a, b) = (b, a);
            if (a.Over < b.Over && rng.NextDouble() < 0.6) (a, b) = (b, a);
            var stage = !feud ? FeudStage.None : rng.NextDouble() < 0.3 ? FeudStage.Blowoff : FeudStage.Build;
            string type = rng.NextDouble() < 0.6 ? engine.Config.MatchTypes.Where(t => t.Value.Core).Select(t => t.Key).MaxBy(t => engine.Contribution(a, t) + engine.Contribution(b, t))! : "Standard";
            Finish[] endings = [Finish.Clean, Finish.Clean, Finish.Cheating, Finish.Interference, Finish.Disqualification];
            Purpose[] goals = [Purpose.Showcase, Purpose.WarmUp, Purpose.None];
            var bk = new Booking
            {
                Sides = [[a], [b]], MatchType = type, Minutes = Math.Round(main ? 14 + rng.NextDouble() * 10 : 6 + rng.NextDouble() * 8), Slot = slot, MainEvent = main,
                TitleMatch = main && rng.NextDouble() < 0.6, FeudHeat = feud ? 30 + rng.NextDouble() * 60 : 0, FeudStage = stage,
                Finish = stage == FeudStage.Build ? endings[rng.Next(endings.Length)] : Finish.Clean, Advance = feud && rng.NextDouble() < 0.67 ? 1 : 0,
                Purpose = stage switch { FeudStage.Build => Purpose.BuildFeud, FeudStage.Blowoff => Purpose.EndFeud, _ => goals[rng.Next(goals.Length)] }
            };
            var best = Orders.OrderByDescending(o => engine.InstructionFit(bk with { Instruction = o }, top)).Take(3).ToList();
            card.Add(bk with { Instruction = best[rng.Next(best.Count)] });
        }
        card.Reverse();
        return card;
    }

    public List<(Booking Booking, MatchResult Result)> Run(string promotion, List<Booking> card, string save, string show)
    {
        var cfg = engine.Config;
        var crowd = engine.OpeningCrowd(world.TopOver[promotion], promotion);
        var done = new List<(Booking, MatchResult)>();
        for (int i = 0; i < card.Count; i++)
        {
            var bk = card[i];
            bk = bk with
            {
                Chemistry = world.OpponentChemistry(bk.Sides, cfg, save), SameTypeTonight = card.Take(i).Count(x => x.MatchType == bk.MatchType),
                SameFinishTonight = bk.Finish == Finish.Clean ? 0 : card.Take(i).Count(x => x.Finish == bk.Finish)
            };
            var r = engine.Evaluate(bk, crowd, new Luck(save, show, $"{i + 1}", cfg.RulesVersion));
            done.Add((bk, r));
            crowd = r.CrowdAfter;
            if (i % 2 == 1) crowd = engine.QuietSegment(crowd, 8);
        }
        return done;
    }
}
