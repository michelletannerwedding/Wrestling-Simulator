namespace WrestlingSim.Engine;

/// <summary>Someone who has been asked to lose, how likely they are to say no, and why.</summary>
public sealed record JobRisk(Worker Worker, double Chance, string Why);

/// <summary>What happened behind the scenes before the match.</summary>
public sealed record BackstageNight(IReadOnlyList<Worker> Refusals, Worker? OffScript, IReadOnlyList<Effort> Effort, double BotchFactor, IReadOnlyList<string> Notes);

public sealed partial class MatchEngine
{
    /// <summary>
    /// How likely each losing wrestler is to refuse. Low Attitude or creative control causes it, a winner who is less popular or lower on the card makes it worse, so does losing to an enemy,
    /// and losing to a friend or an ending that protects them makes it better.
    /// </summary>
    public IReadOnlyList<JobRisk> JobRisks(Booking bk, double topOver)
    {
        var b = cfg.Backstage;
        if (!bk.HasWinner) return [];
        double winner = bk.Winners.Max(w => Popularity(w, topOver)), soften = b.Soften[Key(bk.Finish)] * (bk.TitleMatch ? b.Title : 1) * (bk.Sides.Count > 2 ? b.Multi : 1);
        var rungs = bk.Winners.Where(w => w.Rung != null).Select(w => w.Rung!.Value).ToList();
        var risks = new List<JobRisk>();
        foreach (var side in bk.Sides.Skip(1))
        foreach (var w in side)
        {
            double gap = (Popularity(w, topOver) - winner) / 100, above = w.Rung is { } r && rungs.Count > 0 ? rungs.Min() - r : 0;
            double step = gap + b.Rung * above, ego = Math.Max(0.03, b.EgoBase + b.EgoGap * step);
            double attitude = Calc.Clamp((100 - w.Attitude) / 100 * ego * b.AttitudeWeight, 0, 0.95);
            double control = w.CreativeControl ? Calc.Clamp(b.ControlBase + b.ControlGap * step, 0, b.ControlMax) : 0;
            var bonds = bk.Winners.Select(x => bk.BondOf(w, x)).ToList();
            bool enemy = bonds.Contains(Bond.Enemies), friend = !enemy && bonds.Any(x => x != Bond.None);
            double p = Calc.Clamp(((1 - (1 - attitude) * (1 - control)) * (friend ? b.Friend : 1) + (enemy ? b.Enemy : 0)) * soften * (side.Count > 1 ? b.Partner : 1) * (bk.BeatenDown.Any(x => x.Id == w.Id) ? cfg.PreMatch.Refuse : 1), 0, 0.95);
            var why = new List<string>();
            if (w.CreativeControl) why.Add("has creative control");
            if (w.Attitude < 80) why.Add("has a poor attitude");
            if (gap > 0.15) why.Add("is the bigger star");
            if (above >= 2) why.Add("is higher on the card");
            if (enemy) why.Add("can't stand the winner");
            risks.Add(new(w, p, why.Count < 3 ? string.Join(" and ", why) : $"{string.Join(", ", why.Take(why.Count - 1))} and {why[^1]}"));
        }
        return risks;
    }

    static string Key(Finish f) => f switch
    {
        Finish.Clean => "clean", Finish.Cheating => "cheating", Finish.Interference => "interference", Finish.Draw => "draw",
        Finish.Disqualification => "dq", Finish.Backfire => "backfire", _ => "no_contest"
    };

    /// <summary>Roll what happens backstage. If the booker insists, nobody can refuse, but they can sulk or go off script.</summary>
    public BackstageNight Backstage(Booking bk, double topOver, Luck luck, bool insist = false)
    {
        var b = cfg.Backstage;
        int count = bk.Everyone.Count();
        List<Worker> refusals = []; List<Effort> effort = []; List<string> notes = [];
        Worker? offScript = null;
        double botch = 1;
        foreach (var r in JobRisks(bk, topOver))
        {
            double roll = luck.Uniform($"job{r.Worker.Id}");
            if (roll < r.Chance)
            {
                if (!insist) { refusals.Add(r.Worker); continue; }
                if (offScript == null && luck.Uniform($"script{r.Worker.Id}") < b.OffScript)
                {
                    offScript = r.Worker;
                    notes.Add($"{r.Worker.Name} ignored the plan and refused to lose.");
                }
                else notes.Add($"{r.Worker.Name} did as ordered, but barely tried.");
                effort.Add(new(r.Worker, -b.ForcedPoints * 2 / count, $"{r.Worker.Name} was forced into it", "job"));
            }
            else if (roll < r.Chance * (1 + b.SulkExtra))
            {
                effort.Add(new(r.Worker, -b.SulkPoints * 2 / count, $"{r.Worker.Name} was not happy about losing", "job"));
                notes.Add($"{r.Worker.Name} agreed to lose, but was not happy about it.");
            }
        }
        foreach (var w in bk.Everyone)
        {
            if (luck.Uniform($"trouble{w.Id}") >= b.TroubleRate * Math.Pow((100 - w.Behaviour) / 100, b.TroublePower)) continue;
            double kind = luck.Uniform($"troublekind{w.Id}");
            var (points, tag, note) = kind < 0.45 ? (b.ArgumentPoints, $"{w.Name} argued with someone backstage", $"{w.Name} got into an argument backstage before the match.")
                : kind < 0.75 ? (b.LatePoints, $"{w.Name} turned up late", $"{w.Name} turned up late, with no time to plan the match.")
                : (b.ShapePoints, $"{w.Name} was in no shape to wrestle", $"{w.Name} was in no shape to wrestle tonight.");
            if (kind >= 0.75) botch = b.ShapeBotch;
            effort.Add(new(w, -points * 2 / count, tag));
            notes.Add(note);
        }
        return new(refusals, offScript, effort, botch, notes);
    }
}
