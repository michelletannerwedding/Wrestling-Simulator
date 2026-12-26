using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WrestlingSim.Data;
using WrestlingSim.Engine;
using WrestlingSim.Shows;
using Belting = WrestlingSim.Shows.Titles;

namespace WrestlingSim.App.ViewModels;

public sealed record FinishChoice(Finish Value, string Label);
public sealed record InterferenceChoice(InterferenceKind Value, string Label);
public sealed record PurposeChoice(Purpose Value, string Label);
public sealed record RecentChoice(int Value, string Label);
public sealed record InstructionChoice(Instruction Value, string Label);
public sealed record ResponseChoice(PostResponse Value, string Label);
public sealed record OpenerChoice(PreScene Value, string Label);
/// <summary>A belt that can be on the line, or none.</summary>
public sealed record BeltChoice(int? Id, string Label);
/// <summary>Which side an opener is about. -1 means everyone.</summary>
public sealed record WhoChoice(int Side, string Label);
/// <summary>Where a match goes when it is booked for a show instead of tested.</summary>
public sealed record CardSetup(ShowNight Night, ShowCard Card, int Index, string? Key, Action<MatchPlan> Save)
{
    public RosterFilter Filter { get; init; } = new();
}

/// <summary>Book one match from the line-up to what happens after the bell, then see how it rates.</summary>
public sealed partial class MatchTestViewModel : ObservableObject, IGoBack, ISlotHost
{
    readonly MatchEngine _engine;
    readonly World _world;
    readonly MatchRunner _runner;
    MatchWords Words => _runner.Words;
    readonly Action _back;
    readonly string _session;
    readonly Random _random = new();
    int _run;
    bool _busy;

    public RosterViewModel Roster { get; }
    public IReadOnlyList<MatchStyle> Styles { get; }
    public IReadOnlyList<string> MatchTypes { get; }
    public HelperGroup Guests { get; }
    public HelperGroup Interferers { get; }
    public HelperGroup RunIns { get; }
    public HelperGroup Savers { get; }

