using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WrestlingSim.Shows;

namespace WrestlingSim.App.ViewModels;

/// <summary>One segment as it appears on the card.</summary>
public sealed partial class SegmentRow(BookingViewModel card, CardSegment segment, int index, double start, string title, string detail, bool isMain, string? problem, string guess = "", string belt = "") : ObservableObject
{
    public string Key => segment.Key;
    public int Index => index;
    public string Number => $"{index + 1}";
    public string Start => $"{(int)start / 60}:{(int)start % 60:00}";
    public string Title => title;
    public string Detail => detail;
    public string Minutes => $"{segment.Minutes:F0} min";
    public bool IsMain => isMain;
    /// <summary>"Main event", the title that is on the line, or both.</summary>
    public string Label => isMain && belt != "" ? $"Main event for the {belt}" : isMain ? "Main event" : belt == "" ? "" : $"For the {belt}";
    public bool HasLabel => Label != "";
    public bool IsUnfinished => problem != null;
    public string Problem => problem ?? "";
    /// <summary>What the road agent expects. Empty while the segment is unfinished.</summary>
    public string Guess => guess;
    public bool HasGuess => guess != "";
    [RelayCommand] void Edit() => card.Edit(Key);
    [RelayCommand] void Remove() => card.Remove(Key);
    public bool IsMatch => segment.Kind == SegmentKind.Match;
    /// <summary>A small label that sets interviews and angles apart from matches.</summary>
    public string Kind => segment.Kind == SegmentKind.Interview ? "Interview" : "Angle";
    [RelayCommand] void AddAbove() => card.Add(index);
    [RelayCommand] void AddAngleAbove() => card.AddAngle(index);
}

public sealed record NoteLine(string Text, bool Stops);

/// <summary>The running order of a show. Every change is saved straight away.</summary>
public sealed partial class BookingViewModel : ObservableObject, IGoBack
{
    readonly SaveGame _game;
    /// <summary>What the booker last chose to see in the wrestler list, kept from one segment to the next.</summary>
    readonly RosterFilter _filter = new();
    readonly Action<CardSetup> _edit;
    readonly Action<AngleSetup> _editAngle;
    readonly Action _meet, _back;

    public BookingViewModel(SaveGame game, ShowNight night, Action<CardSetup> edit, Action meet, Action back, Action<AngleSetup>? editAngle = null)
    {
        (_game, Night, _edit, _meet, _back, _editAngle) = (game, night, edit, meet, back, editAngle ?? (_ => { }));
        Refresh();
    }

