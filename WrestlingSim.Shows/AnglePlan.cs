using WrestlingSim.Engine;

namespace WrestlingSim.Shows;

/// <summary>Everything the booker chose for one interview or angle. People are kept by id, and zero marks an empty place, just as in a match.</summary>
public sealed record AnglePlan
{
    public SegmentType Type { get; init; }
    public bool Backstage { get; init; }
    public double Minutes { get; init; } = 5;
    /// <summary>Who does it.</summary>
    public List<int> People { get; init; } = [];
    /// <summary>Who it is with, who it happens to, or who it is about.</summary>
    public List<int> Others { get; init; } = [];
    public PostResponse Response { get; init; }
    public List<int> Savers { get; init; } = [];
    /// <summary>A challenge for a later show instead of tonight.</summary>
    public bool ForLater { get; init; }

    /// <summary>Talking segments are interviews. Everything else is an angle.</summary>
    public SegmentKind Kind => Type is SegmentType.Interview or SegmentType.Promo or SegmentType.Confrontation or SegmentType.Challenge or SegmentType.ContractSigning ? SegmentKind.Interview : SegmentKind.Angle;
    static bool None(List<int> x) => x.All(id => id == 0);

    public string? Missing() => None(People) && MatchEngine.NeedsOther(Type) && None(Others) ? "Nobody picked yet" : None(People) ? $"Nobody picked to {MatchWords.Role(Type)}"
        : MatchEngine.NeedsOther(Type) && None(Others) ? $"Nobody picked {MatchWords.OtherRole(Type)}"
        : MatchEngine.HasResponse(Type) && Response is PostResponse.Save or PostResponse.FakeSave && None(Savers) ? "Nobody picked to make the save" : null;

    /// <summary>Everyone who appears. Someone who is only talked about or challenged isn't one of them.</summary>
    public IEnumerable<int> Everyone => People.Concat(MatchEngine.OtherIsThere(Type) ? Others : []).Concat(Savers).Where(id => id != 0).Distinct();
}

/// <summary>What has happened so far tonight that later segments care about: who has been talking, how long since a match, which feuds got hotter and who took a beating.</summary>
public sealed class NightLog
{
    readonly Dictionary<int, int> _heard = [];
    readonly Dictionary<(int, int), double> _feuds = [];
    readonly HashSet<int> _attacked = [];

    public bool AfterTalking { get; private set; }
    /// <summary>Talking segments since something else happened.</summary>
    public int TalkingRun { get; private set; }
    public double DryMinutes { get; private set; }
    public IReadOnlySet<int> Attacked => _attacked;
    public int Heard(int id) => _heard.GetValueOrDefault(id);
    /// <summary>Feud heat gained or lost tonight, by the two ids, lowest first.</summary>
    public IReadOnlyDictionary<(int A, int B), double> Feuds => _feuds;

    static (int, int) Key(int a, int b) => (Math.Min(a, b), Math.Max(a, b));

    /// <summary>The strongest thing that happened tonight between any two people on different sides.</summary>
    public double Between(IReadOnlyList<List<int>> sides) => sides.SelectMany((s, i) => sides.Skip(i + 1).SelectMany(o => s.SelectMany(a => o.Select(b => _feuds.GetValueOrDefault(Key(a, b)))))).DefaultIfEmpty(0).MaxBy(Math.Abs);

    public void Feud(IEnumerable<Worker> lead, IEnumerable<Worker> other, double heat)
    {
        if (heat == 0) return;
        foreach (var a in lead) foreach (var b in other) if (a.Id != b.Id) _feuds[Key(a.Id, b.Id)] = _feuds.GetValueOrDefault(Key(a.Id, b.Id)) + heat;
    }

    public void Beaten(IEnumerable<Worker> who) => _attacked.UnionWith(who.Select(w => w.Id));

    /// <summary>A match ends any wait for wrestling and any run of talking.</summary>
    public void Match(IEnumerable<int> talked)
    {
        foreach (int id in talked.Distinct()) _heard[id] = Heard(id) + 1;
        (AfterTalking, TalkingRun, DryMinutes) = (false, 0, 0);
    }

    public void Angle(Segment s, SegmentResult r)
    {
        bool talks = MatchEngine.Talks(s.Type);
        if (talks) foreach (var w in s.Lead.Concat(MatchEngine.OtherIsThere(s.Type) ? s.Other : []).DistinctBy(w => w.Id)) _heard[w.Id] = Heard(w.Id) + 1;
        (AfterTalking, TalkingRun, DryMinutes) = (talks, talks ? TalkingRun + 1 : 0, DryMinutes + s.Minutes + r.MinutesOver);
        Feud(s.Lead, s.Other, r.FeudHeat);
        Beaten(r.Hurt);
    }
}
