using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WrestlingSim.Data;
using WrestlingSim.Engine;
using WrestlingSim.Shows;

namespace WrestlingSim.App.ViewModels;

public sealed record StatLine(string Name, double Value, bool IsKey);

/// <summary>A line in the list: one person, or the name of a team or stable.</summary>
public abstract class RosterRow : ObservableObject
{
    /// <summary>Everyone this line stands for. Dragging or double-clicking it picks all of them.</summary>
    public abstract IReadOnlyList<WrestlerRow> People { get; }
}

public sealed partial class WrestlerRow(Worker worker, string home, bool wrestles) : RosterRow
{
    public Worker Worker { get; } = worker;
    public string Name => Worker.Name;
    public string Home { get; } = home;
    /// <summary>Managers and other non-wrestlers can get involved, but never wrestle.</summary>
    public bool Wrestles { get; } = wrestles;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Tag))] bool _inMatch;
    /// <summary>In another segment of the show being booked.</summary>
    public bool OnCard { get; init; }
    public string InText { get; init; } = "In match";
    /// <summary>The first day they can wrestle again.</summary>
    public DateOnly? Back { get; init; }
    public string Tag => Back != null ? "Hurt" : OnCard ? "On card" : Home != "" ? Home : !Wrestles ? Worker.PositionName : "";
    public override IReadOnlyList<WrestlerRow> People => [this];
}

/// <summary>A tag team or stable, shown above its members.</summary>
public sealed class GroupRow(string name, IReadOnlyList<WrestlerRow> people, bool isStable) : RosterRow
{
    public string Name => name;
    public bool IsStable => isStable;
    public string Tag => isStable ? $"{people.Count} people" : "";
    public string Tip => $"Drag or double-click to pick {(isStable ? "as many as there is room for" : "the whole team")}";
    public override IReadOnlyList<WrestlerRow> People => people;
}

/// <summary>Someone under their team or stable. The same person can be listed under several.</summary>
public sealed class MemberRow(WrestlerRow person, bool leads) : RosterRow
{
    public WrestlerRow Person => person;
    public bool Leads => leads;
    public override IReadOnlyList<WrestlerRow> People => [person];
}

public enum RosterView { Everyone, MainEvent, Midcard, LowCard, Managers, Teams, Stables }

/// <summary>What the booker last chose to see. One of these is kept for a whole show, so the choice is still there in the next match.</summary>
public sealed class RosterFilter
{
    public RosterView View { get; set; }
    public bool? Women { get; set; }
    public bool? Heroes { get; set; }
    public string Order { get; set; } = RosterViewModel.Orders[0];
    public bool OnlyFree { get; set; }
}

public sealed partial class RosterChip(RosterView view, string label, string tip, RosterViewModel roster) : ObservableObject
{
    public RosterView View => view;
    public string Label => label;
    public string Tip => tip;
    [ObservableProperty] bool _isOn;
    [RelayCommand] void Choose() => roster.Show(view);
}

/// <summary>The searchable list of wrestlers, and the profile of the one being looked at.</summary>
public sealed partial class RosterViewModel : ObservableObject
{
    public const string Everyone = "All promotions", FreeAgents = "Free agents";
    const string NoHome = "Free agent";
    public static IReadOnlyList<string> Orders { get; } = ["A to Z", "Most popular"];
    readonly List<WrestlerRow> _all;
    readonly Dictionary<int, WrestlerRow> _byId;
    readonly World _world;
    readonly RosterFilter _filter;
    readonly ILookup<int, string> _groupNames;

    public IReadOnlyList<string> Promotions { get; }
    public IReadOnlyList<RosterChip> Chips { get; }

