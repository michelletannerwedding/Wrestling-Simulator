using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WrestlingSim.Shows;

namespace WrestlingSim.App.ViewModels;

/// <summary>Small phrases about shows that several screens use.</summary>
static class ShowText
{
    public static string DaysAway(int days) => days switch { 0 => "Today", 1 => "Tomorrow", _ => $"In {days} days" };
    public static string Size(ShowInfo s) => s.Importance switch { >= 1 => "The biggest show of the year. The crowd expects everyone to give their all.", >= 0.8 => "One of the biggest shows of the year.", >= 0.5 => "A big night. The crowd expects more than it gets on television.", >= 0.3 => "The promotion's main weekly show.", _ => "A smaller weekly show. Expectations are low, and so is the pressure." };
    public static string Length(ShowInfo s) => $"{s.AirMinutes:F0} minutes on air. {s.Breaks:F0} go to {(s.IsEvent ? "entrances and video packages" : "commercials")}, which leaves {s.Minutes:F0} to book.";
    public static string Kind(ShowInfo s) => s.Network == "" ? s.Kind : $"{s.Kind}, {s.Network}";
}

// ----- Choosing a promotion -----

public sealed partial class PromotionChoice(ShowCatalog.PromotionShows p, Action<PromotionChoice> chosen) : ObservableObject
{
    public ShowCatalog.PromotionShows Promotion => p;
    public string Code => p.Code;
    public string Name => p.Name;
    [ObservableProperty] bool _isChosen;
    [RelayCommand] void Choose() => chosen(this);
}

public sealed record Fact(string Label, string Value);

/// <summary>Pick the promotion to run. Every promotion the database gives a weekly show is listed, with only what the database knows about it.</summary>
public sealed partial class NewGameViewModel : ObservableObject, IGoBack
{
    readonly Action<string> _start;
    readonly Action _back;
    readonly DateOnly _first;
    public IReadOnlyList<PromotionChoice> Promotions { get; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Name), nameof(Facts), nameof(Television), nameof(Events), nameof(Titles), nameof(HasTitles), nameof(HasEvents), nameof(StartText))] PromotionChoice _chosen;

    public NewGameViewModel(ShowCatalog catalog, Action<string> start, Action back)
    {
        (_start, _back, _first) = (start, back, catalog.Start);
        Promotions = catalog.Promotions.Select(p => new PromotionChoice(p, x => Chosen = x)).ToList();
        _chosen = Promotions[0];
        _chosen.IsChosen = true;
    }

    partial void OnChosenChanged(PromotionChoice value) { foreach (var p in Promotions) p.IsChosen = p == value; }

    ShowCatalog.PromotionShows P => Chosen.Promotion;
    public string Name => P.Name;
    public string StartsText => $"The game starts on {ShowInfo.LongDate(_first)}.";
    public string StartText => $"Start with {P.Code}";
    public IReadOnlyList<Fact> Facts
    {
        get
        {
            if (P.Facts is not { } f) return [];
            var all = new List<Fact>();
            void Add(string label, string value) { if (value != "") all.Add(new(label, value)); }
            Add("Owner", f.Owner); Add("Size", f.Size);
            Add("Public image", f.PublicImage is { } i ? $"{i}%" : ""); Add("Starting money", f.Money is { } m ? $"${m.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)}" : "");
            Add("Wrestlers", $"{f.Wrestlers}"); Add("Everyone under contract", $"{f.Workers}"); Add("Staff", $"{f.Staff}");
            return all;
        }
    }
    public IReadOnlyList<Fact> Television => P.Television.Select(s => new Fact(s.Name, $"{s.Date.DayOfWeek}s. {ShowText.Kind(s)}")).ToList();
    public IReadOnlyList<Fact> Events => P.Events.Select(s => new Fact(s.Name, s.Date.ToString("MMMM", System.Globalization.CultureInfo.InvariantCulture))).ToList();
    public bool HasEvents => Events.Count > 0;
    public IReadOnlyList<Fact> Titles => P.Facts?.Titles.Select(t => new Fact(t.Name, t.Champion == "" ? "Vacant" : t.Champion)).ToList() ?? [];
    public bool HasTitles => Titles.Count > 0;

    [RelayCommand] void Start() => _start(P.Code);
    [RelayCommand] public void GoBack() => _back();
}

// ----- The main screen -----

/// <summary>A section of the game in the list on the left. New parts of the game only need another one of these.</summary>
public sealed record Section(string Name, string About, IRelayCommand Open);

/// <summary>One of today's shows, and what can be done with it.</summary>
public sealed record TodayRow(string Name, string State, string ButtonText, bool IsWaiting, IRelayCommand Open);
public sealed record ComingRow(string Name, string Date, string Away, bool IsEvent);

/// <summary>The promotion's main screen: what day it is, what comes next and how the last show went.</summary>
public sealed partial class HubViewModel : ObservableObject, IGoBack
{
    readonly Career _game;
    readonly Action<ScheduledShow> _show;
    readonly Action _menu;

