using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WrestlingSim.Engine;
using WrestlingSim.Shows;

namespace WrestlingSim.App.ViewModels;

/// <summary>A screen that Escape can leave.</summary>
public interface IGoBack { void GoBack(); }

public sealed partial class MainViewModel : ObservableObject
{
    readonly GameData _data;
    readonly Action _quit;

    [ObservableProperty] ObservableObject _screen;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasProblem))] string? _problem;

    static readonly string Number = typeof(MainViewModel).Assembly.GetName().Version!.ToString(3);
    public string Title => $"Wrestling Sim {Number}";
    public string Version => _data.Engine == null ? $"Version {Number}" : $"Version {Number}, engine rules {_data.Engine.Config.RulesVersion}";
    public bool HasProblem => Problem != null;

    public MainViewModel(GameData data, Action quit)
    {
        (_data, _quit, _problem) = (data, quit, data.Problem);
        _screen = new MenuViewModel(this);
    }

    public bool CanStart => _data.Problem == null;
    public void NewGame() => Screen = new NewGameViewModel(_data.Catalog!, code => Play(Career.Create(_data.Saves, _data.Scenario, code, _data.ShowRules!, _data.Engine!)), ShowMenu);
    public void LoadGame() => Screen = new LoadGameViewModel(_data.Saves, s => { if (s.Today != null) Play(Career.Open(s.Path, _data.ShowRules!, _data.Engine!, _data.Scenario)); else OpenSingle(SaveGame.Open(s.Path, _data.Catalog!)); }, ShowMenu);
    public void MatchTest() => Screen = new MatchTestViewModel(_data.Engine!, _data.World!, ShowMenu);

    /// <summary>The promotion's main screen. Everything in a game starts here and comes back here.</summary>
    public void Play(Career game)
    {
        string home = $"{game.Promotion.Code} main screen";
        void Hub() => Screen = new HubViewModel(game, s => Show(s, Hub, home), Calendar, ShowMenu,
        [
            new("Titles", "Champions, belts and their history", new RelayCommand(() => Screen = new TitlesViewModel(game, Hub))),
            new("Tag Teams", "Partners, experience and finishers", new RelayCommand(() => Screen = new TeamsViewModel(game, Hub))),
            new("Stables", "Members and leaders", new RelayCommand(() => Screen = new StablesViewModel(game, Hub)))
        ]);
        void Calendar()
        {
            CalendarViewModel calendar = null!;
            void Again() { calendar.Refresh(); Screen = calendar; }
            calendar = new(game, s => { if (s.Finished) Show(s, Again, "Calendar"); else Show(s, Hub, home); }, Hub);
            Screen = calendar;
        }
        void Show(ScheduledShow s, Action back, string backText)
        {
            var show = game.Show(s);
            if (show.Finished) Results(show, back, backText);
            else Book(show, game.Night(s.Info), game.World, Hub, home, game.Refresh);
        }
        Hub();
    }

    /// <summary>A save from version 0.9.3 or older, which holds one show.</summary>
    void OpenSingle(SaveGame game)
    {
        if (game.Finished) Results(game, ShowMenu, "Main menu"); else Book(game, _data.Night(game), _data.World!, ShowMenu, "Main menu", () => { });
    }

    /// <summary>Book a show, hold the meeting, run it and look at the results.</summary>
    void Book(SaveGame game, ShowNight night, WrestlingSim.Data.World world, Action back, string backText, Action ran)
    {
        BookingViewModel booking = null!;
        booking = new(game, night, setup => Screen = new MatchTestViewModel(_data.Engine!, world, () => Screen = booking, card: setup), () => Screen = new MeetingViewModel(booking, () => Screen = booking, () => { ran(); Results(game, back, backText, true); }), back,
            setup => Screen = new AngleEditViewModel(_data.Engine!, world, setup, () => Screen = booking)) { BackText = backText };
        booking.Return = () => Screen = booking;
        Screen = booking;
    }
    void Results(SaveGame game, Action back, string backText, bool live = false) => Screen = new ShowResultViewModel(game.Report!, back, live) { BackText = backText };
    public void ShowMenu() => Screen = new MenuViewModel(this);
    public void Quit() => _quit();
    public void Report(Exception e) => Problem = $"Something went wrong: {e.Message}";

    [RelayCommand] void DismissProblem() => Problem = null;
    /// <summary>Escape always goes one step back.</summary>
    [RelayCommand] void Back() => (Screen as IGoBack)?.GoBack();
}

public sealed partial class MenuViewModel(MainViewModel main) : ObservableObject
{
    bool CanStart => main.CanStart;
    [RelayCommand(CanExecute = nameof(CanStart))] void NewGame() => main.NewGame();
    [RelayCommand(CanExecute = nameof(CanStart))] void LoadGame() => main.LoadGame();
    [RelayCommand(CanExecute = nameof(CanStart))] void MatchTest() => main.MatchTest();
    [RelayCommand] void Quit() => main.Quit();
    public string Version => main.Version;
}
