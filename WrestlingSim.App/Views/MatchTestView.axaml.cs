using Avalonia.Controls;

namespace WrestlingSim.App.Views;

public partial class MatchTestView : SlotEditorView
{
    public MatchTestView()
    {
        InitializeComponent();
        ListenForDrags();
    }

    protected override RosterPanel PeopleList => People;
    protected override ScrollViewer Places => BookingScroll;
    protected override Border Held => Ghost;
    protected override TextBlock HeldName => GhostText;
}
