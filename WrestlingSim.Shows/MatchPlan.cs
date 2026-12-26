using WrestlingSim.Engine;

namespace WrestlingSim.Shows;

/// <summary>What the interference does. DoubleOut throws everyone out.</summary>
public enum InterferenceKind { Helps, CausesDq, Backfires, DoubleOut }

/// <summary>
/// Everything the booker chose for one match, and nothing about how it went. Wrestlers are kept by id, so a saved plan survives a change of name. Zero marks an empty place.
/// </summary>
public sealed record MatchPlan
{
    public string Style { get; init; } = "";
    public string MatchType { get; init; } = "Standard";
    public double Minutes { get; init; } = 12;
    public List<List<int>> Sides { get; init; } = [];
    public int Winner { get; init; }
    public Finish Finish { get; init; }
    public InterferenceKind Interference { get; init; }
    public List<int> Interferers { get; init; } = [];
    public Purpose Purpose { get; init; }
    public Instruction Instruction { get; init; }
    /// <summary>Recent matches between them, on earlier shows, that ended without a winner. The booker says so until the game keeps a history of its own.</summary>
    public int RecentNoWinner { get; init; }

    public EffortLevel Effort { get; init; } = EffortLevel.Normal;
    public LightKind Light { get; init; }
    /// <summary>0 for no title, 1 for the top title.</summary>
    public double TitlePrestige { get; init; }
    /// <summary>The belt that is on the line, in a longer game. Null when there isn't one.</summary>
    public int? TitleId { get; init; }
    /// <summary>The belt can change hands on a disqualification, in this match only.</summary>
    public bool TitleOnDq { get; init; }
    public double FeudHeat { get; init; }
    public FeudStage FeudStage { get; init; }

    public PreScene Opener { get; init; }
    public int OpenerSide { get; init; }
    public double OpenerMinutes { get; init; } = 3;
    public List<int> Guests { get; init; } = [];

    public PostScene Scene { get; init; }
    public PostResponse Response { get; init; }
    public double SceneMinutes { get; init; } = 2;
    public List<int> RunIns { get; init; } = [];
    public List<int> Savers { get; init; } = [];

    /// <summary>The booker ordered someone to lose after they refused.</summary>
    public bool Insist { get; init; }

    public bool HasInterference => Finish == Finish.Interference;
    /// <summary>Somebody wins. A draw, a no contest and a double disqualification leave nobody the winner.</summary>
    public bool Decided => Finish is not (Finish.Draw or Finish.NoContest) && !(HasInterference && Interference == InterferenceKind.DoubleOut);
    public double TotalMinutes => Minutes + (Opener == PreScene.None ? 0 : OpenerMinutes) + (Scene == PostScene.None ? 0 : SceneMinutes);

    /// <summary>What is still missing, or null when the match can take place.</summary>
    public string? Missing()
    {
        int open = Sides.Sum(s => s.Count(id => id == 0));
        bool None(List<int> x) => x.All(id => id == 0);
        return Sides.Count < 2 || open > 0 ? open == 1 ? "1 wrestler still to pick" : $"{open} wrestlers still to pick"
            : MatchEngine.NeedsGuest(Opener) && None(Guests) ? "Nobody picked to come out before the match"
            : HasInterference && None(Interferers) ? "Nobody picked to interfere"
            : MatchEngine.NeedsRunIn(Scene) && None(RunIns) ? "Nobody picked to come out after the match"
            : MatchEngine.NeedsSaver(Scene, Response) && None(Savers) ? "Nobody picked to make the save" : null;
    }

    /// <summary>Everyone involved in any way.</summary>
    public IEnumerable<int> Everyone => Sides.SelectMany(s => s).Concat(Guests).Concat(Interferers).Concat(RunIns).Concat(Savers).Where(id => id != 0).Distinct();
    public IEnumerable<int> Wrestlers => Sides.SelectMany(s => s).Where(id => id != 0);
}