    [ObservableProperty] MatchStyle _style;
    [ObservableProperty] IReadOnlyList<SideViewModel> _sides = [];
    [ObservableProperty] string _matchType = "Standard";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(MinutesText))] double _minutes = 12;

    public IReadOnlyList<OpenerChoice> Openers { get; } =
    [
        new(PreScene.None, "Nothing, straight to the match"), new(PreScene.Interview, "An in-ring interview"), new(PreScene.Promo, "Someone takes the microphone alone"), new(PreScene.WarOfWords, "They argue on the microphones"),
        new(PreScene.OpenChallenge, "An open challenge"), new(PreScene.ContractSigning, "A contract signing"), new(PreScene.StareDown, "They stare each other down"), new(PreScene.Handshake, "They shake hands"),
        new(PreScene.Entrance, "A special entrance"), new(PreScene.Attack, "An attack before the bell"), new(PreScene.Brawl, "They brawl before the bell"), new(PreScene.RunInConfronts, "Someone new comes out to confront them"),
        new(PreScene.RunInAttacks, "Someone new attacks before the bell"), new(PreScene.RunInWatches, "Someone new watches from ringside")
    ];
    [ObservableProperty] OpenerChoice? _opener;
    [ObservableProperty] IReadOnlyList<WhoChoice> _whos = [];
    [ObservableProperty] WhoChoice? _who;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PreMinutesText))] double _preMinutes = 3;

    [ObservableProperty] IReadOnlyList<FinishChoice> _finishes = [];
    [ObservableProperty] FinishChoice? _ending;
    [ObservableProperty] IReadOnlyList<InterferenceChoice> _interferences = [];
    [ObservableProperty] InterferenceChoice? _interference;

    [ObservableProperty] IReadOnlyList<SceneChoice> _scenes = [];
    [ObservableProperty] SceneChoice? _scene;
    [ObservableProperty] IReadOnlyList<ResponseChoice> _responses = [];
    [ObservableProperty] ResponseChoice? _response;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PostMinutesText))] double _postMinutes = 2;

    // What the match is for, and how they should work it. Only choices that make sense for this match are offered.
    [ObservableProperty] IReadOnlyList<PurposeChoice> _purposes = [];
    [ObservableProperty] PurposeChoice? _purpose;
    [ObservableProperty] IReadOnlyList<InstructionChoice> _instructions = [];
    [ObservableProperty] InstructionChoice? _instruction;
    partial void OnPurposeChanged(PurposeChoice? value) => Changed();
    partial void OnInstructionChanged(InstructionChoice? value) => Changed();

    // A no contest wears thin when the same people keep doing it. The game has no history of earlier shows yet, so the booker says how often it happened.
    public IReadOnlyList<RecentChoice> Recents { get; } = [new(0, "None"), new(1, "One"), new(2, "Two"), new(3, "Three or more")];
    [ObservableProperty] RecentChoice _recent;
    partial void OnRecentChanged(RecentChoice value) => Changed();
    public bool IsNoContest => Ending?.Value == Finish.NoContest || HasInterference && Interference?.Value == InterferenceKind.DoubleOut;

    /// <summary>In a longer game the shows are remembered, so there is nothing to ask.</summary>
    public bool AsksRecent => IsNoContest && _card?.Night.History == null;

    void BuildPurposes(bool decided)
    {
        string w = Label(WinningSide.Workers, "the winner");
        List<PurposeChoice> why = [new(Engine.Purpose.None, "Nothing special")];
        if (decided) why.Add(new(Engine.Purpose.Elevate, $"Make {w} look like a bigger star"));
        why.Add(new(Engine.Purpose.BuildFeud, "Build a feud"));
        // On a card the feud itself can't be set yet, so the booker says here that this match is meant to settle it.
        if (Feud.Heat > 0 || IsCard) why.Add(new(Engine.Purpose.EndFeud, "Finish their feud"));
        why.AddRange([new(Engine.Purpose.Showcase, "Show off great wrestling"), new(Engine.Purpose.WarmUp, "Warm up the crowd"), new(Engine.Purpose.CoolDown, "Let the crowd catch its breath")]);
        if (Purpose == null || !Purposes.SequenceEqual(why)) { var keep = Purpose?.Value; Purposes = why; Purpose = why.FirstOrDefault(x => x.Value == keep) ?? why[0]; }
        List<InstructionChoice> how = [new(Engine.Instruction.None, "However they like"), new(Engine.Instruction.BackAndForth, "Even, back and forth")];
        if (decided) how.AddRange([new(Engine.Instruction.DominantWin, "One-sided win"), new(Engine.Instruction.UnderdogComeback, "Underdog comeback"), new(Engine.Instruction.ProtectLoser, "Keep the loser looking strong")]);
        how.AddRange([new(Engine.Instruction.TechnicalShowcase, "Technical showcase"), new(Engine.Instruction.HighFlyingShowcase, "High-flying showcase"), new(Engine.Instruction.WildBrawl, "Wild brawl")]);
        if (Instruction == null || !Instructions.SequenceEqual(how)) { var keep = Instruction?.Value; Instructions = how; Instruction = how.FirstOrDefault(x => x.Value == keep) ?? how[0]; }
    }

    // Effort, and the situation around the match.
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsLight), nameof(IsNormal), nameof(IsMaximum), nameof(EffortText))] EffortLevel _effort = EffortLevel.Normal;
    public bool IsLight { get => Effort == EffortLevel.Light; set { if (value) Effort = EffortLevel.Light; } }
    public bool IsNormal { get => Effort == EffortLevel.Normal; set { if (value) Effort = EffortLevel.Normal; } }
    public bool IsMaximum { get => Effort == EffortLevel.Maximum; set { if (value) Effort = EffortLevel.Maximum; } }
    public IReadOnlyList<LightChoice> LightKinds { get; } = [new(LightKind.TakeItEasy, "Take it easy"), new(LightKind.Comedy, "Comedy"), new(LightKind.Squash, "Squash")];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(EffortText))] LightChoice _light;
    public string EffortText => Effort switch
    {
        EffortLevel.Maximum => "Can lift the match if they are willing, able and fresh. More tiring, with a little more injury risk.",
        EffortLevel.Normal => "A solid, professional match. The safe choice.",
        _ => Light.Value switch
        {
            LightKind.Comedy => "Charisma matters more than wrestling. Easy on the body.",
            LightKind.Squash => "A short, one-sided win. The winner should be a much bigger star.",
            _ => "Saves their energy. The match will be a little worse."
        }
    };
    public IReadOnlyList<Level> Shows { get; }
    [ObservableProperty] Level _show;
    public IReadOnlyList<Level> Titles { get; } = [new("No title", 0), new("A lesser title", 0.5), new("The top title", 1)];
    [ObservableProperty] Level _title;
    public IReadOnlyList<FeudChoice> Feuds { get; } =
        [new("No feud", 0, FeudStage.None), new("A feud just starting", 25, FeudStage.Build), new("A heated feud", 65, FeudStage.Build), new("The final match of a feud", 85, FeudStage.Blowoff)];
    [ObservableProperty] FeudChoice _feud;
    // ----- The belt -----
    /// <summary>The promotion's belts, in a longer game. The match test has none.</summary>
    public IReadOnlyList<BeltChoice> Belts { get; private set; } = [new(null, "No title")];
    public bool HasBelts => Belts.Count > 1;
    [ObservableProperty] BeltChoice? _belt;
    [ObservableProperty] bool _beltOnDq;
    partial void OnBeltOnDqChanged(bool value) => Changed();
    /// <summary>What will happen to the belt, or why it can't be on the line yet.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasBeltText))] string _beltText = "";
    [ObservableProperty] bool _beltTrouble;
    public bool HasBeltText => BeltText != "";
    public bool CanBeDq => Belt?.Id != null && Finishes.Any(f => f.Value == Finish.Disqualification);

    void BuildBelts(int? keep)
    {
        string Who(Belt b) => b.IsVacant ? "vacant" : Label(b.Holders.Select(_world.Person).ToList(), "");
        Belts = [new(null, "No title"), .. (_card?.Night.Belts ?? []).Where(b => b.Status == BeltStatus.Active || b.Id == keep).Select(b => new BeltChoice(b.Id, $"{b.Name} ({Who(b)})"))];
        Belt = Belts.FirstOrDefault(b => b.Id == keep) ?? Belts[0];
    }

    partial void OnBeltChanged(BeltChoice? value)
    {
        // Choosing a belt brings its champion into the match when there is still room.
        if (!_loading && !_busy && value?.Id is { } id && _card!.Night.Belts.First(b => b.Id == id) is { Status: BeltStatus.Active } belt)
        {
            int size = belt.IsTag ? 2 : 1;
            if (LineUp.All(s => !s.IsFilled) && Style.Sides.Any(n => n != size)) Style = Styles.First(s => s.Sides.Length == 2 && s.Sides.All(n => n == size));
            var champions = belt.Holders.Where(_world.Workers.ContainsKey).Select(_world.Person).Where(w => !IsHurt(w)).ToList();
            if (champions.Count == size && champions.All(w => LineUp.All(s => s.Worker?.Id != w.Id)) && Sides.FirstOrDefault(s => s.Slots.Count == size && s.Slots.All(x => !x.IsFilled)) is { } side) DropGroup(champions, side.Slots[0]);
        }
        Changed();
    }

    void ReadBelt()
    {
        (BeltText, BeltTrouble) = ("", false);
        if (Belt?.Id == null || _card == null) return;
        var trial = Trial();
        if (_card.Night.BeltAt(trial, _card.Index) is not { } b) return;
        var plan = Plan();
        if (Belting.Problem(b, plan, _world) is { } wrong) { (BeltText, BeltTrouble) = (wrong, true); return; }
        if (Empty > 0) return;
        var (result, holders) = Belting.Planned(b, plan);
        string who = Label(holders.Select(_world.Person).ToList(), "");
        BeltText = result switch
        {
            TitleResult.Change => $"{who} will be the new {b.Champion}.", TitleResult.Defense => $"{who} will keep the title.", TitleResult.Vacant => "Without a clear winner, the title stays vacant.",
            _ => plan.Decided ? $"{who} will keep the title. {(CanBeDq && !BeltOnDq && !b.Holders.All(plan.Sides[plan.Winner].Contains) ? "It can't change hands on a disqualification, unless you allow it here." : "It won't count as a successful defense.")}" : $"{who} will keep the title, because nobody wins."
        };
    }

    readonly Dictionary<int, TonightViewModel> _tonight = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasTonight))] IReadOnlyList<TonightViewModel> _tonightRows = [];
    public bool HasTonight => TonightRows.Count > 0;
    /// <summary>The road agent's guess at who is up for hard work. It can be wrong.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasAgentHint))] string _agentHint = "";
    public bool HasAgentHint => AgentHint != "";

    [ObservableProperty] bool _backstageOn = true;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasWarning))] string _warning = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasResult), nameof(ShowHint))] ResultCard? _result;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasRefusal), nameof(ShowHint))] Objection? _refusal;

    public MatchTestViewModel(MatchEngine engine, World world, Action back, string? session = null, CardSetup? card = null)
    {
        (_engine, _world, _back, _runner) = (engine, world, back, new(world, engine));
        _session = card?.Night.Seed ?? session ?? Guid.NewGuid().ToString("N");
        _card = card;
        Roster = card == null ? new RosterViewModel(world) : new RosterViewModel(world, card.Night.Show.Promotion, card.Card.Segments.Where(s => s.Key != card.Key).SelectMany(s => s.Everyone).ToHashSet(), filter: card.Filter, history: card.Night.History);
        (Roster.Picked, Roster.GroupPicked) = (Add, AddGroup);
        Guests = new(this); Interferers = new(this); RunIns = new(this); Savers = new(this);
        Styles = engine.Config.MatchStyles;
        MatchTypes = engine.Config.MatchTypes.Where(t => t.Value.Bookable).Select(t => t.Key).ToList();
        _style = Styles[0];
        _opener = Openers[0];
        Shows = engine.Config.Effort.Shows.Select(s => new Level(s.Key, s.Value)).ToList();
        _show = Shows.First(s => s.Label == "Weekly TV"); _light = LightKinds[0]; _title = Titles[0]; _feud = Feuds[0]; _recent = Recents[0];
        _loading = true; BuildBelts(card?.Key is { } at ? card.Card[at].Match?.TitleId : null); _loading = false;
        BuildSides();
        if (card?.Key is { } key && card.Card[key].Match is { } plan) Load(plan);
    }

    // ----- Booking for a show -----
    readonly CardSetup? _card;
    public bool IsCard => _card != null;
    public bool IsTest => _card == null;
    public string Heading => _card == null ? "Test a match" : $"{(_card.Key == null ? "New match" : $"Segment {_card.Index + 1}")}, {_card.Night.Show.Name}";
    public string BackText => _card == null ? "Main menu" : "Cancel";
    /// <summary>What the road agent has to say about this match on this card.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NoCardNotes))] IReadOnlyList<string> _cardNotes = [];
    public bool NoCardNotes => CardNotes.Count == 0;
    [ObservableProperty] string _cardTime = "";
    /// <summary>What the road agent expects from this segment on this card.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasGuess))] string _guess = "";
    public bool HasGuess => Guess != "";
    public string SaveText => CanRun ? "Save to card" : "Save unfinished";
    public bool CanSave => LineUp.Any(s => s.IsFilled);
    [RelayCommand(CanExecute = nameof(CanSave))] void SaveToCard() => _card!.Save(Plan());

    /// <summary>The card as it would be with this match on it.</summary>
    ShowCard Trial() => _card!.Key is { } key ? _card.Card.Replace(key, Plan()) : _card.Card.Insert(_card.Index, Plan());

    void ReadCard()
    {
        var trial = Trial();
        double left = _card!.Night.Show.Minutes - trial.Minutes;
        CardTime = $"This segment takes {MatchWords.Mins(Plan().TotalMinutes)}. The show then has {(left >= 0 ? $"{MatchWords.Mins(left)} left" : $"{MatchWords.Mins(-left)} too many")} of {_card.Night.Show.Minutes:F0}.";
        string start = $"Segment {_card.Index + 1}: ", key = trial.Segments[_card.Index].Key;
        Guess = CardCheck.Guesses(_card.Night, trial).GetValueOrDefault(key, "");
        CardNotes = CardCheck.Read(_card.Night, trial).Where(n => n.Key == key && !n.Stops).Select(n => n.Text.StartsWith(start) ? MatchWords.Capital(n.Text[start.Length..]) : n.Text).ToList();
    }

    /// <summary>Put a saved plan back on screen.</summary>
    void Load(MatchPlan p)
    {
        _loading = true;
        void Fill(IEnumerable<SlotViewModel> slots, List<int> ids) { foreach (var (s, id) in slots.Zip(ids)) s.Worker = id == 0 ? null : _world.Person(id); }
        Belt = Belts.FirstOrDefault(b => b.Id == p.TitleId) ?? Belts[0]; BeltOnDq = p.TitleOnDq;
        Style = Styles.First(s => s.Name == p.Style); MatchType = p.MatchType; Minutes = p.Minutes;
        foreach (var (side, ids) in Sides.Zip(p.Sides)) Fill(side.Slots, ids);
        Sides[p.Winner].Wins = true;
        (Effort, Light) = (p.Effort, LightKinds.First(l => l.Value == p.Light));
        Ending = Finishes.First(f => f.Value == p.Finish); Changed();
        Purpose = Purposes.FirstOrDefault(x => x.Value == p.Purpose) ?? Purposes[0]; Instruction = Instructions.FirstOrDefault(x => x.Value == p.Instruction) ?? Instructions[0]; Recent = Recents[Math.Clamp(p.RecentNoWinner, 0, Recents.Count - 1)];
        Interference = Interferences.FirstOrDefault(i => i.Value == p.Interference) ?? Interferences[0]; Fill(Interferers.Slots, p.Interferers);
        Opener = Openers.First(o => o.Value == p.Opener); Changed(); Who = Whos.FirstOrDefault(w => w.Side == p.OpenerSide) ?? Whos[0]; PreMinutes = p.OpenerMinutes; Fill(Guests.Slots, p.Guests); Changed();
        Scene = Scenes.FirstOrDefault(s => s.Value == p.Scene) ?? Scenes[0]; Response = Responses.First(r => r.Value == p.Response); PostMinutes = p.SceneMinutes; Changed();
        Fill(RunIns.Slots, p.RunIns); Fill(Savers.Slots, p.Savers);
        _loading = false;
        ActivateNext();
        Changed();
    }
    bool _loading;
    public void GoBack() => _back();

    public string MinutesText => MatchWords.Mins(Minutes);
    public string PreMinutesText => MatchWords.Mins(PreMinutes);
    public string PostMinutesText => MatchWords.Mins(PostMinutes);
    public bool HasWarning => Warning != "";
    public bool HasResult => Result != null;
    public bool HasRefusal => Refusal != null;
    public bool ShowHint => Result == null && Refusal == null;
    public bool HasInterference => Ending?.Value == Finish.Interference;
    public bool HasOpener => Opener is { Value: not PreScene.None };
    public bool HasWho => Opener != null && MatchEngine.NeedsWho(Opener.Value);
    public string WhoTitle => Opener?.Value switch
    {
        PreScene.Interview => "Who is interviewed", PreScene.Promo => "Who talks", PreScene.OpenChallenge => "Who makes the challenge", PreScene.Entrance => "Who gets the entrance", PreScene.Attack => "Who attacks", _ => "Who gets attacked"
    };
    public bool HasScene => Scene is { Value: not PostScene.None };
    public bool HasResponse => Scene != null && MatchEngine.IsAttack(Scene.Value);
    public string RunInTitle => Scene?.Value == PostScene.CallOut ? "Who gets called out" : "Who comes out";

    IEnumerable<SlotViewModel> LineUp => Sides.SelectMany(s => s.Slots);
    IEnumerable<HelperGroup> Helpers => [Guests, Interferers, RunIns, Savers];
    /// <summary>Every place on screen, in the order they fill up.</summary>
    IEnumerable<SlotViewModel> Slots => LineUp.Concat(Helpers.Where(h => h.IsOpen).SelectMany(h => h.Slots));
    int Empty => LineUp.Count(s => !s.IsFilled);

    public bool CanRun => Empty == 0 && Ending != null && Slots.All(s => s.IsFilled || s.Optional || Helpers.Any(h => h.Slots[0] == s && h.Slots[1].IsFilled));
    public string Hint => Empty == Style.Wrestlers ? "Drag wrestlers from the list into the match."
        : Empty == 1 ? "Add 1 more wrestler." : Empty > 1 ? $"Add {Empty} more wrestlers."
        : CanRun ? "Ready. Run the match to see how it rates."
        : Guests is { IsOpen: true, Workers.Count: 0 } ? "Add someone to come out before the match."
        : Interferers is { IsOpen: true, Workers.Count: 0 } ? "Add someone to do the interference."
        : RunIns is { IsOpen: true, Workers.Count: 0 } ? "Add someone to come out after the match." : "Add someone to make the save.";

    // ----- Line-up -----
    partial void OnStyleChanged(MatchStyle value) => BuildSides();

    /// <summary>Rebuild the sides for a new style, keeping everyone who still has a place.</summary>
    void BuildSides()
    {
        var before = Sides.Select(s => s.Workers).ToList();
        int winner = Math.Max(0, Sides.ToList().FindIndex(s => s.Wins));
        var sides = Style.Sides.Select((n, i) => new SideViewModel(this, i, n)).ToList();
        var spare = new Queue<Worker>();
        for (int i = 0; i < before.Count; i++)
            for (int k = 0; k < before[i].Count; k++)
                if (i < sides.Count && k < sides[i].Slots.Count) sides[i].Slots[k].Worker = before[i][k]; else spare.Enqueue(before[i][k]);
        foreach (var slot in sides.SelectMany(s => s.Slots).Where(s => !s.IsFilled)) if (spare.TryDequeue(out var w)) slot.Worker = w;
        Sides = sides;
        sides[winner < sides.Count ? winner : 0].Wins = true;
        BuildFinishes();
        ActivateNext();
        Changed();
    }

    public void Activate(SlotViewModel slot)
    {
        foreach (var s in Slots) s.IsActive = s == slot;
        if (slot.Worker != null) Roster.Shown = Roster.Row(slot.Worker);
    }

    void ActivateNext()
    {
        var next = Slots.FirstOrDefault(s => !s.IsFilled && !s.Optional);
        foreach (var s in Slots) s.IsActive = s == next;
    }

    /// <summary>Put a wrestler in the next open place. Someone already booked is only shown, never added twice.</summary>
    public void Add(WrestlerRow? row)
    {
        if (row == null) return;
        Roster.Shown = row;
        if (row.InMatch) return;
        if (row.Back != null) { Notice = StillHurt(row.Worker); return; }
        // A manager goes to the next place for someone outside the match.
        var slot = row.Wrestles ? Slots.FirstOrDefault(s => s.IsActive) : Helpers.Where(h => h.IsOpen).SelectMany(h => h.Slots).FirstOrDefault(s => !s.IsFilled);
        if (slot != null) Drop(row.Worker, slot); else if (!row.Wrestles) Notice = CantWrestle(row.Worker);
    }

    /// <summary>Why the last drop didn't work. Gone after the next change.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasNotice))] string _notice = "";
    public bool HasNotice => Notice != "";
    bool Wrestles(Worker w) => _world.Workers.ContainsKey(w.Id);
    bool IsHurt(Worker w) => Roster.Row(w).Back != null;
    string StillHurt(Worker w) => $"{w.Name} is hurt and can't be in a match before {ShowInfo.ShortDate(Roster.Row(w).Back!.Value)}.";
    static string CantWrestle(Worker w) => $"{w.Name} doesn't wrestle, but can interfere, or come out before or after the match.";

    /// <summary>Drop a team or stable on a side. Its members take the places there, first the one it landed on. A team dropped on a singles match turns it into a tag match.</summary>
    public void DropGroup(IReadOnlyList<Worker> people, SlotViewModel target)
    {
        var who = people.Where(p => !IsHurt(p)).ToList();
        if (who.Count == 0) { Notice = StillHurt(people[0]); return; }
        int at = Sides.ToList().FindIndex(s => s.Slots.Contains(target));
        if (at >= 0)
        {
            who = who.Where(Wrestles).ToList();
            if (who.Count == 0) { Notice = CantWrestle(people[0]); return; }
            if (who.Count == 2 && Style.Sides.All(n => n == 1) && Styles.FirstOrDefault(s => s.Sides.Count() == Sides.Count && s.Sides.All(n => n == 2)) is { } tag) { Style = tag; target = Sides[at].Slots[0]; }
        }
        var places = at >= 0 ? Sides[at].Slots : Helpers.First(h => h.Slots.Contains(target)).Slots;
        // A group that fills the side takes all of it. A smaller one leaves people who are already there alone when it can.
        var order = who.Count >= places.Count ? places.ToList() : places.Where(s => s == target).Concat(places.Where(s => s != target).OrderBy(s => s.IsFilled)).ToList();
        foreach (var s in Slots) if (who.Any(w => w.Id == s.Worker?.Id)) s.Worker = null;
        foreach (var (slot, w) in order.Zip(who)) slot.Worker = w;
        Roster.Shown = Roster.Row(who[0]);
        ActivateNext();
        Changed();
    }

    /// <summary>A double-clicked team goes to the first side with nobody in it, or else to where the next wrestler would go.</summary>
    void AddGroup(IReadOnlyList<Worker> people)
    {
        var target = Sides.FirstOrDefault(s => s.Slots.All(x => !x.IsFilled))?.Slots[0] ?? Slots.FirstOrDefault(s => s.IsActive);
        if (target != null) DropGroup(people, target);
    }

    /// <summary>Drop a wrestler on a place. If they were already somewhere else, the two places swap.</summary>
    public void Drop(Worker worker, SlotViewModel target)
    {
        var from = Slots.FirstOrDefault(s => s.Worker?.Id == worker.Id);
        Roster.Shown = Roster.Row(worker);
        if (from == target) return;
        if (IsHurt(worker)) { Notice = StillHurt(worker); return; }
        if (LineUp.Contains(target) && !Wrestles(worker)) { Notice = CantWrestle(worker); return; }
        if (from != null) from.Worker = target.Worker is { } swap && LineUp.Contains(from) && !Wrestles(swap) ? null : target.Worker;
        target.Worker = worker;
        ActivateNext();
        Changed();
    }

    public void Remove(SlotViewModel slot)
    {
        if (slot.Worker == null) return;
        slot.Worker = null;
        Activate(slot);
        Changed();
    }

    [RelayCommand]
    void ClearAll()
    {
        foreach (var s in Slots) s.Worker = null;
        ActivateNext();
        Changed();
    }

    /// <summary>Fill the empty places at random from the wrestlers in the list, or from everyone if the list is too short.</summary>
    [RelayCommand]
    void FillRest()
    {
        var open = Slots.Where(s => !s.IsFilled && !s.Optional).ToList();
        var pool = Roster.Matches.Where(r => !r.InMatch && r.Wrestles && r.Back == null).OrderBy(_ => _random.Next()).ToList();
        if (pool.Count < open.Count) pool.AddRange(Roster.All.Where(r => !r.InMatch && r.Wrestles && r.Back == null && !pool.Contains(r)).OrderBy(_ => _random.Next()).ToList());
        foreach (var (slot, row) in open.Zip(pool)) slot.Worker = row.Worker;
        ActivateNext();
        Changed();
    }

    public void WinnerChosen(SideViewModel side)
    {
        foreach (var s in Sides) if (s != side) s.Wins = false;
        Changed();
    }

    /// <summary>Bring everything that depends on the booking up to date. A result always belongs to what is on screen, so any change clears it.</summary>
    void Changed()
    {
        if (_busy || Sides.Count == 0) return;
        _busy = true;
        Notice = "";
        BuildWhos();
        Open(Guests, Opener != null && MatchEngine.NeedsGuest(Opener.Value));
        BuildInterferences();
        bool decided = Ending?.Value is not (Finish.Draw or Finish.NoContest) && !(HasInterference && Interference?.Value == InterferenceKind.DoubleOut);
        foreach (var s in Sides) s.CanWin = decided;
        BuildPurposes(decided);
        Open(Interferers, HasInterference);
        BuildScenes();
        Open(RunIns, Scene != null && MatchEngine.NeedsRunIn(Scene.Value));
        Open(Savers, Scene != null && Response != null && MatchEngine.NeedsSaver(Scene.Value, Response.Value));
        if (!Slots.Any(s => s.IsActive && (!s.IsFilled || s.Optional))) ActivateNext();
        var booked = Slots.Where(s => s.IsFilled).Select(s => s.Worker!.Id).ToHashSet();
        Roster.MarkBooked(booked);
        bool special = !_engine.Config.MatchTypes[MatchType].Core;
        foreach (var s in LineUp) s.Suit = special && s.Worker != null ? _engine.Suits(s.Worker, MatchType) : null;
        BuildTonight();
        Warning = IsTest && BackstageOn && Empty == 0 ? WarningText() : "";
        AgentHint = BackstageOn && Empty == 0 && Effort == EffortLevel.Maximum ? HintText() : "";
        Result = null; Refusal = null;
        if (IsCard && !_loading && Ending != null) { ReadBelt(); ReadCard(); }
        _busy = false;
        foreach (var n in new[] { nameof(Hint), nameof(CanRun), nameof(SaveText), nameof(CanSave), nameof(Rewards), nameof(HasOpener), nameof(HasWho), nameof(WhoTitle), nameof(HasInterference), nameof(IsNoContest), nameof(AsksRecent), nameof(HasScene), nameof(HasResponse), nameof(RunInTitle), nameof(CanBeDq) }) OnPropertyChanged(n);
        RunMatchCommand.NotifyCanExecuteChanged(); SaveToCardCommand.NotifyCanExecuteChanged();
    }

    static void Open(HelperGroup g, bool open)
    {
        if (g.IsOpen && !open) foreach (var s in g.Slots) s.Worker = null;
        g.IsOpen = open;
    }

    // ----- Rules and ending -----
    partial void OnMatchTypeChanged(string value)
    {
        BuildFinishes();
        Roster.KeyRatings = _engine.Config.MatchTypes[value].KeyRatings;
        Changed();
    }
    partial void OnMinutesChanged(double value) => Changed();
    partial void OnOpenerChanged(OpenerChoice? value) => Changed();
    partial void OnWhoChanged(WhoChoice? value) => Changed();
    partial void OnPreMinutesChanged(double value) => Changed();
    partial void OnEndingChanged(FinishChoice? value) => Changed();
    partial void OnInterferenceChanged(InterferenceChoice? value) => Changed();
    partial void OnSceneChanged(SceneChoice? value) => Changed();
    partial void OnResponseChanged(ResponseChoice? value) => Changed();
    partial void OnPostMinutesChanged(double value) => Changed();
    partial void OnBackstageOnChanged(bool value) => Changed();
    partial void OnEffortChanged(EffortLevel value) => Changed();
    partial void OnLightChanged(LightChoice value) => Changed();
    partial void OnShowChanged(Level value) => Changed();
    partial void OnTitleChanged(Level value) => Changed();
    partial void OnFeudChanged(FeudChoice value) => Changed();

    /// <summary>Which ratings the chosen match rewards, in words.</summary>
    public string Rewards => _engine.Config.MatchTypes[MatchType].KeyRatings is { Count: > 0 } k
        ? $"Rewards {MatchWords.Join(k.Select(x => x.ToLowerInvariant()).ToList())}" : "Rewards all-round ability";

    void BuildFinishes()
    {
        var keep = Ending?.Value ?? Finish.Clean;
        string clean = _engine.Config.MatchTypes[MatchType].CleanLabel ?? "Clean pin or submission";
        List<FinishChoice> all = [new(Finish.Clean, clean), new(Finish.Cheating, "Win by cheating"), new(Finish.Interference, "Interference"),
            new(Finish.Disqualification, "Win by disqualification"), new(Finish.Draw, "Time-limit draw"), new(Finish.NoContest, "No contest")];
        Finishes = all.Where(f => _engine.Allows(MatchType, Style.Sides.Length, f.Value)).ToList();
        Ending = Finishes.FirstOrDefault(f => f.Value == keep) ?? Finishes[0];
    }

    int WinnerIndex => Math.Max(0, Sides.ToList().FindIndex(s => s.Wins));
    SideViewModel WinningSide => Sides.FirstOrDefault(s => s.Wins) ?? Sides[0];
    string Label(IReadOnlyList<Worker> side, string empty) => side.Count == 0 ? empty : Words.SideName(side);

    /// <summary>One choice for each side, and "both" when an interview can include everyone.</summary>
    void BuildWhos()
    {
        var all = Sides.Select((s, i) => new WhoChoice(i, Label(s.Workers, s.Title))).ToList();
        if (Opener != null && MatchEngine.CanBeEveryone(Opener.Value)) all.Add(new(-1, Sides.Count == 2 ? "Both of them" : "All of them"));
        if (Who != null && Whos.SequenceEqual(all)) return;
        int? keep = Who?.Side;
        Whos = all;
        Who = all.FirstOrDefault(x => x.Side == keep) ?? all[0];
    }

    void BuildInterferences()
    {
        string w = Label(WinningSide.Workers, "the winner");
        var losers = Sides.Where(s => !s.Wins).ToList();
        string l = losers.Count == 1 ? Label(losers[0].Workers, "the loser") : "the others";
        List<InterferenceChoice> all = [new(InterferenceKind.Helps, $"Costs {l} the match")];
        all.Add(new(InterferenceKind.Backfires, $"Backfires, and {w} {(WinningSide.Slots.Count > 1 ? "win" : "wins")}"));
        if (_engine.Allows(MatchType, Sides.Count, Finish.Disqualification))
        {
            all.Add(new(InterferenceKind.CausesDq, $"Attacks {w}, so {l} {(losers[0].Slots.Count > 1 ? "are" : "is")} disqualified"));
            all.Add(new(InterferenceKind.DoubleOut, "Attacks everyone, both sides disqualified"));
        }
        var keep = Interference?.Value;
        if (Interferences.SequenceEqual(all) && Interference != null) return;
        Interferences = all;
        Interference = all.FirstOrDefault(x => x.Value == keep) ?? all[0];
    }

    /// <summary>Offer only scenes that make sense for this ending, using real names.</summary>
    void BuildScenes()
    {
        var all = Words.Scenes(Sides.Select(s => new SideOnScreen(s.Workers, s.Slots.Count, s.Title)).ToList(), WinnerIndex, Sides[0].CanWin, HasInterference ? Interference?.Value ?? InterferenceKind.Helps : null, Interferers.Workers);
        var keep = Scene?.Value;
        if (Scene == null || !Scenes.SequenceEqual(all))
        {
            Scenes = all;
            Scene = all.FirstOrDefault(x => x.Value == keep) ?? all[0];
        }
        if (Responses.Count == 0)
        {
            Responses = [new(PostResponse.Nobody, "Nobody stops it"), new(PostResponse.Officials, "Officials break it up"), new(PostResponse.FightsBack, "The victim fights back"),
                new(PostResponse.Save, "Someone makes the save"), new(PostResponse.FakeSave, "Someone fakes a save, then joins in")];
            Response = Responses[0];
        }
    }

    // ----- Running the match -----
    static List<int> Ids(IEnumerable<SlotViewModel> slots) => slots.Select(s => s.Worker?.Id ?? 0).ToList();
    static List<int> Ids(HelperGroup g) => g.IsOpen ? g.Workers.Select(w => w.Id).ToList() : [];

    /// <summary>What is on screen, as a plan that can be saved or run.</summary>
    public MatchPlan Plan(bool insist = false) => new()
    {
        Style = Style.Name, MatchType = MatchType, Minutes = Math.Round(Minutes), Sides = Sides.Select(s => Ids(s.Slots)).ToList(), Winner = WinnerIndex,
        Finish = Ending!.Value, Interference = Interference?.Value ?? InterferenceKind.Helps, Interferers = Ids(Interferers), Effort = Effort, Light = Light.Value,
        TitlePrestige = Title.Value, TitleId = Belt?.Id, TitleOnDq = Belt?.Id != null && BeltOnDq, FeudHeat = Feud.Heat, FeudStage = Feud.Stage,
        Opener = Opener?.Value ?? PreScene.None, OpenerSide = Who?.Side ?? 0, OpenerMinutes = Math.Round(PreMinutes), Guests = Ids(Guests),
        Scene = Scene?.Value ?? PostScene.None, Response = HasResponse ? Response!.Value : PostResponse.Nobody, SceneMinutes = Math.Round(PostMinutes), RunIns = Ids(RunIns), Savers = Ids(Savers),
        Purpose = Purpose?.Value ?? Engine.Purpose.None, Instruction = Instruction?.Value ?? Engine.Instruction.None, RecentNoWinner = IsNoContest ? Recent.Value : 0, Insist = insist
    };

    MatchContext Context(Luck luck) => new()
    {
        Luck = luck, Seed = _session, Personalities = BackstageOn, ShowImportance = Show.Value, Tonight = w => _tonight.TryGetValue(w.Id, out var t) ? t.Apply(w) : w
    };
    MatchContext Context() => _card is { } c ? c.Night.Context(Trial(), c.Index) : Context(new Luck(_session, "test", "0", _engine.Config.Dice));

    /// <summary>One row for everyone in the match. Settings are kept if someone is moved, and forgotten when they leave.</summary>
    void BuildTonight()
    {
        var booked = LineUp.Where(s => s.IsFilled).Select(s => s.Worker!).ToList();
        foreach (int gone in _tonight.Keys.Where(id => booked.All(w => w.Id != id)).ToList()) _tonight.Remove(gone);
        foreach (var w in booked) if (!_tonight.ContainsKey(w.Id)) _tonight[w.Id] = new(w, Changed);
        var rows = booked.Select(w => _tonight[w.Id]).ToList();
        if (!rows.SequenceEqual(TonightRows)) TonightRows = rows;
    }

    /// <summary>Clear out the test settings and go back to an ordinary night.</summary>
    [RelayCommand]
    void OrdinaryNight()
    {
        _busy = true;
        Title = Titles[0]; Feud = Feuds[0];
        foreach (var t in _tonight.Values) (t.Mood, t.Energy, t.AskedTooOften) = (TonightViewModel.Moods[2], TonightViewModel.Energies[0], false);
        _busy = false;
        Changed();
    }

    string HintText()
    {
        var bk = _runner.Build(Plan(), Context());
        double top = _world.TopOver[_runner.Home(bk.Everyone)];
        var guess = bk.Everyone.Select(w => (w.Name, Lean: _engine.Willing(bk, w, top).Score - _engine.Config.Effort.DemandMaximum + 5 * new Luck(_session, "agent", $"{w.Id}", "1").Normal("hint", 2))).ToList();
        string Say(IEnumerable<string> names, string text) => names.ToList() is { Count: > 0 } n ? $" {(n.Count > 4 ? $"{n.Count} of them" : MatchWords.Join(n))} {text}." : "";
        return "Road agent:" + Say(guess.Where(g => g.Lean >= 4).Select(g => g.Name), "should be up for it") + Say(guess.Where(g => g.Lean is < 4 and >= -8).Select(g => g.Name), "could go either way") + Say(guess.Where(g => g.Lean < -8).Select(g => g.Name), "won't like it");
    }

    string WarningText()
    {
        var risks = _runner.Risks(Plan(), Context()).Where(r => r.Chance >= 0.08).Take(2);
        return string.Join(" ", risks.Select(MatchWords.RiskText));
    }

    [RelayCommand] void Back() => _back();
    [RelayCommand(CanExecute = nameof(CanRun))] void RunMatch() => Run(false);

    /// <summary>After a refusal: change the winner to the person who refused.</summary>
    [RelayCommand]
    void LetThemWin()
    {
        if (_refuser == null) return;
        Sides.First(s => s.Workers.Any(w => w.Id == _refuser.Id)).Wins = true;
        Run(false);
    }

    /// <summary>After a refusal: keep the winner, but let the loser save face.</summary>
    [RelayCommand]
    void ProtectThem()
    {
        Ending = Finishes.First(f => f.Value == Finish.Cheating);
        Run(false);
    }

    [RelayCommand] void OrderThem() => Run(true);

    Worker? _refuser;

    void Run(bool insist)
    {
        Refusal = null; Result = null;
        // Each run is a new night, so luck and moods differ a little every time.
        var night = _runner.Run(Plan(insist), Context(new Luck(_session, "test", $"{++_run}", _engine.Config.Dice)));
        Refusal = night.Objection;
        _refuser = night.Objection?.Worker;
        if (night.Objection == null) Result = night.Card;
    }
}
