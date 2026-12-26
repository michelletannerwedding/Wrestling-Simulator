using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using WrestlingSim.App.ViewModels;
using WrestlingSim.Engine;

namespace WrestlingSim.App.Views;

/// <summary>An editor where people are dragged from the list into places, between places and back to the list.</summary>
public abstract class SlotEditorView : UserControl
{
    const double StartDistance = 6, ScrollEdge = 36, ScrollStep = 14;
    IReadOnlyList<Worker> _held = [];
    string _heldName = "";
    SlotViewModel? _from, _over;
    Point _start;
    bool _dragging;

    protected abstract RosterPanel PeopleList { get; }
    protected abstract ScrollViewer Places { get; }
    protected abstract Border Held { get; }
    protected abstract TextBlock HeldName { get; }

    /// <summary>Call once the view has been built.</summary>
    protected void ListenForDrags()
    {
        // Watch the mouse before the list and buttons do, so a press can turn into a drag.
        AddHandler(PointerPressedEvent, Pressed, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, Moved, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, Released, RoutingStrategies.Tunnel);
        PointerCaptureLost += (_, _) => { if (_dragging) Stop(); };
        KeyDown += (_, e) => { if (_dragging && e.Key == Key.Escape) { Stop(); e.Handled = true; } };
    }

    ISlotHost? Model => DataContext as ISlotHost;

    static T? Under<T>(object? source) where T : class
    {
        for (var v = source as Visual; v != null; v = v.GetVisualParent())
            if (v is StyledElement { DataContext: T found }) return found;
        return null;
    }

    void Pressed(object? sender, PointerPressedEventArgs e)
    {
        Stop();
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.Source is Visual v && v.FindAncestorOfType<Button>(true)?.Classes.Contains("remove") == true) return;
        if (e.Source is Visual row && row.FindAncestorOfType<ListBoxItem>(true)?.DataContext is RosterRow r) (_held, _heldName) = (r.People.Select(x => x.Worker).ToList(), r is GroupRow g ? g.Name : r.People[0].Name);
        else if (Under<SlotViewModel>(e.Source) is { Worker: { } w } slot) (_held, _heldName, _from) = ([w], w.Name, slot);
        _start = e.GetPosition(this);
    }

    void Moved(object? sender, PointerEventArgs e)
    {
        if (_held.Count == 0) return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { Stop(); return; }
        var p = e.GetPosition(this);
        if (!_dragging)
        {
            if (Math.Abs(p.X - _start.X) < StartDistance && Math.Abs(p.Y - _start.Y) < StartDistance) return;
            _dragging = true;
            e.Pointer.Capture(this);
            HeldName.Text = _heldName;
            Held.IsVisible = true;
            Cursor = new Cursor(StandardCursorType.DragMove);
        }
        Canvas.SetLeft(Held, p.X + 12);
        Canvas.SetTop(Held, p.Y + 8);
        ScrollNear(p);
        Hover(SlotAt(p));
        e.Handled = true;
    }

    void Released(object? sender, PointerReleasedEventArgs e)
    {
        if (_dragging && _held is { Count: > 0 } people)
        {
            var p = e.GetPosition(this);
            var (from, target) = (_from, SlotAt(p));
            bool backToList = from != null && Contains(PeopleList, p);
            Stop();
            e.Pointer.Capture(null);
            if (target != null && people.Count > 1) Model?.DropGroup(people, target);
            else if (target != null) Model?.Drop(people[0], target);
            else if (backToList) Model?.Remove(from!);
            e.Handled = true;
        }
        Stop();
    }

    /// <summary>Scroll the booking when a wrestler is held near its top or bottom, so every place can be reached.</summary>
    void ScrollNear(Point p)
    {
        if (!Contains(Places, p) || Places.TranslatePoint(default, this) is not { } top) return;
        double y = p.Y - top.Y;
        double by = y < ScrollEdge ? -ScrollStep : y > Places.Bounds.Height - ScrollEdge ? ScrollStep : 0;
        if (by != 0) Places.Offset = Places.Offset.WithY(Math.Clamp(Places.Offset.Y + by, 0, Math.Max(0, Places.Extent.Height - Places.Viewport.Height)));
    }

    bool Contains(Control c, Point p) => c.TranslatePoint(default, this) is { } at && new Rect(at, c.Bounds.Size).Contains(p);
    SlotViewModel? SlotAt(Point p) => Contains(Places, p) ? Under<SlotViewModel>(this.InputHitTest(p)) : null;

    void Hover(SlotViewModel? slot)
    {
        if (_over == slot) return;
        if (_over != null) _over.IsDropTarget = false;
        _over = slot;
        if (_over != null) _over.IsDropTarget = true;
    }

    void Stop()
    {
        Hover(null);
        (_held, _from, _dragging) = ([], null, false);
        Held.IsVisible = false;
        Cursor = Cursor.Default;
    }
}
