using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WrestlingSim.Data;
using WrestlingSim.Engine;
using WrestlingSim.Shows;

namespace WrestlingSim.App.ViewModels;

/// <summary>Where an interview or angle goes when it is booked for a show.</summary>
public sealed record AngleSetup(ShowNight Night, ShowCard Card, int Index, string? Key, Action<AnglePlan> Save)
{
    public RosterFilter Filter { get; init; } = new();
}
public sealed record AngleChoice(SegmentType Value, string Label, string Hint);

/// <summary>The people on one side of a segment. Another place appears each time one is filled, up to four.</summary>
public sealed partial class CastViewModel : ObservableObject
{
    readonly List<SlotViewModel> _slots;

    public CastViewModel(ISlotHost host, int size) =>
        _slots = Enumerable.Range(0, size).Select(i => i == 0 ? new SlotViewModel(host, "Drag someone here") : new SlotViewModel(host, "Add another", true)).ToList();

    [ObservableProperty] string _title = "";
    [ObservableProperty] bool _isOpen;
    [ObservableProperty] IReadOnlyList<SlotViewModel> _slotsShown = [];
    public IReadOnlyList<SlotViewModel> All => _slots;
    public List<Worker> Workers => IsOpen ? _slots.Where(s => s.IsFilled).Select(s => s.Worker!).ToList() : [];
    public List<int> Ids => Workers.Select(w => w.Id).ToList();

    public void Fill(IEnumerable<Worker> people)
    {
        var list = people.Take(_slots.Count).ToList();
        for (int i = 0; i < _slots.Count; i++) _slots[i].Worker = i < list.Count ? list[i] : null;
        Tidy();
    }

    /// <summary>Close any gap, and show one empty place after the last person.</summary>
    public void Tidy()
    {
        var people = _slots.Where(s => s.IsFilled).Select(s => s.Worker).ToList();
        for (int i = 0; i < _slots.Count; i++) _slots[i].Worker = i < people.Count ? people[i] : null;
        int shown = Math.Min(_slots.Count, people.Count + 1);
        if (SlotsShown.Count != shown) SlotsShown = _slots.Take(shown).ToList();
    }
}

/// <summary>Book one interview or angle: what happens, who is in it, where, and for how long.</summary>
public sealed partial class AngleEditViewModel : ObservableObject, IGoBack, ISlotHost
{
    readonly MatchEngine _engine;
    readonly World _world;
    readonly AngleSetup _card;
    readonly Action _back;
    bool _busy;

    public RosterViewModel Roster { get; }
    public CastViewModel People { get; }
    public CastViewModel Others { get; }
    public CastViewModel Savers { get; }

