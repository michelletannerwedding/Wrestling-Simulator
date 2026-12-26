namespace WrestlingSim.Shows;

public sealed record ReasonLine(string Text, string Points);
/// <summary>What the match cost one wrestler.</summary>
public sealed record TollLine(string Name, string Cost);
public sealed record FitLine(string Name, string Points, bool IsGood, bool IsBad);

/// <summary>A scene before or after the match: what happened, how it rated and what it changed.</summary>
public sealed record SegmentCard(string Story, string Rating, IReadOnlyList<ReasonLine> Reasons, IReadOnlyList<string> Effects);

/// <summary>One measure of the crowd, in a word and a sentence. Heat, tiredness, mood and reaction are different things.</summary>
public sealed record CrowdLine(string Label, string Word, string Detail);

/// <summary>What the match changed for one wrestler. The words are for reading, and Exact keeps the numbers behind them.</summary>
public sealed record ImpactCard(string Name, IReadOnlyList<ImpactLine> Lines, string Why, string Exact)
{
    public bool HasWhy => Why != "";
}
public sealed record ImpactLine(string Label, string Text, bool IsGood = false, bool IsBad = false);

public enum NoteKind { OffScript, Injury, Refusal, Trouble, Conflict, AboveAndBeyond, Unwilling, Coasted, PushedTooHard, Mismatch, Exhausted, CameInTired, Chemistry, NoChemistry, Suited, Unsuited, Microphone, Struggled, Overexposed, RanLong, Botch, Better, Worse, Finish, TooLong, TooShort, Purpose, Effort, Nothing, SeenBefore, Partners, NotPartners }
/// <summary>One thing the road agent noticed, always taken from a real result.</summary>
public sealed record AgentNote(NoteKind Kind, IReadOnlyList<string> Names, string Text);

/// <summary>What a match did to the belt that was on the line.</summary>
public sealed record BeltCard(string Title, string Story, string Image, IReadOnlyList<ReasonLine> Reasons);

/// <summary>Everything the player sees about one finished interview or angle.</summary>
public sealed record AngleCard(string Headline, string Setting, string Rating, string Story, IReadOnlyList<ReasonLine> Helped, IReadOnlyList<ReasonLine> Hurt, IReadOnlyList<CrowdLine> CrowdLines, string CrowdStory,
    IReadOnlyList<string> Changes, IReadOnlyList<ImpactCard> Impact, IReadOnlyList<AgentNote> Agent)
{
    public bool HasChanges => Changes.Count > 0;
    public bool HasAgent => Agent.Count > 0;
    public bool NothingHurt => Hurt.Count == 0;
    public bool NothingHelped => Helped.Count == 0;
}

/// <summary>Everything the player sees about one finished match.</summary>
public sealed record ResultCard(string Headline, string Setting, string Final, double Wrestling, double Crowd, double Booking,
    IReadOnlyList<ReasonLine> Helped, IReadOnlyList<ReasonLine> Hurt, string Events, string FitTitle, IReadOnlyList<FitLine> Fits, SegmentCard? Pre, SegmentCard? Post, IReadOnlyList<TollLine> Toll)
{
    /// <summary>How the match ended, in a few plain sentences. Fans saw all of it, so critics may use it later.</summary>
    public string Recap { get; init; } = "";
    public IReadOnlyList<CrowdLine> CrowdLines { get; init; } = [];
    public string CrowdStory { get; init; } = "";
    public BeltCard? Belt { get; init; }
    public bool HasBelt => Belt != null;
    public IReadOnlyList<ImpactCard> Impact { get; init; } = [];
    public IReadOnlyList<AgentNote> Agent { get; init; } = [];
    /// <summary>The rating in stars. Worked out when it is shown, so older results have it too.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string Stars => double.TryParse(Final, System.Globalization.CultureInfo.InvariantCulture, out double x) ? MatchWords.Stars(x) : "";
    public bool HasRecap => Recap != "";
    public bool HasCrowd => CrowdLines.Count > 0;
    public bool HasImpact => Impact.Count > 0;
    public bool HasAgent => Agent.Count > 0;
    // Shows saved by version 0.8 have these two instead of Impact and Agent.
    public bool HasToll => Toll.Count > 0;
    public bool HasFits => Fits.Count > 0;
    public bool HasEvents => Events != "";
    public bool HasPre => Pre != null;
    public bool HasPost => Post != null;
    public bool NothingHurt => Hurt.Count == 0;
    public bool NothingHelped => Helped.Count == 0;
}
