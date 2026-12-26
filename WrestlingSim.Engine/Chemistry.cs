namespace WrestlingSim.Engine;

/// <summary>Hidden chemistry between two wrestlers, and what the booker believes about it.</summary>
public static class Chemistry
{
    static double Similarity(Worker a, Worker b)
    {
        double[] x = [a.Brawling, a.Technical, a.Speed, a.Stiffness], y = [b.Brawling, b.Technical, b.Speed, b.Stiffness];
        double n = Math.Sqrt(x.Sum(v => v * v) * y.Sum(v => v * v));
        return n > 0 ? x.Zip(y, (p, q) => p * q).Sum() / n : 0;
    }

    public static double Prior(Worker a, Worker b, EngineConfig cfg, string? relationship = null, bool partners = false, int meetings = 0)
    {
        var c = cfg.Chemistry;
        double synergy = Calc.Clamp(1 - Math.Pow((Similarity(a, b) - c.SynergyPeak) / c.SynergyWidth, 2), -1, 1);
        double relation = relationship switch { "Blood Relative" => c.Blood, "Loyalty" => c.Loyalty, _ => 0 };
        double history = partners ? c.HistoryCap : Math.Min(c.HistoryCap, c.HistoryPerMatch * meetings);
        return c.SynergyWeight * synergy + c.RelationshipWeight * relation + c.HistoryWeight * history;
    }

    public static double TrueValue(Worker a, Worker b, EngineConfig cfg, string saveSeed, string? relationship = null, bool partners = false, int meetings = 0)
    {
        double z = new Luck(saveSeed, "pair", $"{Math.Min(a.Id, b.Id)}-{Math.Max(a.Id, b.Id)}", "chem").Normal("hidden", 2.85);
        return Calc.Clamp(Prior(a, b, cfg, relationship, partners, meetings) + cfg.Chemistry.HiddenSd * z, -1, 1);
    }

    /// <summary>The booker senses the chemistry with some error and gets surer with every match.</summary>
    public static (double Mean, double Sd) UpdateBelief(double mean, double sd, double truth, EngineConfig cfg, Luck luck)
    {
        double s = cfg.Chemistry.SenseSd, seen = truth + s * luck.Normal("sense", 2.5);
        double p0 = 1 / (sd * sd), p1 = 1 / (s * s);
        return ((mean * p0 + seen * p1) / (p0 + p1), 1 / Math.Sqrt(p0 + p1));
    }

    /// <summary>
    /// What the staff thinks of two partners after seeing them this often. It is worked out again each time, so nothing about the truth has to be saved. They get surer with every match, but never completely: a part of their judgment stays wrong for good.
    /// </summary>
    public static Impression? Impress(int a, int b, double truth, int looks, EngineConfig cfg, string saveSeed)
    {
        if (looks <= 0 || cfg.Partners is not { } p) return null;
        string pair = $"{Math.Min(a, b)}-{Math.Max(a, b)}";
        double seems = truth + p.Unsure * new Luck(saveSeed, "staff", pair, "chem").Normal("blind", 2.5);
        var (mean, sd) = (0.0, cfg.Chemistry.HiddenSd);
        for (int i = 0; i < Math.Min(looks, 40); i++) (mean, sd) = UpdateBelief(mean, sd, seems, cfg, new Luck(saveSeed, "staff", pair, $"look{i}"));
        return new(mean, Math.Sqrt(sd * sd + p.Unsure * p.Unsure), looks);
    }

    public static string Verdict(double mean, double sd)
    {
        string word = mean > 0.25 ? "seem to click" : mean > 0.05 ? "work well enough together" : mean > -0.15 ? "show nothing special together" : "do not seem to click";
        return $"{word} ({(sd > 0.30 ? "low" : sd > 0.17 ? "moderate" : "high")} confidence)";
    }
}

/// <summary>The staff's opinion of the chemistry between two partners.</summary>
/// <param name="Unsure">How far off they can easily be.</param>
/// <param name="Looks">How many matches it is based on.</param>
public sealed record Impression(double Mean, double Unsure, int Looks)
{
    public string Confidence => Unsure > .24 ? "low" : Unsure > .185 ? "moderate" : "high";
    public string Words => Mean > .25 ? "They seem to click" : Mean > .08 ? "They seem to work well together" : Mean >= -.08 ? "They show nothing special together" : Mean >= -.25 ? "They don't quite fit together" : "They don't seem to click";
}
