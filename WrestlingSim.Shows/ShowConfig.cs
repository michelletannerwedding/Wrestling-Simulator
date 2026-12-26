using System.Text.Json;
using System.Text.Json.Serialization;

namespace WrestlingSim.Shows;

/// <summary>Show lengths, how the show is rated and when the booker is warned, read from show_config.json. Match ratings have their own file.</summary>
public sealed record ShowConfig
{
    /// <summary>Share of television time that goes to commercials.</summary>
    public required double TvCommercials { get; init; }
    public required double TvOverrun { get; init; }
    /// <summary>Lengths by time of day: P for prime time, E for early evening, L for late night.</summary>
    public required Dictionary<string, SlotRules> Tv { get; init; }
    public required SlotRules Event { get; init; }
    public required double EventMinutes { get; init; }
    public required double EventOverrun { get; init; }
    public required double ImportanceMainTv { get; init; }
    public required double ImportanceOtherTv { get; init; }
    public required double ImportanceEvent { get; init; }
    public required Dictionary<string, double> ImportanceByName { get; init; }
    /// <summary>How much tiredness a minute of commercials takes off the crowd.</summary>
    public required double BreakRest { get; init; }
    public required RatingRules Rating { get; init; }
    public required MainEventRules MainEvent { get; init; }
    public required WarningRules Warnings { get; init; }
    /// <summary>How far back a match without a winner is still remembered.</summary>
    public int RecentDays { get; init; } = 60;

    public TitleRules Titles { get; init; } = new();
    /// <summary>Only in settings files from version 0.11. The number is with the other stable rules in engine_config.json now.</summary>
    public int StableFewest { get; init; } = 3;
    /// <summary>How many people a stable can hold.</summary>
    public int StableMost { get; init; } = 20;

    static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
    public static ShowConfig Load(string path) => JsonSerializer.Deserialize<ShowConfig>(File.ReadAllText(path), Options) ?? throw new InvalidDataException("The show settings file is empty.");
}

public sealed record SlotRules(string Label, double AirMinutes, int FewestMatches);
public sealed record RatingRules(double MainEvent, double FirstPlace, double LastPlace, double AirtimeBase, double AirtimeCap, double AirtimeShort, double SceneWeight, double SceneShare,
    double EmptyFree, double EmptyRate, double TalkFree, double TalkRate, double TalkMax, int RepeatFree, double RepeatRate, double RepeatMax, double SegmentWeight = 1);
/// <summary>What the crowd hopes for from a main event, and what it costs when it falls short.</summary>
public sealed record MainEventRules(double Quality, double Crowd, double Ending, double ExpectBase, double ExpectInterest, double ExpectTitle, double ExpectImportance, double Allowance, double MissRate, double MissMax, double Exceeds);
public sealed record WarningRules(double Refusal, double Tired, int Matches, int Appearances, int SameType, int SameFinish, double MainEventGap, int Talking = 3, double WornOut = 50, double MainEventRoom = 0.14, double NearlyFull = 0.25);