    public SaveGame Game => _game;
    public ShowNight Night { get; }
    public ShowInfo Show => Night.Show;
    /// <summary>Where the button at the top left goes.</summary>
    public string BackText { get; init; } = "Main menu";
    public string DateText => Show.Edition == "" ? "" : Show.When;
    public ShowCard Card => _game.Card;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsEmpty))] IReadOnlyList<SegmentRow> _rows = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NoNotes))] IReadOnlyList<NoteLine> _notes = [];
    public bool NoNotes => Notes.Count == 0;
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(StartShowCommand))] bool _canStart;
    public bool IsEmpty => Rows.Count == 0;

    // The show clock
    public double Booked => Card.Minutes;
    public double Available => Show.Minutes;
    public string BookedText => $"{Booked:F0}";
    public string OfText => $"of {Available:F0} minutes booked";
    public string LeftText => Booked <= Available ? $"{MatchWords.Mins(Available - Booked)} left" : $"{MatchWords.Mins(Booked - Available)} over";
    public bool IsOver => Booked > Available;
    public string CountText => $"{Ready} {(Ready == 1 ? "match" : "matches")} ready, at least {Show.FewestMatches} needed";
    int Ready => Card.Segments.Count(s => s.Kind == SegmentKind.Match && s.Missing == null);
    public string AirText => $"{Show.AirMinutes:F0} minutes on air, {Show.Breaks:F0} of them {(Show.IsEvent ? "entrances and video packages" : "commercials")}";

    /// <summary>What the empty time will cost, shown right under the clock.</summary>
    public string EmptyText => ShowRating.EmptyCost(Night.Config, Available, Available - Booked) is >= 0.5 and var c && Card.Segments.Count > 0 ? $"Empty time will cost about {c:F0} {(Math.Round(c) == 1 ? "point" : "points")}" : "";
    public bool HasEmpty => EmptyText != "";
    public string CrowdText => $"The crowd should arrive {MatchReport.Arrival(Night.OpeningCrowd.Heat)}";

    void Change(ShowCard card)
    {
        // Save first. If the disk refuses, the screen keeps showing what is really saved.
        _game.Save(card);
        Refresh();
    }

    void Refresh()
    {
        double clock = 0;
        var guesses = CardCheck.Guesses(Night, Card);
        var rows = new List<SegmentRow>();
        for (int i = 0; i < Card.Segments.Count; i++)
        {
            var s = Card.Segments[i];
            rows.Add(new(this, s, i, clock, Night.Title(s), s.Match != null ? Night.Runner.Words.PlanText(s.Match) : Night.Runner.Words.PlanText(s.Angle!), i == Card.MainEvent, s.Missing, guesses.GetValueOrDefault(s.Key, ""), Night.BeltAt(Card, i)?.Title ?? ""));
            clock += s.Minutes;
        }
        Rows = rows;
        var notes = CardCheck.Read(Night, Card);
        Notes = notes.Select(n => new NoteLine(n.Text, n.Stops)).ToList();
        CanStart = notes.All(n => !n.Stops);
        foreach (var n in new[] { nameof(Card), nameof(Booked), nameof(BookedText), nameof(LeftText), nameof(IsOver), nameof(CountText), nameof(EmptyText), nameof(HasEmpty) }) OnPropertyChanged(n);
        ClearCommand.NotifyCanExecuteChanged();
    }

    public void Add(int at) { Forget(); _edit(new(Night, Card, at, null, plan => { Change(Card.Insert(at, plan)); Return(); }) { Filter = _filter }); }
    public void AddAngle(int at) { Forget(); _editAngle(new(Night, Card, at, null, plan => { Change(Card.Insert(at, plan)); Return(); }) { Filter = _filter }); }
    public void Edit(string key)
    {
        Forget();
        if (Card[key].Angle != null) { _editAngle(new(Night, Card, Card.IndexOf(key), key, plan => { Change(Card.Replace(key, plan)); Return(); }) { Filter = _filter }); return; }
        _edit(new(Night, Card, Card.IndexOf(key), key, plan => { Change(Card.Replace(key, plan)); Return(); }) { Filter = _filter });
    }
    /// <summary>Set by the main window, to come back here from the match editor.</summary>
    public Action Return { get; set; } = () => { };
    public void Move(string key, int to) { if (Card.IndexOf(key) != to) { Forget(); Change(Card.Move(key, to)); } }
    /// <summary>Used by the meeting to change a match without opening it.</summary>
    public void Replace(string key, MatchPlan plan) => Change(Card.Replace(key, plan));

    [RelayCommand] void AddLast() => Add(Card.Segments.Count);
    [RelayCommand] void AddAngleLast() => AddAngle(Card.Segments.Count);

    // Removing and clearing can be undone until the next change.
    ShowCard? _before;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasUndo))] string _undoText = "";
    public bool HasUndo => UndoText != "";
    void Forget() { _before = null; UndoText = ""; }

    void TakeOff(ShowCard after, string text)
    {
        var before = Card;
        Change(after);
        (_before, UndoText) = (before, text);
    }

    public void Remove(string key) => TakeOff(Card.Remove(key), $"Removed {Night.Title(Card[key])}.");

    [RelayCommand(CanExecute = nameof(HasSegments))] void Clear() => TakeOff(Card with { Segments = [] }, "Cleared the card.");
    bool HasSegments => Card.Segments.Count > 0;

    [RelayCommand]
    void Undo()
    {
        if (_before is not { } card) return;
        Forget();
        Change(card);
    }

    [RelayCommand(CanExecute = nameof(CanStart))] void StartShow() => _meet();
    [RelayCommand] public void GoBack() => _back();
}

/// <summary>Someone who won't go along with their match, and the three ways to settle it.</summary>
public sealed partial class MeetingRow(MeetingViewModel meeting, ShowNight.Problem problem) : ObservableObject
{
    public string Title => problem.Objection.Title;
    public string Why => $"Segment {problem.Number}. {problem.Objection.Why}";
    public string LetWinText => problem.Objection.LetWin;
    public bool CanProtect => problem.CanProtect;
    [RelayCommand] void LetWin() => meeting.Settle(problem, ShowNight.LetWin(problem.Segment.Match!, problem.Objection.Worker.Id), $"{problem.Objection.Worker.Name} will win instead.");
    [RelayCommand] void Protect() => meeting.Settle(problem, ShowNight.Protect(problem.Segment.Match!), $"The winner will cheat, to protect {problem.Objection.Worker.Name}.");
    [RelayCommand] void Order() => meeting.Settle(problem, ShowNight.Order(problem.Segment.Match!), $"{problem.Objection.Worker.Name} was ordered to lose, and is not happy about it.");
}

/// <summary>The meeting before the show. Once everyone has an answer, the show runs from start to finish.</summary>
public sealed partial class MeetingViewModel : ObservableObject, IGoBack
{
    readonly BookingViewModel _booking;
    readonly Action _back, _finished;

    public MeetingViewModel(BookingViewModel booking, Action back, Action finished) { (_booking, _back, _finished) = (booking, back, finished); Refresh(); }

