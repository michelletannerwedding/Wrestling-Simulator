namespace WrestlingSim.Shows;

public sealed record SegmentReport
{
    public required string Key { get; init; }
    public required int Number { get; init; }
    public required string Title { get; init; }
    /// <summary>Minutes into the show, without commercials.</summary>
    public double Start { get; init; }
    public double Minutes { get; init; }
    public bool MainEvent { get; init; }
    public ResultCard? Card { get; init; }
    /// <summary>The result of an interview or angle. Exactly one of the two is set for a segment that happened.</summary>
    public AngleCard? Angle { get; init; }
    /// <summary>Why it never happened, or null when it did.</summary>
    public string? Canceled { get; init; }
}

/// <summary>One line of the show rating sum. The points of the bold lines add up to the final rating.</summary>
public sealed record SumLine(string Label, string Detail, string Points, bool IsMain = false, bool IsTotal = false);

/// <summary>The crowd after one segment, for the picture of the whole night.</summary>
public sealed record CrowdPoint(string Number, string Title, double Heat, string HeatWord, string Energy);

public sealed record Award(string Label, string Title, string Score);

/// <summary>The finished show as the player reads it. Saved with the game, so an old show can always be opened again.</summary>
public sealed record ShowReport
{
    public required string Show { get; init; }
    public required string When { get; init; }
    public required double Rating { get; init; }
    public required string Verdict { get; init; }
    public double Used { get; init; }
    public double Available { get; init; }
    /// <summary>"Met expectations" and so on, with a sentence that explains it.</summary>
    public string MainEvent { get; init; } = "";
    public string MainEventWhy { get; init; } = "";
    /// <summary>The rating as a sum: main event, the rest of the card, penalties and the total.</summary>
    public IReadOnlyList<SumLine> Sum { get; init; } = [];
    /// <summary>How excited the crowd was when the doors opened.</summary>
    public string Crowd { get; init; } = "";
    /// <summary>The shorter list that version 0.8 saved instead of Sum.</summary>
    public IReadOnlyList<ReasonLine> Parts { get; init; } = [];
    /// <summary>How the crowd felt through the night, segment by segment.</summary>
    public IReadOnlyList<CrowdPoint> Pulse { get; init; } = [];
    /// <summary>Feuds that heated up or cooled down tonight.</summary>
    public IReadOnlyList<string> Stories { get; init; } = [];
    /// <summary>What happened to every belt that was on the line.</summary>
    public IReadOnlyList<string> Titles { get; init; } = [];
    public IReadOnlyList<Award> Awards { get; init; } = [];
    public IReadOnlyList<string> Injuries { get; init; } = [];
    public IReadOnlyList<string> Agent { get; init; } = [];
    public IReadOnlyList<SegmentReport> Segments { get; init; } = [];
}
