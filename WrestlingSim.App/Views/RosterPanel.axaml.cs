using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using WrestlingSim.App.ViewModels;

namespace WrestlingSim.App.Views;

/// <summary>The searchable list of people, with the profile of whoever is being looked at. Both editors use it.</summary>
public partial class RosterPanel : UserControl
{
    public RosterPanel() => InitializeComponent();

    RosterViewModel? Model => DataContext as RosterViewModel;

    void RosterDoubleTapped(object? sender, TappedEventArgs e)
    {
        if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(true)?.DataContext is RosterRow row) Model?.Pick(row);
    }

    void RosterKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        Model?.Pick(((ListBox)sender!).SelectedItem as RosterRow);
        e.Handled = true;
    }
}
