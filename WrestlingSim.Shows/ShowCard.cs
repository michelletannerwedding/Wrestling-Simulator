using System.Text.Json;
using System.Text.Json.Serialization;

namespace WrestlingSim.Shows;

public enum SegmentKind { Match, Interview, Angle }

/// <summary>One segment on the card. The key never changes, so moving a segment never changes its luck.</summary>
public sealed record CardSegment(string Key, SegmentKind Kind, MatchPlan? Match, AnglePlan? Angle = null)
{
    public double Minutes => Match?.TotalMinutes ?? Angle?.Minutes ?? 0;
    public string? Missing => Match != null ? Match.Missing() : Angle != null ? Angle.Missing() : "Nothing booked yet";
    public IEnumerable<int> Everyone => Match?.Everyone ?? Angle?.Everyone ?? [];
}

/// <summary>The running order, from the first segment to the main event. Each change makes a new card, so nothing half-done can be saved.</summary>
public sealed record ShowCard
{
    /// <summary>Goes up when the saved format changes, so old saves can still be read.</summary>
    public const int Format = 2;
    /// <summary>The oldest format that can hold this segment, so a card with only matches still opens in older versions.</summary>
    public static int FormatOf(CardSegment s) => s.Kind == SegmentKind.Match ? 1 : 2;
    public IReadOnlyList<CardSegment> Segments { get; init; } = [];
    public int NextKey { get; init; } = 1;

    public double Minutes => Segments.Sum(s => s.Minutes);
    public int IndexOf(string key) { for (int i = 0; i < Segments.Count; i++) if (Segments[i].Key == key) return i; return -1; }
    /// <summary>Where the main event is: the last match, even when something follows it. -1 when there are no matches.</summary>
    public int MainEvent { get { for (int i = Segments.Count - 1; i >= 0; i--) if (Segments[i].Kind == SegmentKind.Match) return i; return -1; } }
    public CardSegment this[string key] => Segments[IndexOf(key)];

    ShowCard Insert(int at, CardSegment s) => this with { Segments = [.. Segments.Take(at), s, .. Segments.Skip(at)], NextKey = NextKey + 1 };
    public ShowCard Insert(int at, MatchPlan plan) => Insert(at, new CardSegment($"s{NextKey}", SegmentKind.Match, plan));
    public ShowCard Insert(int at, AnglePlan plan) => Insert(at, new CardSegment($"s{NextKey}", plan.Kind, null, plan));
    /// <summary>Put back a segment that was removed.</summary>
    public ShowCard Restore(int at, CardSegment s) => this with { Segments = [.. Segments.Take(at), s, .. Segments.Skip(at)] };
    public ShowCard Replace(string key, MatchPlan plan) => this with { Segments = Segments.Select(s => s.Key == key ? s with { Match = plan } : s).ToList() };
    public ShowCard Replace(string key, AnglePlan plan) => this with { Segments = Segments.Select(s => s.Key == key ? s with { Kind = plan.Kind, Angle = plan } : s).ToList() };
    public ShowCard Remove(string key) => this with { Segments = Segments.Where(s => s.Key != key).ToList() };
    /// <summary>Move a segment so it ends up at this place in the order.</summary>
    public ShowCard Move(string key, int to)
    {
        var s = this[key];
        var rest = Segments.Where(x => x.Key != key).ToList();
        rest.Insert(Math.Clamp(to, 0, rest.Count), s);
        return this with { Segments = rest };
    }
}

static class Json
{
    public static readonly JsonSerializerOptions Options = new() { IgnoreReadOnlyProperties = true, Converters = { new JsonStringEnumConverter() } };
}
