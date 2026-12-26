using WrestlingSim.Engine;

namespace WrestlingSim.Shows;

/// <summary>One thing the crowd watched. Scenes are talking, brawls and run-ins; everything else is a match. A scene that stands on its own on the card counts for more than one attached to a match.</summary>
public sealed record Watched(string Title, double Rating, double Minutes, bool IsScene, bool StandsAlone = false);

/// <summary>How the main event measured up to what the crowd hoped for.</summary>
public sealed record MainEventVerdict(double Expected, double Delivered, double Penalty, string Word, string Why);

public sealed record ShowScore(double Rating, double MainPart, double CardPart, double Empty, double Talk, double Repeats, MainEventVerdict Main);

/// <summary>
/// Turns a night into one rating: the main event, plus everything else weighted by its place and airtime, minus points for empty time, too much talking, overused people and a main event that let the crowd down.
/// </summary>
public static class ShowRating
{
    public static MainEventVerdict Judge(MainEventRules m, Booking bk, MatchResult res)
    {
        double interest = res.Detail.Interest;     // the names, how they match up and the heat of their feud
        double expected = Math.Min(95, m.ExpectBase + m.ExpectInterest * interest + (bk.TitleMatch ? m.ExpectTitle * bk.TitlePrestige : 0) + m.ExpectImportance * bk.ShowImportance);
        var a = res.Actual;
        double delivered = m.Quality * a.Wq + m.Crowd * a.Cr + m.Ending * a.Be, short_ = expected - delivered;
        double penalty = Math.Clamp(m.MissRate * (short_ - m.Allowance), 0, m.MissMax);
        string word = short_ <= -m.Exceeds ? "Better than expected" : penalty < 0.5 ? "Met expectations" : penalty < m.MissMax / 2 ? "Fell a little short" : "A disappointment";
        var (part, _) = new[] { ("The wrestling", a.Wq), ("The crowd's reaction", a.Cr), ("The booking", a.Be) }.OrderBy(x => penalty >= 0.5 ? x.Item2 : -x.Item2).First();
        string hopes = expected >= 80 ? "something special" : expected >= 68 ? "a strong main event" : "a decent main event";
        string why = penalty >= 0.5 ? $"The crowd hoped for {hopes} and didn't get it. {part} was the weakest part." : $"The crowd hoped for {hopes} and got it. {part} was the strongest part.";
        return new(expected, delivered, penalty, word, why);
    }

    /// <summary>What unbooked time costs. The first part is free.</summary>
    public static double EmptyCost(ShowConfig cfg, double available, double emptyMinutes) => available <= 0 ? 0 : Math.Max(0, emptyMinutes / available - cfg.Rating.EmptyFree) * cfg.Rating.EmptyRate;

    /// <param name="order">Everything on the show in order, except the main event itself.</param>
    /// <param name="emptyMinutes">Time with nothing on, whether it was never booked or was lost to an injury.</param>
    /// <param name="appearances">How many segments each person was in.</param>
    public static ShowScore Rate(ShowConfig cfg, IReadOnlyList<Watched> order, double mainRating, double mainMinutes, MainEventVerdict main, double available, double emptyMinutes, IEnumerable<int> appearances)
    {
        var r = cfg.Rating;
        double Airtime(double min) => Math.Sqrt(Math.Min(min, r.AirtimeCap) / r.AirtimeBase) * Math.Min(1, min / r.AirtimeShort);
        var parts = order.Select((x, i) => (x, Weight: (r.FirstPlace + (r.LastPlace - r.FirstPlace) * i / Math.Max(1, order.Count - 1)) * Airtime(x.Minutes) * (!x.IsScene ? 1 : x.StandsAlone ? r.SegmentWeight : r.SceneWeight))).ToList();
        double matches = parts.Where(p => !p.x.IsScene).Sum(p => p.Weight), scenes = parts.Where(p => p.x.IsScene).Sum(p => p.Weight);
        // Scenes can never outweigh the wrestling, however many there are.
        double scale = scenes == 0 ? 1 : Math.Min(1, r.SceneShare / (1 - r.SceneShare) * Math.Max(matches, 0.5) / scenes), total = matches + scale * scenes;
        double rest = total == 0 ? mainRating : parts.Sum(p => p.Weight * (p.x.IsScene ? scale : 1) * p.x.Rating) / total;
        double empty = EmptyCost(cfg, available, emptyMinutes);
        double talked = order.Where(x => x.IsScene).Sum(x => x.Minutes), all = order.Sum(x => x.Minutes) + mainMinutes;
        double talk = Math.Clamp((talked / Math.Max(1, all) - r.TalkFree) * r.TalkRate, 0, r.TalkMax);
        double repeats = Math.Min(r.RepeatMax, r.RepeatRate * appearances.Sum(n => Math.Max(0, n - r.RepeatFree)));
        double score = r.MainEvent * mainRating + (1 - r.MainEvent) * rest - empty - talk - repeats - main.Penalty;
        return new(Math.Clamp(score, 0, 100), mainRating, rest, empty, talk, repeats, main);
    }

    public static string Word(double rating) => rating switch { >= 85 => "One for the ages", >= 77 => "An excellent show", >= 69 => "A very good show", >= 61 => "A good show", >= 52 => "A decent show", >= 42 => "A poor show", _ => "A bad night" };
}