    public string Show => _booking.Show.Name;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(AllAgree)), NotifyCanExecuteChangedFor(nameof(RunShowCommand))] IReadOnlyList<MeetingRow> _problems = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSettled))] IReadOnlyList<string> _settled = [];
    public bool HasSettled => Settled.Count > 0;
    public bool AllAgree => Problems.Count == 0;
    /// <summary>Anything already known to cost rating points, so nobody is surprised by it afterwards.</summary>
    public IReadOnlyList<string> Costs => CardCheck.Read(_booking.Night, _booking.Card).Where(n => n.Cost >= 0.5).Select(n => n.Text).ToList();
    public bool HasCosts => Costs.Count > 0;
    public string Summary => $"{_booking.Card.Segments.Count} segments, {_booking.Card.Minutes:F0} of {_booking.Show.Minutes:F0} minutes. Once the show starts, the card can't be changed.";

    void Refresh() => Problems = _booking.Night.Problems(_booking.Card).Select(p => new MeetingRow(this, p)).ToList();

    public void Settle(ShowNight.Problem p, MatchPlan plan, string text)
    {
        _booking.Replace(p.Segment.Key, plan);
        Settled = [.. Settled, $"Segment {p.Number}: {text}"];
        Refresh();
    }

    [RelayCommand(CanExecute = nameof(AllAgree))]
    void RunShow()
    {
        var run = ShowRun.All(_booking.Night, _booking.Card);
        _booking.Game.Finish(_booking.Card, run, _booking.Night.Engine.Config.RulesVersion);
        _finished();
    }

    [RelayCommand] public void GoBack() => _back();
}

/// <summary>A line in the list of results: the whole show first, then each segment.</summary>
public sealed record ResultRow(string Number, string Title, string Score, string Note, SegmentReport? Segment);

public sealed partial class ShowResultViewModel : ObservableObject, IGoBack
{
    readonly Action _back;
    readonly IReadOnlyList<ResultRow> _all;

    /// <param name="live">The show has just run. Its segments are shown one at a time, the way the crowd saw them.</param>
    public ShowResultViewModel(ShowReport report, Action back, bool live = false)
    {
        (Report, _back) = (report, back);
        _all = [new("", "The whole show", $"{report.Rating:F0}", "", null), .. report.Segments.Select(s => new ResultRow($"{s.Number}", s.Title, s.Card?.Final ?? s.Angle?.Rating ?? "–", s.Canceled != null ? "Canceled" : s.MainEvent ? "Main event" : s.Angle?.Setting ?? "", s))];
        _live = live && report.Segments.Count > 0;
        _rows = _live ? [_all[1]] : _all;
        _chosen = _rows[0];
    }

    // ----- Watching it live -----
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NextText), nameof(ComingText), nameof(CrowdNow))] bool _live;
    public string NextText => Rows.Count < _all.Count - 1 ? "Next segment" : "See how the show did";
    public string ComingText => Rows.Count < _all.Count - 1 ? $"Coming up: {_all[Rows.Count + 1].Title}" : "The show is over.";
    /// <summary>The crowd as the last segment that was shown left it.</summary>
    public string CrowdNow => Report.Pulse.LastOrDefault(p => int.TryParse(p.Number, out int n) ? n <= Rows.Count : true) is { } p ? $"Crowd now: {p.HeatWord.ToLowerInvariant()}, {p.Energy.ToLowerInvariant()}" : "";

    [RelayCommand]
    void Next()
    {
        if (!Live) return;
        if (Rows.Count == _all.Count - 1) { ShowAll(); return; }
        Rows = _all.Skip(1).Take(Rows.Count + 1).ToList();
        Chosen = Rows[^1];
    }

    [RelayCommand]
    void ShowAll()
    {
        Live = false;
        Rows = _all;
        Chosen = _all[0];
    }

    public ShowReport Report { get; }
    public string BackText { get; init; } = "Main menu";
    /// <summary>The date, for a show in a longer game.</summary>
    public string DateText => Report.When.EndsWith("television") || Report.When.EndsWith("event") ? "" : Report.When;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NextText), nameof(ComingText), nameof(CrowdNow))] IReadOnlyList<ResultRow> _rows;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsShow), nameof(Match), nameof(HasMatch), nameof(Angle), nameof(HasAngle), nameof(Canceled), nameof(IsCanceled))] ResultRow? _chosen;
    public bool IsShow => Chosen?.Segment == null;
    public ResultCard? Match => Chosen?.Segment?.Card;
    public bool HasMatch => Match != null;
    public AngleCard? Angle => Chosen?.Segment?.Angle;
    public bool HasAngle => Angle != null;
    public bool HasPulse => Report.Pulse.Count > 1;
    public bool HasTitles => Report.Titles.Count > 0;
    public bool HasStories => Report.Stories.Count > 0;
    public string Canceled => Chosen?.Segment?.Canceled ?? "";
    public bool IsCanceled => Canceled != "";
    public string Rating => $"{Report.Rating:F0}";
    public string Time => $"{Report.Used:F0} of {Report.Available:F0} minutes used";
    public bool HasSum => Report.Sum.Count > 0;
    public bool HasParts => !HasSum;
    public bool HasCrowd => Report.Crowd != "";
    public bool HasInjuries => Report.Injuries.Count > 0;
    public bool HasAgent => Report.Agent.Count > 0;
    [RelayCommand] public void GoBack() => _back();
}
