using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using WrestlingSim.App.ViewModels;

namespace WrestlingSim.App.Views;

public partial class BookingView : UserControl
{
    const double StartDistance = 6, ScrollEdge = 40, ScrollStep = 14;
    SegmentRow? _held;
    Point _start;
    bool _dragging, _wasDrag;
    int _gap;

    public BookingView()
    {
        InitializeComponent();
        AddHandler(PointerPressedEvent, Pressed, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, Moved, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, Released, RoutingStrategies.Tunnel);
        PointerCaptureLost += (_, _) => { if (_dragging) Stop(); };
        CardList.KeyDown += MoveWithKeys;
        CardList.DoubleTapped += (_, e) => { if (!_wasDrag && Row(e.Source) is { } r) r.EditCommand.Execute(null); };
    }

    BookingViewModel? Model => DataContext as BookingViewModel;

    static SegmentRow? Row(object? source) =>
        source is Visual v && v.FindAncestorOfType<Button>(true) == null && v.GetSelfAndVisualAncestors().OfType<Border>().FirstOrDefault(b => b.Name == "SegmentCard") is { DataContext: SegmentRow r } ? r : null;

    List<Border> Cards => CardList.GetVisualDescendants().OfType<Border>().Where(b => b.Name == "SegmentCard").OrderBy(b => ((SegmentRow)b.DataContext!).Index).ToList();

    void Pressed(object? sender, PointerPressedEventArgs e)
    {
        Stop();
        if (e.ClickCount == 1) _wasDrag = false;     // letting go after a drag must not count as the first half of a double click
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) (_held, _start) = (Row(e.Source), e.GetPosition(this));
        if (_held is { } r) Cards.FirstOrDefault(b => b.DataContext == r)?.Focus();
    }

    /// <summary>The arrow keys move the chosen segment up or down the card.</summary>
    void MoveWithKeys(object? sender, KeyEventArgs e)
    {
        if (e.Source is not Border { Name: "SegmentCard", DataContext: SegmentRow row } || Model is not { } m) return;
        if (e.Key == Key.Enter) { row.EditCommand.Execute(null); e.Handled = true; return; }
        int by = e.Key == Key.Up ? -1 : e.Key == Key.Down ? 1 : 0, to = row.Index + by;
        if (by == 0) return;
        e.Handled = true;
        if (to < 0 || to >= m.Rows.Count) return;
        m.Move(row.Key, to);
        CardList.UpdateLayout();
        var moved = Cards[to];
        moved.Focus();
        moved.BringIntoView();
    }

    void Moved(object? sender, PointerEventArgs e)
    {
        if (_held == null) return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { Stop(); return; }
        var p = e.GetPosition(this);
        if (!_dragging)
        {
            if (Math.Abs(p.X - _start.X) < StartDistance && Math.Abs(p.Y - _start.Y) < StartDistance) return;
            _dragging = _wasDrag = true;
            e.Pointer.Capture(this);
            GhostText.Text = _held.Title;
            Ghost.IsVisible = DropLine.IsVisible = true;
            Cursor = new Cursor(StandardCursorType.DragMove);
        }
        Canvas.SetLeft(Ghost, p.X + 12);
        Canvas.SetTop(Ghost, p.Y + 8);
        ScrollNear(p);
        ShowGap(p);
        e.Handled = true;
    }

    void Released(object? sender, PointerReleasedEventArgs e)
    {
        if (_dragging && _held is { } row)
        {
            var at = CardScroll.TranslatePoint(default, this) ?? default;
            bool inside = new Rect(at, CardScroll.Bounds.Size).Inflate(20).Contains(e.GetPosition(this));
            // The gap counts the segment being held, so moving it down lands one place earlier.
            int to = _gap > row.Index ? _gap - 1 : _gap;
            Stop();
            e.Pointer.Capture(null);
            if (inside) Model?.Move(row.Key, to);
            e.Handled = true;
        }
        Stop();
    }

    /// <summary>Find the gap nearest the mouse and draw a line there.</summary>
    void ShowGap(Point p)
    {
        var cards = Cards;
        double Top(Border b) => b.TranslatePoint(default, this)?.Y ?? 0;
        _gap = cards.Count(b => p.Y > Top(b) + b.Bounds.Height / 2);
        if (cards.Count == 0) return;
        double y = _gap < cards.Count ? Top(cards[_gap]) - 11 : Top(cards[^1]) + cards[^1].Bounds.Height + 4;
        double top = CardScroll.TranslatePoint(default, this)?.Y ?? 0;
        Canvas.SetLeft(DropLine, cards[0].TranslatePoint(default, this)?.X ?? 0);
        Canvas.SetTop(DropLine, Math.Clamp(y, top, top + CardScroll.Bounds.Height - 4));
        DropLine.Width = cards[0].Bounds.Width;
    }

    void ScrollNear(Point p)
    {
        if (CardScroll.TranslatePoint(default, this) is not { } top) return;
        double y = p.Y - top.Y, by = y < ScrollEdge ? -ScrollStep : y > CardScroll.Bounds.Height - ScrollEdge ? ScrollStep : 0;
        if (by != 0) CardScroll.Offset = CardScroll.Offset.WithY(Math.Clamp(CardScroll.Offset.Y + by, 0, Math.Max(0, CardScroll.Extent.Height - CardScroll.Viewport.Height)));
    }

    void Stop()
    {
        (_held, _dragging) = (null, false);
        Ghost.IsVisible = DropLine.IsVisible = false;
        Cursor = Cursor.Default;
    }
}