    public HubViewModel(Career game, Action<ScheduledShow> show, Action calendar, Action menu, IEnumerable<Section>? more = null)
    {
        (_game, _show, _menu) = (game, show, menu);
        Sections = [new("Calendar", "What is scheduled, and past results", new RelayCommand(calendar)), .. more ?? []];
        Refresh();
    }

    public Career Game => _game;
    public string Code => _game.Promotion.Code;
    public string Name => _game.Promotion.Name;
    public IReadOnlyList<Section> Sections { get; }

    public string MonthText => Text("MMMM yyyy");
    public string DayText => Text("%d");
    public string WeekdayText => Text("dddd");
    public string DateText => ShowInfo.LongDate(_game.Today);
    string Text(string format) => _game.Today.ToString(format, System.Globalization.CultureInfo.InvariantCulture);

    [ObservableProperty] IReadOnlyList<TodayRow> _todayRows = [];
    public bool QuietDay => TodayRows.Count == 0;
    public string AdvanceHint => _game.Pending is [{ } s, ..] ? $"{s.Info.Name} has to run before the day can end." : "";
    public bool HasAdvanceHint => AdvanceHint != "";

    ScheduledShow? _next, _last;
    public bool HasNext => _next != null;
    public string NextName => _next?.Info.Name ?? "";
    public string NextDate => _next == null ? "" : ShowInfo.LongDate(_next.Date);
    public string NextAway => _next == null ? "" : ShowText.DaysAway(_next.Date.DayNumber - _game.Today.DayNumber);
    public string NextAbout => _next == null ? "" : $"{ShowText.Kind(_next.Info)}. {_next.Info.Minutes:F0} minutes to book.";
    public bool HasLast => _last != null;
    public string LastName => _last?.Info.Name ?? "";
    public string LastDate => _last == null ? "" : ShowInfo.LongDate(_last.Date);
    public string LastRating => $"{_last?.Rating:F0}";
    public string LastVerdict => _last?.Rating is { } r ? ShowRating.Word(r) : "";
    [ObservableProperty] IReadOnlyList<ComingRow> _coming = [];

    void Refresh()
    {
        TodayRows = _game.Between(_game.Today, _game.Today).Select(s => new TodayRow(s.Info.Name, s.Finished ? $"Finished, rated {s.Rating:F0}" : s.Segments == 0 ? "Nothing booked yet" : $"{s.Segments} {(s.Segments == 1 ? "segment" : "segments")} booked",
            s.Finished ? "See the results" : s.Segments == 0 ? "Book the show" : "Continue booking", !s.Finished, new RelayCommand(() => _show(s)))).ToList();
        (_next, _last) = (_game.Next, _game.Last);
        Coming = _game.Between(_game.Today, _game.Today.AddDays(45)).Where(s => !s.Finished && s != _next).Take(12).Select(s => new ComingRow(s.Info.Name, s.Date.ToString("ddd, MMM d", System.Globalization.CultureInfo.InvariantCulture), ShowText.DaysAway(s.Date.DayNumber - _game.Today.DayNumber), s.Info.IsEvent)).ToList();
        OnPropertyChanged("");
        AdvanceCommand.NotifyCanExecuteChanged();
    }

    bool CanAdvance => _game.Pending.Count == 0;
    [RelayCommand(CanExecute = nameof(CanAdvance))]
    void Advance()
    {
        _game.Advance();
        Refresh();
        // A show day goes straight to booking. When there are two, the other one waits here.
        if (_game.Pending is [{ } first, ..]) _show(first);
    }
    [RelayCommand] void SeeLast() { if (_last != null) _show(_last); }
    [RelayCommand] public void GoBack() => _menu();
}

// ----- The calendar -----

public sealed partial class CalendarShow(ScheduledShow show, string promotion, CalendarViewModel calendar) : ObservableObject
{
    public ScheduledShow Show => show;
    /// <summary>Every show here belongs to the same promotion, so its initials only take up room.</summary>
    public string Name => show.Info.Name.StartsWith(promotion + " ") ? show.Info.Name[(promotion.Length + 1)..] : show.Info.Name;
    public string Rating => show.Finished ? $"{show.Rating:F0}" : "";
    public bool IsDone => show.Finished;
    public bool IsEvent => show.Info.IsEvent && !show.Finished;
    /// <summary>A finished event still stands out from a finished weekly show.</summary>
    public bool WasEvent => show.Info.IsEvent && show.Finished;
    public bool IsTv => !show.Info.IsEvent && !show.Finished;
    public string Tip => $"{show.Info.Name}, {(show.Finished ? $"finished, rated {show.Rating:F0}" : show.Info.IsEvent ? "pay-per-view or event" : "television")}";
    [ObservableProperty] bool _isChosen;
    [RelayCommand] void Choose() => calendar.Choose(this);
}

public sealed record CalendarDay(DateOnly Date, bool InMonth, bool IsToday, IReadOnlyList<CalendarShow> Shows)
{
    public string Number => $"{Date.Day}";
}

