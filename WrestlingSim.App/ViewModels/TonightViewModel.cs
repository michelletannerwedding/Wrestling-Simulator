using CommunityToolkit.Mvvm.ComponentModel;
using WrestlingSim.Engine;

namespace WrestlingSim.App.ViewModels;

/// <summary>A word on screen and the number the engine uses for it.</summary>
public sealed record Level(string Label, double Value);
public sealed record LightChoice(LightKind Value, string Label);
public sealed record FeudChoice(string Label, double Heat, FeudStage Stage);

/// <summary>How one wrestler is feeling tonight. The weekly game will work this out; for now the tester sets it.</summary>
public sealed partial class TonightViewModel(Worker worker, Action changed) : ObservableObject
{
    public static IReadOnlyList<Level> Moods { get; } = [new("Miserable", 10), new("Unhappy", 30), new("Neutral", 50), new("Happy", 75), new("Delighted", 95)];
    public static IReadOnlyList<Level> Energies { get; } = [new("Fresh", 0), new("Tired", 30), new("Worn out", 55), new("Exhausted", 80)];

    public int Id => worker.Id;
    public string Name => worker.Name;
    [ObservableProperty] Level _mood = Moods[2];
    [ObservableProperty] Level _energy = Energies[0];
    [ObservableProperty] bool _askedTooOften;

    partial void OnMoodChanged(Level value) => changed();
    partial void OnEnergyChanged(Level value) => changed();
    partial void OnAskedTooOftenChanged(bool value) => changed();

    public Worker Apply(Worker w) => w with { Morale = Mood.Value, Fatigue = Energy.Value, Resentment = AskedTooOften ? 5 : 0 };
}