    public IReadOnlyList<AngleChoice> Types { get; } =
    [
        new(SegmentType.Promo, "Promo", "Someone takes the microphone alone. Charisma decides how well it goes."),
        new(SegmentType.Interview, "Interview", "Someone answers questions. The interviewer helps a weak talker, and holds a great one back a little."),
        new(SegmentType.Confrontation, "Argument on the microphones", "Two sides argue. The weaker talker matters most, and the feud heats up."),
        new(SegmentType.Challenge, "Challenge", "Someone asks for a match. The person challenged doesn't have to be there."),
        new(SegmentType.ContractSigning, "Contract signing", "Both sides sign for a match. It needs time, and builds the feud a lot."),
        new(SegmentType.Interruption, "Interruption", "Someone comes out while another person is talking. It works best when they have a reason."),
        new(SegmentType.StareDown, "Stare-down", "No words. It is all about how big the names are."),
        new(SegmentType.Handshake, "Handshake", "A sign of respect, which cools a feud down."),
        new(SegmentType.Entrance, "Special entrance", "A big moment for one person or team."),
        new(SegmentType.Attack, "Attack", "One side beats up the other. The victim starts any later match tonight hurt, unless they fight back or are saved."),
        new(SegmentType.Brawl, "Brawl", "Both sides fight until they are pulled apart. Exciting, but it tires the crowd."),
        new(SegmentType.Betrayal, "Betrayal", "Someone turns on a partner or friend. It means the most when they were close."),
        new(SegmentType.Alliance, "Alliance", "Someone joins forces with another person or team."),
        new(SegmentType.Celebration, "Celebration", "Someone enjoys the moment. Calm, and easy on the crowd."),
        new(SegmentType.Tantrum, "Tantrum", "Someone loses their temper.")
    ];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Hint))] AngleChoice _type;
    public string Hint => Type.Hint;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(InRing))] bool _isBackstage;
    public bool InRing { get => !IsBackstage; set { if (value) IsBackstage = false; } }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ForTonight))] bool _forLater;
    public bool ForTonight { get => !ForLater; set { if (value) ForLater = false; } }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(MinutesText))] double _minutes = 5;
    public string MinutesText => MatchWords.Mins(Minutes);
    public string RoomText => _engine.Room(Type.Value) is var (from, to) ? $"Works best at {from:F0} to {to:F0} minutes" : "";
    public IReadOnlyList<ResponseChoice> Responses { get; } = [new(PostResponse.Nobody, "Nobody stops it"), new(PostResponse.Officials, "Officials break it up"), new(PostResponse.FightsBack, "The victim fights back"), new(PostResponse.Save, "Someone makes the save"), new(PostResponse.FakeSave, "Someone fakes a save, then joins in")];
    [ObservableProperty] ResponseChoice _response;

    public bool IsChallenge => Type.Value == SegmentType.Challenge;
    public bool HasResponse => MatchEngine.HasResponse(Type.Value);

    [ObservableProperty, NotifyPropertyChangedFor(nameof(NoCardNotes))] IReadOnlyList<string> _cardNotes = [];
    public bool NoCardNotes => CardNotes.Count == 0 && IsReady;
    [ObservableProperty] string _cardTime = "";
    /// <summary>What the road agent expects from this segment on this card.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasGuess))] string _guess = "";
    public bool HasGuess => Guess != "";
    public string Heading => $"{(_card.Key == null ? "New interview or angle" : $"Segment {_card.Index + 1}")}, {_card.Night.Show.Name}";
    public bool IsReady => Plan().Missing() == null;
    public string MissingText => Plan().Missing() is { } m ? m + "." : "";
    public string SaveText => IsReady ? "Save to card" : "Save unfinished";
    public bool CanSave => Slots.Any(s => s.IsFilled);

    public AngleEditViewModel(MatchEngine engine, World world, AngleSetup card, Action back)
    {
        (_engine, _world, _card, _back) = (engine, world, card, back);
        Roster = new RosterViewModel(world, card.Night.Show.Promotion, card.Card.Segments.Where(s => s.Key != card.Key).SelectMany(s => s.Everyone).ToHashSet(), "Picked", card.Filter, card.Night.History) { Picked = Add, GroupPicked = AddGroup };
        People = new(this, 4) { IsOpen = true }; Others = new(this, 4); Savers = new(this, 2);
        (_type, _response) = (Types[0], Responses[0]);
        if (card.Key is { } key && card.Card[key].Angle is { } p)
        {
            _busy = true;
            (Type, IsBackstage, ForLater, Minutes, Response) = (Types.First(t => t.Value == p.Type), p.Backstage, p.ForLater, p.Minutes, Responses.First(r => r.Value == p.Response));
            IEnumerable<Worker> Get(List<int> ids) => ids.Where(id => id != 0).Select(world.Person);
            People.Fill(Get(p.People)); Others.Fill(Get(p.Others)); Savers.Fill(Get(p.Savers));
            _busy = false;
        }
        Changed();
        ActivateNext();
    }

    IEnumerable<CastViewModel> Casts => [People, Others, Savers];
    IEnumerable<SlotViewModel> Slots => Casts.Where(c => c.IsOpen).SelectMany(c => c.SlotsShown);

    public AnglePlan Plan() => new()
    {
        Type = Type.Value, Backstage = IsBackstage, Minutes = Math.Round(Minutes), People = People.Ids, Others = Others.Ids, Response = HasResponse ? Response.Value : PostResponse.Nobody, Savers = Savers.Ids, ForLater = IsChallenge && ForLater
    };

    // ----- People -----
    public void Activate(SlotViewModel slot)
    {
        foreach (var s in Slots) s.IsActive = s == slot;
        if (slot.Worker != null) Roster.Shown = Roster.Row(slot.Worker);
    }

    /// <summary>The next place that has to be filled, or else the next optional one on the first side.</summary>
    void ActivateNext()
    {
        var next = Slots.FirstOrDefault(s => !s.IsFilled && !s.Optional);
        foreach (var s in Casts.SelectMany(c => c.All)) s.IsActive = s == next;
    }

    void Add(WrestlerRow? row)
    {
        if (row == null) return;
        Roster.Shown = row;
        if (!row.InMatch && Slots.FirstOrDefault(s => s.IsActive) is { } slot) Drop(row.Worker, slot);
    }

    public void Drop(Worker worker, SlotViewModel target)
    {
        var from = Slots.FirstOrDefault(s => s.Worker?.Id == worker.Id);
        Roster.Shown = Roster.Row(worker);
        if (from == target) return;
        if (from != null) from.Worker = target.Worker;
        target.Worker = worker;
        Changed();
        ActivateNext();
    }

    /// <summary>Everyone in the group joins the side it was dropped on, as far as there is room.</summary>
    public void DropGroup(IReadOnlyList<Worker> people, SlotViewModel target)
    {
        var cast = Casts.First(c => c.All.Contains(target));
        foreach (var c in Casts.Where(c => c != cast)) foreach (var s in c.All) if (people.Any(p => p.Id == s.Worker?.Id)) s.Worker = null;
        cast.Fill(cast.All.Where(s => s.IsFilled).Select(s => s.Worker!).Concat(people).DistinctBy(w => w.Id));
        Roster.Shown = Roster.Row(people[0]);
        Changed();
        ActivateNext();
    }

    void AddGroup(IReadOnlyList<Worker> people) => DropGroup(people, Slots.FirstOrDefault(s => s.IsActive) ?? Slots.FirstOrDefault(s => !s.IsFilled) ?? People.All[0]);

    public void Remove(SlotViewModel slot)
    {
        if (slot.Worker == null) return;
        slot.Worker = null;
        Changed();
        ActivateNext();
    }

    // ----- Keeping the screen up to date -----
    partial void OnTypeChanged(AngleChoice value) { Changed(); ActivateNext(); }
    partial void OnIsBackstageChanged(bool value) => Changed();
    partial void OnForLaterChanged(bool value) => Changed();
    partial void OnMinutesChanged(double value) => Changed();
    partial void OnResponseChanged(ResponseChoice value) { Changed(); ActivateNext(); }

    void Changed()
    {
        if (_busy || Type == null || Response == null) return;
        _busy = true;
        var t = Type.Value;
        People.Title = MatchWords.LeadTitle(t);
        Others.Title = MatchWords.OtherTitle(t);
        Open(Others, MatchEngine.NeedsOther(t) || MatchEngine.MayHaveOther(t));
        Savers.Title = Response.Value == PostResponse.FakeSave ? "Who fakes the save" : "Who makes the save";
        Open(Savers, HasResponse && Response.Value is PostResponse.Save or PostResponse.FakeSave);
        foreach (var c in Casts) c.Tidy();
        Roster.MarkBooked(Slots.Where(s => s.IsFilled).Select(s => s.Worker!.Id).ToHashSet());
        Roster.KeyRatings = MatchEngine.Talks(t) ? ["Charisma"] : MatchEngine.Fights(t) ? ["Brawling", "Selling"] : ["Over"];
        ReadCard();
        _busy = false;
        foreach (var n in new[] { nameof(IsChallenge), nameof(HasResponse), nameof(RoomText), nameof(IsReady), nameof(MissingText), nameof(SaveText), nameof(CanSave), nameof(NoCardNotes) }) OnPropertyChanged(n);
        SaveToCardCommand.NotifyCanExecuteChanged();
    }

    static void Open(CastViewModel c, bool open)
    {
        if (c.IsOpen && !open) c.Fill([]);
        c.IsOpen = open;
    }

    void ReadCard()
    {
        var plan = Plan();
        var trial = _card.Key is { } key ? _card.Card.Replace(key, plan) : _card.Card.Insert(_card.Index, plan);
        double left = _card.Night.Show.Minutes - trial.Minutes;
        CardTime = $"This segment takes {MatchWords.Mins(plan.Minutes)}. The show then has {(left >= 0 ? $"{MatchWords.Mins(left)} left" : $"{MatchWords.Mins(-left)} too many")} of {_card.Night.Show.Minutes:F0}.";
        string start = $"Segment {_card.Index + 1}: ", at = trial.Segments[_card.Index].Key;
        Guess = CardCheck.Guesses(_card.Night, trial).GetValueOrDefault(at, "");
        CardNotes = CardCheck.Read(_card.Night, trial).Where(n => n.Key == at && !n.Stops).Select(n => n.Text.StartsWith(start) ? MatchWords.Capital(n.Text[start.Length..]) : n.Text).ToList();
    }

    [RelayCommand(CanExecute = nameof(CanSave))] void SaveToCard() => _card.Save(Plan());
    [RelayCommand] void ClearAll() { foreach (var c in Casts) c.Fill([]); Changed(); ActivateNext(); }
    [RelayCommand] public void GoBack() => _back();
}