    [ObservableProperty] string _search = "";
    [ObservableProperty] string _promotion = Everyone;
    // Each pair is one choice with two buttons: pressing one lets go of the other, and pressing it again lets go of both.
    public bool Men { get => _filter.Women == false; set => Kind(() => _filter.Women = value ? false : null); }
    public bool Women { get => _filter.Women == true; set => Kind(() => _filter.Women = value ? true : null); }
    public bool Heroes { get => _filter.Heroes == true; set => Kind(() => _filter.Heroes = value ? true : null); }
    public bool Villains { get => _filter.Heroes == false; set => Kind(() => _filter.Heroes = value ? false : null); }
    void Kind(Action change)
    {
        if (_quiet) return;
        _quiet = true;
        change();
        foreach (var n in new[] { nameof(Men), nameof(Women), nameof(Heroes), nameof(Villains) }) OnPropertyChanged(n);
        _quiet = false;
        Refresh();
    }
    [ObservableProperty] string _order = Orders[0];
    [ObservableProperty] bool _onlyFree;
    /// <summary>Everyone the filters let through, each person once.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NothingFound), nameof(CountText))] IReadOnlyList<WrestlerRow> _matches = [];
    /// <summary>The same people as they are listed, with a heading above each team or stable when those are being shown.</summary>
    [ObservableProperty] IReadOnlyList<RosterRow> _rows = [];
    [ObservableProperty] RosterRow? _highlighted;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasShown), nameof(Name), nameof(Line), nameof(Stats), nameof(Character), nameof(Traits), nameof(Ties), nameof(HasTies), nameof(Form))] WrestlerRow? _shown;

    /// <summary>Ratings the chosen match rewards. They stand out in the profile.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Stats))] IReadOnlyList<string> _keyRatings = [];

    /// <param name="only">Show one promotion's people, without anyone still in training. Everybody when null.</param>
    /// <param name="onCard">Who is already booked elsewhere on the card.</param>
    /// <param name="inText">What to call someone who is in the segment being booked.</param>
    /// <param name="filter">The filters to start with. Changes are written back to it.</param>
    public RosterViewModel(World world, string? only = null, IReadOnlySet<int>? onCard = null, string inText = "In match", RosterFilter? filter = null, NightHistory? history = null)
    {
        (_world, _filter, _only, HasPromotions, HasForm) = (world, filter ?? new(), only, only == null, history != null);
        var home = world.Rosters.Concat(world.TalentRosters).SelectMany(r => r.Value.Select(w => (w.Id, r.Key))).ToDictionary(x => x.Id, x => x.Key);
        var people = only == null ? world.Workers.Values.Concat(world.Talent.Values) : world.Rosters[only].Where(w => w.Position != 7).Concat(world.TalentRosters.GetValueOrDefault(only) ?? []);
        _all = people.OrderBy(w => w.Name, StringComparer.OrdinalIgnoreCase)
            .Select(w => new WrestlerRow(w, only == null ? home.GetValueOrDefault(w.Id, NoHome) : "", world.Workers.ContainsKey(w.Id)) { OnCard = onCard?.Contains(w.Id) == true, InText = inText, Back = history?.Out.TryGetValue(w.Id, out var back) == true ? back : null }).ToList();
        _byId = _all.ToDictionary(r => r.Worker.Id);
        _groupNames = world.Teams.Concat(world.Stables).SelectMany(g => g.Members.Select(id => (id, g.Name))).ToLookup(x => x.id, x => x.Name);
        Promotions = [Everyone, .. world.Rosters.OrderByDescending(r => r.Value.Count).Select(r => r.Key), FreeAgents];
        Chips =
        [
            new(RosterView.Everyone, "All", "Everyone, with every filter off", this), new(RosterView.MainEvent, "Main event", "Main eventers", this), new(RosterView.Midcard, "Midcard", "Upper midcarders and midcarders", this), new(RosterView.LowCard, "Low card", "Lower midcarders, openers and jobbers", this),
            new(RosterView.Managers, "Managers", "Managers and others who don't wrestle", this), new(RosterView.Teams, "Tag teams", "Every team, ready to pick as one", this), new(RosterView.Stables, "Stables", "Every stable and its members", this)
        ];
        (_order, _onlyFree) = (_filter.Order, _filter.OnlyFree);
        Refresh();
        Shown = Matches.FirstOrDefault() ?? _all.FirstOrDefault();
    }

    readonly string? _only;
    bool _quiet;
    /// <summary>Called when someone is double-clicked, or chosen with Enter.</summary>
    public Action<WrestlerRow?>? Picked { get; set; }
    /// <summary>Called when a whole team or stable is chosen the same way.</summary>
    public Action<IReadOnlyList<Worker>>? GroupPicked { get; set; }
    public bool HasPromotions { get; }
    /// <summary>Only a card has people who are booked elsewhere tonight.</summary>
    public bool HasCard => !HasPromotions;
    public IReadOnlyList<WrestlerRow> All => _all;
    public WrestlerRow Row(Worker w) => _byId[w.Id];
    public bool NothingFound => Matches.Count == 0;
    public string CountText => $"{Matches.Count}";
    public bool HasShown => Shown != null;

    public void MarkBooked(IReadOnlySet<int> ids)
    {
        foreach (var r in _all) r.InMatch = ids.Contains(r.Worker.Id);
    }

    public void Pick(RosterRow? row)
    {
        if (row is GroupRow g) GroupPicked?.Invoke(g.People.Select(p => p.Worker).ToList());
        else if (row != null) Picked?.Invoke(row.People[0]);
    }

    /// <summary>Choose what to list. "All" also turns every other filter off.</summary>
    public void Show(RosterView view)
    {
        _filter.View = view;
        if (view == RosterView.Everyone)
        {
            _quiet = true;
            (Search, Promotion, OnlyFree) = ("", Everyone, false);
            _quiet = false;
            Kind(() => (_filter.Women, _filter.Heroes) = (null, null));
        }
        Refresh();
    }

    // ----- The profile -----
    /// <summary>People carry their form from show to show, so it is worth seeing.</summary>
    public bool HasForm { get; }
    public string Form => Shown?.Worker is { } w ? (Shown.Back is { } back ? $"Hurt until {ShowInfo.ShortDate(back)}. " : "") + $"{(w.Fatigue >= 38 ? "Exhausted" : w.Fatigue >= 22 ? "Tired" : w.Fatigue >= 12 ? "A little tired" : "Rested")}, morale {w.Morale:F0}, momentum {(w.Momentum >= .15 ? "high" : w.Momentum <= -.15 ? "low" : "steady")}" : "";
    public string Name => Shown?.Name ?? "";
    public string Line => Shown?.Worker is { } w ? (w.PositionName == "" ? "" : w.PositionName + ", ") + $"{w.Age}, {w.WeightClass.ToLowerInvariant()}, {w.Disposition.ToLowerInvariant()}, {(Shown.Home == NoHome ? "free agent" : _only ?? Shown.Home)}" : "";
    public string Character => Shown?.Worker is { } w ? $"Work ethic {Engine.Character.Word(w.WorkEthic)}, professionalism {Engine.Character.Word(w.Professionalism)}" : "";
    public string Traits => Shown?.Worker is { } w && (w.CreativeControl ? w.Traits.Order().Prepend("Creative control") : w.Traits.Order()).ToList() is { Count: > 0 } t ? string.Join(", ", t) : "No special traits";
    public IReadOnlyList<StatLine> Stats => Shown?.Worker is not { } w ? [] :
        new[] { ("Over", w.Over), ("Charisma", w.Charisma), ("Brawling", w.Brawling), ("Technical", w.Technical), ("Speed", w.Speed), ("Stiffness", w.Stiffness), ("Selling", w.Selling), ("Attitude", w.Attitude), ("Behaviour", w.Behaviour) }
            .Select(x => new StatLine(x.Item1, Math.Round(x.Item2), KeyRatings.Contains(x.Item1))).ToList();

    /// <summary>Teams, stables, friends and enemies who are in this list, so a partner or an opponent with a story is easy to find.</summary>
    public string Ties
    {
        get
        {
            if (Shown?.Worker is not { } w) return "";
            string Names(IEnumerable<string> n) => MatchWords.Few(n.ToList(), 3);
            var bonds = _all.Where(r => r.Worker.Id != w.Id).Select(r => (r.Name, r.Worker.Over, Bond: _world.BondOf(w, r.Worker))).Where(x => x.Bond != Bond.None).OrderByDescending(x => x.Over).ToList();
            var groups = _world.Teams.Where(g => g.Members.Contains(w.Id) && g.Members.All(_byId.ContainsKey)).Concat(_world.Stables.Where(g => g.Members.Contains(w.Id))).Select(g => g.Name).Distinct().ToList();
            var parts = new List<string>();
            if (groups.Count > 0) parts.Add(MatchWords.Stop($"In {Names(groups)}"));
            if (bonds.Where(x => x.Bond is Bond.Friends or Bond.Loyal or Bond.Family or Bond.Couple).Select(x => x.Name).ToList() is { Count: > 0 } friends) parts.Add(MatchWords.Stop($"Close to {Names(friends)}"));
            if (bonds.Where(x => x.Bond == Bond.Enemies).Select(x => x.Name).ToList() is { Count: > 0 } enemies) parts.Add(MatchWords.Stop($"Can't stand {Names(enemies)}"));
            return string.Join(" ", parts);
        }
    }
    public bool HasTies => Ties != "";

    // ----- The filters -----
    partial void OnSearchChanged(string value) => Refresh();
    partial void OnPromotionChanged(string value) => Refresh();
    partial void OnOrderChanged(string value) { _filter.Order = value; Refresh(); }
    partial void OnOnlyFreeChanged(bool value) { _filter.OnlyFree = value; Refresh(); }
    partial void OnHighlightedChanged(RosterRow? value) { if (value != null) Shown = value.People.Contains(Shown) ? Shown : value.People[0]; }

    static bool InView(WrestlerRow r, RosterView view) => view switch
    {
        RosterView.MainEvent => r.Wrestles && r.Worker.Position == 1, RosterView.Midcard => r.Wrestles && r.Worker.Position is 2 or 3, RosterView.LowCard => r.Wrestles && r.Worker.Position is not (1 or 2 or 3), RosterView.Managers => !r.Wrestles, _ => true
    };

    bool Fits(WrestlerRow r) => (Promotion == Everyone || r.Home == (Promotion == FreeAgents ? NoHome : Promotion))
        && (_filter.Women is not { } women || r.Worker.IsWoman == women) && (_filter.Heroes is not { } heroes || r.Worker.Disposition == (heroes ? "Face" : "Heel")) && !(OnlyFree && r.OnCard);

    void Refresh()
    {
        if (_quiet) return;
        var view = _filter.View;
        foreach (var c in Chips) c.IsOn = c.View == view;
        string text = (Search ?? "").Trim();
        bool Has(string name) => name.Contains(text, StringComparison.OrdinalIgnoreCase);
        bool popular = Order == Orders[1];
        if (view is RosterView.Teams or RosterView.Stables)
        {
            bool stables = view == RosterView.Stables;
            // A team needs both of its members here. A stable is still a stable when someone is missing.
            var groups = (stables ? _world.Stables : _world.Teams.Where(t => t.Active)).Select(g => (Group: g, People: g.Members.Where(_byId.ContainsKey).Select(id => _byId[id]).ToList()))
                .Where(g => g.People.Count > 1 && (stables || g.People.Count == g.Group.Members.Count))
                .Select(g => (g.Group, Head: new GroupRow(g.Group.Name, g.People, stables), People: g.People.Where(Fits).Where(p => text == "" || Has(g.Group.Name) || Has(p.Name)).ToList()))
                .Where(g => g.People.Count > 0 && (stables || g.Head.People.All(Fits))).ToList();
            if (popular) groups = groups.OrderByDescending(g => g.Head.People.Average(p => p.Worker.Over)).ToList();
            Rows = groups.SelectMany(g => (stables ? (popular ? g.People.OrderByDescending(p => p.Worker.Over) : g.People.AsEnumerable()) : g.Head.People).Select(p => (RosterRow)new MemberRow(p, p.Worker.Id == g.Group.Leader)).Prepend(g.Head)).ToList();
            Matches = groups.SelectMany(g => stables ? g.People : g.Head.People).Distinct().ToList();
            return;
        }
        var found = _all.Where(r => InView(r, view) && Fits(r) && (text == "" || Has(r.Name) || _groupNames[r.Worker.Id].Any(Has)));
        // A search puts the biggest names first, and people found by their team after those found by name. Browsing is alphabetical unless the booker says otherwise.
        Matches = (text != "" ? found.OrderByDescending(r => Has(r.Name)).ThenByDescending(r => r.Worker.Over) : popular ? found.OrderByDescending(r => r.Worker.Over) : found).ToList();
        Rows = Matches;
    }
}
