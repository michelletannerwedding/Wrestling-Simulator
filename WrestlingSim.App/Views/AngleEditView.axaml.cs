using Avalonia.Controls;

namespace WrestlingSim.App.Views;

public partial class AngleEditView : SlotEditorView
{
    public AngleEditView()
    {
        InitializeComponent();
        ListenForDrags();
    }

    protected override RosterPanel PeopleList => People;
    protected override ScrollViewer Places => BookingScroll;
    protected override Border Held => Ghost;
    protected override TextBlock HeldName => GhostText;
}
