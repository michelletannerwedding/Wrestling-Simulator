using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WrestlingSim.Engine;

namespace WrestlingSim.App.ViewModels;

/// <summary>An editor with places to drop people in.</summary>
public interface ISlotHost
{
    void Activate(SlotViewModel slot);
    void Drop(Worker worker, SlotViewModel target);
    /// <summary>Drop a whole team or stable, starting where it lands.</summary>
    void DropGroup(IReadOnlyList<Worker> people, SlotViewModel target);
    void Remove(SlotViewModel slot);
}

/// <summary>One place for a wrestler. Empty until someone is dropped in it.</summary>
public sealed partial class SlotViewModel(ISlotHost match, string empty = "Drag a wrestler here", bool optional = false) : ObservableObject
{
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Name), nameof(IsFilled))] Worker? _worker;
    [ObservableProperty] bool _isActive;
    [ObservableProperty] bool _isDropTarget;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSuit), nameof(SuitText), nameof(SuitsWell), nameof(SuitsBadly))] Suitability? _suit;

    public bool Optional => optional;
    public bool IsFilled => Worker != null;
    public string Name => Worker?.Name ?? empty;
    public bool HasSuit => Suit != null;
    public bool SuitsWell => Suit >= Suitability.Good;
    public bool SuitsBadly => Suit <= Suitability.Poor;
    public string SuitText => Suit switch
    {
        Suitability.Great => "Great fit", Suitability.Good => "Good fit", Suitability.Fair => "Fair fit", Suitability.Poor => "Poor fit", Suitability.Bad => "Bad fit", _ => ""
    };

    [RelayCommand] void Choose() => match.Activate(this);
    [RelayCommand] void Clear() => match.Remove(this);
}

/// <summary>A pair of places for people from outside the match. The second one is optional.</summary>
public sealed partial class HelperGroup : ObservableObject
{
    public HelperGroup(MatchTestViewModel match) =>
        Slots = [new SlotViewModel(match), new SlotViewModel(match, "Second (optional)", true)];

    public IReadOnlyList<SlotViewModel> Slots { get; }
    [ObservableProperty] bool _isOpen;
    public List<Worker> Workers => IsOpen ? Slots.Where(s => s.IsFilled).Select(s => s.Worker!).ToList() : [];
}

public sealed partial class SideViewModel : ObservableObject
{
    readonly MatchTestViewModel _match;

    public SideViewModel(MatchTestViewModel match, int index, int size)
    {
        _match = match;
        Title = $"{(size > 1 ? "Team" : "Wrestler")} {index + 1}";
        Slots = Enumerable.Range(0, size).Select(_ => new SlotViewModel(match)).ToList();
    }

    public string Title { get; }
    public IReadOnlyList<SlotViewModel> Slots { get; }
    [ObservableProperty] bool _wins;
    [ObservableProperty] bool _canWin = true;

    public bool IsFull => Slots.All(s => s.IsFilled);
    public List<Worker> Workers => Slots.Where(s => s.IsFilled).Select(s => s.Worker!).ToList();

    partial void OnWinsChanged(bool value) { if (value) _match.WinnerChosen(this); }
}
