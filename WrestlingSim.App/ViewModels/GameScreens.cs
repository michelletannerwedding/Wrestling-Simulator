using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WrestlingSim.Shows;

namespace WrestlingSim.App.ViewModels;

public sealed partial class SaveRow(SaveSummary save, Action<SaveRow> open, Action<SaveRow> delete) : ObservableObject
{
    public SaveSummary Save => save;
    public string Show => save.Show;
    public string State => save.Today != null ? $"{save.When}. {(save.ShowsRun == 0 ? "No shows have run yet" : save.ShowsRun == 1 ? "1 show has run" : $"{save.ShowsRun} shows have run")}" : save.Finished ? $"A single show from an older version. Finished, show rating {save.Rating:F0}" : save.Segments == 0 ? "A single show from an older version. Nothing booked yet" : $"A single show from an older version. Being booked, {save.Segments} {(save.Segments == 1 ? "segment" : "segments")} so far";
    public string Changed => save.Changed.ToLocalTime().ToString("MMMM d, h:mm tt");
    [ObservableProperty] bool _asking;
    [RelayCommand] void Open() => open(this);
    [RelayCommand] void Ask() => Asking = true;
    [RelayCommand] void Keep() => Asking = false;
    [RelayCommand] void Delete() => delete(this);
}

/// <summary>Every saved game, last played first.</summary>
public sealed partial class LoadGameViewModel : ObservableObject, IGoBack
{
    readonly string _folder;
    readonly Action<SaveSummary> _open;
    readonly Action _back;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsEmpty))] IReadOnlyList<SaveRow> _saves = [];
    public bool IsEmpty => Saves.Count == 0;

    public LoadGameViewModel(string folder, Action<SaveSummary> open, Action back) { (_folder, _open, _back) = (folder, open, back); Refresh(); }

    void Refresh() => Saves = SaveGame.List(_folder).Select(s => new SaveRow(s, r => _open(r.Save), r => { SaveGame.Delete(r.Save.Path); Refresh(); })).ToList();
    [RelayCommand] public void GoBack() => _back();
}