/// <summary>A month of the schedule. Turning the pages only looks: the date in the game never changes here.</summary>
public sealed partial class CalendarViewModel : ObservableObject, IGoBack
{
    readonly Career _game;
    readonly Action<ScheduledShow> _open;
    readonly Action _back;
    static DateOnly First(DateOnly d) => new(d.Year, d.Month, 1);

    public CalendarViewModel(Career game, Action<ScheduledShow> open, Action back)
    {
        (_game, _open, _back) = (game, open, back);
        _month = First(game.Today);
        Refresh();
    }

    public static IReadOnlyList<string> Weekdays { get; } = ["Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday"];
    public string Promotion => _game.Promotion.Name;
    public string TodayText => $"Today is {ShowInfo.LongDate(_game.Today)}";
    DateOnly _month;
    public DateOnly Month => _month;
    public string Title => _month.ToString("MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture);
    [ObservableProperty] IReadOnlyList<CalendarDay> _days = [];

    /// <summary>Read the month again. Used when the page turns, and when coming back from a show.</summary>
    public void Refresh()
    {
        var keep = Chosen?.Show.Info;
        var from = _month.AddDays(-(int)_month.DayOfWeek);
        int count = (int)_month.DayOfWeek + DateTime.DaysInMonth(_month.Year, _month.Month) > 35 ? 42 : 35;
        // The grey days around a month show no events. They have a page of their own.
        var shows = _game.Between(_month, _month.AddMonths(1).AddDays(-1)).ToLookup(s => s.Date);
        Days = Enumerable.Range(0, count).Select(i => from.AddDays(i)).Select(d => new CalendarDay(d, First(d) == _month, d == _game.Today, shows[d].Select(s => new CalendarShow(s, _game.Promotion.Code, this)).ToList())).ToList();
        var all = Days.SelectMany(d => d.Shows).ToList();
        Choose(all.FirstOrDefault(s => s.Show.Info.LuckId == keep?.LuckId) ?? all.FirstOrDefault(s => !s.IsDone && s.Show.Date >= _game.Today) ?? all.LastOrDefault());
        foreach (var n in new[] { nameof(Title), nameof(TodayText) }) OnPropertyChanged(n);
        EarlierCommand.NotifyCanExecuteChanged(); LaterCommand.NotifyCanExecuteChanged(); BackToTodayCommand.NotifyCanExecuteChanged();
    }

    void Turn(DateOnly month) { _month = month; Chosen = null; Refresh(); }
    bool CanGoEarlier => _month > First(_game.Start);
    bool CanGoLater => _month < First(_game.Horizon);
    bool IsAway => _month != First(_game.Today);
    [RelayCommand(CanExecute = nameof(CanGoEarlier))] void Earlier() => Turn(_month.AddMonths(-1));
    [RelayCommand(CanExecute = nameof(CanGoLater))] void Later() => Turn(_month.AddMonths(1));
    [RelayCommand(CanExecute = nameof(IsAway))] void BackToToday() => Turn(First(_game.Today));

    // ----- The show being looked at -----
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasChosen), nameof(ShowName), nameof(ShowDate), nameof(ShowState), nameof(ShowKind), nameof(ShowSize), nameof(ShowLength), nameof(ShowNeeds), nameof(IsDone), nameof(IsWaiting), nameof(IsFuture), nameof(ShowRated), nameof(ShowVerdict), nameof(BookText), nameof(DateNote), nameof(HasDateNote))] CalendarShow? _chosen;
    public void Choose(CalendarShow? s)
    {
        Chosen = s;
        foreach (var x in Days.SelectMany(d => d.Shows)) x.IsChosen = x == s;
    }

    ScheduledShow? S => Chosen?.Show;
    public bool HasChosen => S != null;
    public string ShowName => S?.Info.Name ?? "";
    public string ShowDate => S == null ? "" : ShowInfo.LongDate(S.Date);
    public string ShowState => S == null || S.Finished ? "" : ShowText.DaysAway(S.Date.DayNumber - _game.Today.DayNumber);
    public string ShowKind => S == null ? "" : ShowText.Kind(S.Info);
    public string ShowSize => S == null ? "" : ShowText.Size(S.Info);
    public string ShowLength => S == null ? "" : ShowText.Length(S.Info);
    public string ShowNeeds => S == null ? "" : $"Needs at least {S.Info.FewestMatches} matches.";
    public bool IsDone => S?.Finished == true;
    public bool IsWaiting => S is { Finished: false } s && s.Date == _game.Today;
    public bool IsFuture => S is { Finished: false } s && s.Date > _game.Today;
    public string ShowRated => $"{S?.Rating:F0}";
    public string ShowVerdict => S?.Rating is { } r ? ShowRating.Word(r) : "";
    public string BookText => S?.Segments > 0 ? "Continue booking" : "Book the show";
    /// <summary>Said openly, because this day is a rule and not something the database knows.</summary>
    public string DateNote => S?.Info.IsEvent == true ? "The database gives only the month. Like EWR, the game holds events on the last Sunday." : "";
    public bool HasDateNote => DateNote != "";

    [RelayCommand] void OpenShow() { if (S != null) _open(S); }
    [RelayCommand] public void GoBack() => _back();
}
