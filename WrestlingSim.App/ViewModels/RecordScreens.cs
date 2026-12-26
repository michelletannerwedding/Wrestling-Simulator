using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WrestlingSim.Engine;
using WrestlingSim.Shows;

namespace WrestlingSim.App.ViewModels;

/// <summary>A choice in a list, with what it stands for.</summary>
public sealed record Pick<T>(T Value, string Label)
{
    public override string ToString() => Label;
}
/// <summary>One line of history: when, what, and a detail that can be empty.</summary>
public sealed record PastRow(string When, string What, string Detail);

/// <summary>A question that has to be answered before something changes. It can also ask for a name, or for one of a few answers.</summary>
public sealed partial class Prompt(string title, string text, string yes, Func<string, string?> act, Action close, string? start = null, IReadOnlyList<string>? choices = null, string choiceLabel = "") : ObservableObject
{
    public string Title => title;
    public string Text => text;
    public string YesText => yes;
    public bool HasInput => start != null && choices == null;
    public bool HasChoices => choices != null;
    public IReadOnlyList<string> Choices => choices ?? [];
    public string ChoiceLabel => choiceLabel;
    [ObservableProperty] string _input = start ?? "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasProblem))] string _problem = "";
    public bool HasProblem => Problem != "";
    [RelayCommand]
    void Yes()
    {
        Problem = act(Input ?? "") ?? "";
        if (Problem == "") close();
    }
    [RelayCommand] void No() => close();
}

/// <summary>What the three record screens have in common: a list on the left, one thing being looked at, and questions before anything changes.</summary>
public abstract partial class RecordsViewModel(Career game, Action back) : ObservableObject, IGoBack
{
    protected Career Game => game;
    public string Promotion => game.Promotion.Name;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasPrompt))] Prompt? _prompt;
    public bool HasPrompt => Prompt != null;
    /// <summary>The form for something new is open.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsLooking))] bool _isCreating;
    public bool IsLooking => !IsCreating;
    /// <summary>The History half of the screen, instead of the Overview. It stays when something else is picked from the list.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsOverview))] bool _isHistory;
    public bool IsOverview => !IsHistory;
    [RelayCommand] void ShowOverview() => IsHistory = false;
    [RelayCommand] void ShowHistory() => IsHistory = true;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasCreateProblem))] string _createProblem = "";
    public bool HasCreateProblem => CreateProblem != "";

    protected abstract void Refresh();
    /// <summary>Do it, then read everything again.</summary>
    string? Then(string? problem) { if (problem == null) Refresh(); return problem; }
    protected void Ask(string title, string text, string yes, Func<string?> act) => Prompt = new(title, text, yes, _ => Then(act()), () => Prompt = null);
    protected void AskName(string title, string text, string yes, string start, Func<string, string?> act) => Prompt = new(title, text, yes, x => Then(act(x)), () => Prompt = null, start);
    protected void AskWhich(string title, string text, string yes, string label, IReadOnlyList<string> choices, string start, Func<string, string?> act) => Prompt = new(title, text, yes, x => Then(act(x)), () => Prompt = null, start, choices, label);
    protected void Do(string? problem) => Then(problem);
    protected void Made(string? problem)
    {
        CreateProblem = problem ?? "";
        if (problem != null) return;
        IsCreating = false;
        Refresh();
    }

    protected string Name(int id) => game.World.Person(id).Name;
    protected string Names(IEnumerable<int> ids) { var who = ids.Select(game.World.Person).ToList(); return game.World.TeamName(who) ?? MatchWords.Join(who.Select(w => w.Name).ToList()); }
    protected const string Before = "Before game start";
    protected static string When(DateOnly? d) => d?.ToString("MMM d, yyyy", CultureInfo.InvariantCulture) ?? "???";
    protected static string Whole(double x) => Math.Round(x).ToString("F0", CultureInfo.InvariantCulture);
    protected static string Count(int n, string one) => $"{n} {one}{(n == 1 ? "" : "s")}";
    /// <summary>Everyone the player can put in a team or stable, by name.</summary>
    protected IEnumerable<Worker> Wrestlers => game.World.Rosters[game.Promotion.Code].Where(w => w.Position != 7).OrderBy(w => w.Name, StringComparer.OrdinalIgnoreCase);
    protected bool IsHere(int id) => game.World.Rosters[game.Promotion.Code].Concat(game.World.TalentRosters.GetValueOrDefault(game.Promotion.Code) ?? []).Any(w => w.Id == id);

    [RelayCommand] void CloseForm() => IsCreating = false;
    /// <summary>Escape closes a question or a form first.</summary>
    [RelayCommand] public void GoBack() { if (HasPrompt) Prompt = null; else if (IsCreating) IsCreating = false; else back(); }
}

// ----- Championships -----

public sealed record BeltRow(Belt Belt, string Champion, bool IsLate = false)
{
    public string Name => Belt.Name;
    public string Image => Belt.Image.ToString("F0", CultureInfo.InvariantCulture);
    public string Tag => Belt.Status != BeltStatus.Active ? Belt.Status.ToString() : IsLate ? Belt.IsMain ? "Main title, needs a defense" : "Needs a defense" : Belt.IsMain ? "Main title" : "";
    public bool HasTag => Tag != "";
    public bool IsOff => Belt.Status == BeltStatus.Retired;
}
public sealed record ReignRow(string Champion, string Won, string Lost, string Days, string Defenses, string How);

public sealed partial class TitlesViewModel : RecordsViewModel
{
    [ObservableProperty] IReadOnlyList<BeltRow> _rows = [];
    [ObservableProperty] BeltRow? _chosen;

    public TitlesViewModel(Career game, Action back) : base(game, back) => Refresh();

    protected override void Refresh()
    {
        int? keep = Chosen?.Belt.Id;
        Rows = Game.Belts.Select(b => new BeltRow(b, b.IsVacant ? "Vacant" : Names(b.Holders), b.Due < Game.Today)).ToList();
        Chosen = Rows.FirstOrDefault(r => r.Belt.Id == keep) ?? Rows.FirstOrDefault();
        if (Rows.Count == 0) OnChosenChanged(null);
    }

    Belt? B => Chosen?.Belt;
    [ObservableProperty] IReadOnlyList<ReignRow> _reigns = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasPast))] IReadOnlyList<PastRow> _past = [];
    public bool HasPast => Past.Count > 0;
    partial void OnChosenChanged(BeltRow? value)
    {
        if (value != null)
        {
            var all = Game.Reigns(value.Belt.Id);
            Reigns = all.Select(r => new ReignRow(Names(r.Holders), r.Won == null ? Before : When(r.Won), r.IsNow ? "Now" : When(r.Lost), Length(r), $"{r.Defenses}", r.WonShow == "" ? r.WonHow : $"{r.WonHow}, {r.WonShow}")).ToList();
            var best = Game.RecordsOf(all);
            Records = all.Count == 0 ? [] :
            [
                new("Longest reign", best.Longest is { } l && Length(l) is not "???" and var days ? $"{Names(l.Holders)}, {days.ToLowerInvariant()} days" : "Too early to say"),
                new("Most reigns", $"{Names(best.MostReignsBy)}, {best.MostReigns}"),
                new("Most defenses in one reign", best.MostDefenses is { Defenses: > 0 } m ? $"{Names(m.Holders)}, {m.Defenses}" : "None yet"),
                new("Different champions", $"{best.Champions}")
            ];
            Facts = Now(value.Belt, all);
            // The weekly notes would fill the whole list, so only the latest few are shown.
            int form = 0;
            Past = Game.TitleEvents(value.Belt.Id).Where(e => e.IsPublic || ++form <= 3).Take(20).Select(e => new PastRow(When(e.Date), e.Kind, (e.Note == "" ? "" : e.Note + ". ") + (e.Before == e.After ? "" : $"Image {e.Before:F1} to {e.After:F1}"))).ToList();
        }
        OnPropertyChanged("");
    }

    /// <summary>Days as champion. When it began before the game, only the days the game has seen are known.</summary>
    string Length(Reign r) => r.Length(Game.Start, Game.Today) switch { (0, true) => "???", (var d, true) => $"At least {d}", var (d, _) => $"{d}" };
    [ObservableProperty] IReadOnlyList<Fact> _facts = [];
    [ObservableProperty] IReadOnlyList<Fact> _records = [];
    IReadOnlyList<Fact> Now(Belt b, IReadOnlyList<Reign> all)
    {
        if (b.Status == BeltStatus.Retired) return [];
        var facts = new List<Fact>();
        if (all.FirstOrDefault(r => r.Id == b.Reign) is { } now)
        {
            facts.Add(new("Won", now.Won == null ? Before : $"{When(now.Won)}{(now.WonShow == "" ? "" : $", {now.WonShow}")}"));
            facts.Add(new("Length", now.Won == null ? Length(now) is "???" ? "Not known" : $"{Length(now)} days" : Count(now.Length(Game.Start, Game.Today).Days, "day")));
            facts.Add(new("Successful defenses", $"{now.Defenses}{(now.Won == null ? " in this game" : "")}"));
            facts.Add(new("Earlier reigns", all.Count(r => r.Id != now.Id && r.Holders.Order().SequenceEqual(now.Holders.Order())) is > 0 and var n ? $"{n}" : "None on record"));
        }
        facts.Add(new("Last on the line", b.LastMatch is { } last ? When(last) : "Not in this game yet"));
        if (b.Due is { } due) facts.Add(new("Expected again by", due >= Game.Today ? When(due) : $"{When(due)}. It is overdue."));
        return facts;
    }
    public bool IsLate => Chosen?.IsLate == true;
    public string LateText => $"Nobody has been given a shot at this title for too long, so it loses {Game.TitleRules.Idle:0.#} image a week until it is on the line again.";

    public bool HasChosen => B != null;
    public string TitleName => B?.Name ?? "";
    public string Limits => B == null ? "" : $"{(B.IsTag ? "Tag team title. " : "")}{(B.LightweightsOnly ? "Lightweights only" : "No weight limit")}, {B.Gender switch { "Male" => "men only", "Female" => "women only", _ => "no gender limit" }}.";
    public string State => Chosen?.Tag ?? "";
    public bool HasState => State != "";
    public string Champion => Chosen?.Champion ?? "";
    public string ChampionLine => B switch
    {
        null => "", { Status: BeltStatus.Retired } => "This title is retired. Its history is kept, and you can bring it back.", { IsVacant: true } => "Book a match for it to crown a champion.",
        { Won: { } won } when won == Game.Today => "New champion today.", { Won: null } => "Champion since before the game began.", var b => $"Champion since {When(b.Won)}."
    };
    public double Image => B?.Image ?? 0;
    public string ImageText => Whole(Image);
    public string Expects => B is { Status: not BeltStatus.Retired } b ? $"Fans expect its matches to rate about {Whole(Game.TitleRules.Expects(b))}." : "";
    /// <summary>How the belt and its champion compare, because that decides who helps whom.</summary>
    public string Compare
    {
        get
        {
            if (B is not { IsVacant: false, Status: not BeltStatus.Retired } b) return "";
            double over = b.Holders.Average(id => Game.World.Person(id).Over);
            string who = b.IsTag ? "champions'" : "champion's";
            return over >= b.Image ? $"The {who} popularity is {Whole(over)}, so they are a bigger name than the title. That helps its image whenever a title match is as good as fans expect." : $"The {who} popularity is {Whole(over)}. The title is bigger, so winning good title matches makes them more popular.";
        }
    }
    public bool HasCompare => Compare != "";
    public bool HasExpects => Expects != "";
    public bool HasReigns => Reigns.Count > 0;
    public bool IsActive => B?.Status == BeltStatus.Active;
    public bool IsSuspended => B?.Status == BeltStatus.Suspended;
    public bool IsRetired => B?.Status == BeltStatus.Retired;
    public bool InUse => B != null && !IsRetired;
    public bool CanVacate => InUse && B is { IsVacant: false };
    public bool CanBeMain => InUse && B is { IsMain: false };

    string Cost(double points) => $"Its image drops by {Math.Min(points, Image):F0}, from {Whole(Image)} to {Whole(Math.Max(0, Image - points))}.";
    [RelayCommand] void Rename() { if (B is { } b) AskName($"Rename {b.Name}", $"{Cost(Game.TitleRules.Rename)} The champion and the history stay.", "Rename it", b.Name, x => Game.RenameBelt(b.Id, x)); }
    [RelayCommand] void Suspend() { if (B is { } b) Ask($"Suspend {b.Name}?", $"{Cost(Game.TitleRules.Suspend)} {(b.IsVacant ? "It" : $"{Names(b.Holders)} {(b.IsTag ? "keep" : "keeps")} it, but it")} can't be on the line until you bring it back.", "Suspend it", () => Game.SuspendBelt(b.Id)); }
    [RelayCommand] void EndSuspension() { if (B is { } b) Ask($"End the suspension of {b.Name}?", b.IsVacant ? "It is still vacant, and can be on the line again." : $"{Names(b.Holders)} {(b.IsTag ? "are" : "is")} still champion{(b.IsTag ? "s" : "")}, and it can be on the line again.", "End it", () => Game.ReturnBelt(b.Id)); }
    [RelayCommand] void Vacate() { if (B is { } b) Ask($"Vacate {b.Name}?", $"{Cost(Game.TitleRules.Vacate)} {Names(b.Holders)} {(b.IsTag ? "give" : "gives")} it up today, and the reign ends.", "Vacate it", () => Game.VacateBelt(b.Id)); }
    [RelayCommand] void Retire() { if (B is { } b) Ask($"Retire {b.Name}?", $"{Cost(Game.TitleRules.Retire)} {(b.IsVacant ? "" : "The reign ends today. ")}Its history is kept, and you can bring it back later.", "Retire it", () => Game.RetireBelt(b.Id)); }
    [RelayCommand] void Reinstate() { if (B is { } b) Ask($"Bring back {b.Name}?", $"It returns with the image it has now, {Whole(b.Image)}, and is vacant until a match crowns a champion.", "Bring it back", () => Game.ReinstateBelt(b.Id)); }
    [RelayCommand] void MakeMain() { if (B is { } b) Ask($"Make {b.Name} the main title?", $"{(Game.Belts.FirstOrDefault(x => x.IsMain) is { } old ? $"{old.Name} stops being the main title. " : "")}Fans expect more from the main title, and it lifts its champion more.", "Make it the main title", () => Game.MakeMain(b.Id)); }

    // ----- A new one -----
    public static IReadOnlyList<Pick<bool>> Kinds { get; } = [new(false, "Singles title"), new(true, "Tag team title")];
    public static IReadOnlyList<Pick<bool>> Weights { get; } = [new(false, "Any weight"), new(true, "Lightweights only")];
    public static IReadOnlyList<Pick<string?>> Genders { get; } = [new(null, "Men and women"), new("Male", "Men only"), new("Female", "Women only")];
    [ObservableProperty] string _newName = "";
    partial void OnNewNameChanged(string value) => CreateProblem = "";
    [ObservableProperty] Pick<bool> _newKind = Kinds[0];
    [ObservableProperty] Pick<bool> _newWeight = Weights[0];
    [ObservableProperty] Pick<string?> _newGender = Genders[0];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NewImageText))] double _newImage = 1;
    public string NewImageText => Whole(NewImage);
    public double MostImage => Math.Max(1, Math.Round(Game.MostForNew));
    public string MostText => $"It can start at {MostImage:F0} at most, the same as your lowest title. Good matches do the rest.";
    [RelayCommand]
    void New()
    {
        (NewName, NewKind, NewWeight, NewGender, CreateProblem) = ("", Kinds[0], Weights[0], Genders[0], "");
        OnPropertyChanged(nameof(MostImage)); OnPropertyChanged(nameof(MostText));
        NewImage = MostImage;
        IsCreating = true;
    }
    [RelayCommand]
    void Create()
    {
        string name = NewName.Trim();
        Made(Game.CreateBelt(name, NewKind.Value, Math.Round(NewImage), NewWeight.Value, NewGender.Value));
        if (IsLooking) Chosen = Rows.FirstOrDefault(r => r.Name == name) ?? Chosen;
    }
}

// ----- Tag teams -----

public sealed record TeamRow(Team Team, string Members, string Tag)
{
    public string Name => Team.Name;
    public string Experience => Team.Experience.ToString("F0", CultureInfo.InvariantCulture);
    public bool HasTag => Tag != "";
}

public sealed partial class TeamsViewModel : RecordsViewModel
{
    /// <summary>EWR's two filters, and one for teams that are over.</summary>
    [ObservableProperty] bool _activeOnly = true;
    [ObservableProperty] bool _wholeOnly = true;
    [ObservableProperty] bool _withSplit;
    partial void OnActiveOnlyChanged(bool value) => Refresh();
    partial void OnWholeOnlyChanged(bool value) => Refresh();
    partial void OnWithSplitChanged(bool value) => Refresh();
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CountText))] IReadOnlyList<TeamRow> _rows = [];
    [ObservableProperty] TeamRow? _chosen;
    public string CountText => $"{Rows.Count} shown";

    public TeamsViewModel(Career game, Action back) : base(game, back) => Refresh();

    protected override void Refresh() => Show(Chosen?.Team.Id);
    void Show(int? keep)
    {
        static string Key(string n) => n.StartsWith("The ") ? n[4..] : n;
        Rows = Game.Teams.Where(t => t.Members.All(Game.World.Knows)).Where(t => WholeOnly ? t.Members.All(IsHere) : t.Members.Any(IsHere))
            .Where(t => t.Status == TeamStatus.Active || t.Status == TeamStatus.Inactive && !ActiveOnly || t.Status == TeamStatus.Split && WithSplit)
            .OrderBy(t => Key(t.Name), StringComparer.OrdinalIgnoreCase).Select(t => new TeamRow(t, $"{Name(t.A)} and {Name(t.B)}", t.Status == TeamStatus.Active ? "" : t.Status.ToString())).ToList();
        Chosen = Rows.FirstOrDefault(r => r.Team.Id == keep) ?? Rows.FirstOrDefault();
        if (Rows.Count == 0) OnChosenChanged(null);
    }

    Team? T => Chosen?.Team;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasPast))] IReadOnlyList<PastRow> _past = [];
    public bool HasPast => Past.Count > 0;
    partial void OnChosenChanged(TeamRow? value)
    {
        if (value?.Team is { } t)
        {
            var events = Game.TeamEvents(t.Id);
            var held = Game.ReignsOf(t.Members);
            var did = Game.RecordOf(t.A, t.B);
            Past = events.Select(e => new PastRow(When(e.Date), e.Kind, e.Reason == "" ? e.Note : $"{e.Reason}{(e.Note == "" ? "" : $". {e.Note}")}")).Concat(held.Select(r => new PastRow(r.Won == null ? Before : When(r.Won), $"{r.TitleName} Champions", r.IsNow ? "Still champions" : $"Until {When(r.Lost)}. {r.LostHow}"))).ToList();
            var split = t.Status == TeamStatus.Split ? events.FirstOrDefault(e => e.Kind == "Split") : null;
            Facts =
            [
                new("Formed", events.LastOrDefault(e => e.Kind == "Formed") is { } f ? When(f.Date) : Before),
                .. split == null ? (Fact[])[] : [new Fact("Split", $"{When(split.Date)}. {(split.Reason == "" ? "No reason given" : split.Reason)}")],
                new("Matches in this game", did.Matches == 0 ? "None yet" : $"{did.Matches}: {did.Won} won, {did.Lost} lost{(did.NoWinner > 0 ? $", {did.NoWinner} without a winner" : "")}"),
                new("Titles held together", held.Count == 0 ? "None on record" : string.Join(", ", held.GroupBy(r => r.TitleName).Select(g => g.Key + (g.Count() > 1 ? $" ({g.Count()} times)" : ""))))
            ];
            var think = Game.ImpressionOf(t.A, t.B);
            ChemistryWords = think == null ? "Nobody has seen them team yet, so nobody knows how well they fit together." : think.Words + ".";
            ChemistrySure = think == null ? "Every match as a pair tells the staff more." : $"The staff's confidence in that is {think.Confidence}. {(think.Confidence == "high" ? "They can still be wrong." : "More matches as a pair will tell.")}";
            (FinisherName, FinisherStyle) = (t.Finisher ?? "", Styles.FirstOrDefault(s => s.Value == t.Style) ?? Styles[0]);
        }
        OnPropertyChanged("");
    }

    [ObservableProperty] IReadOnlyList<Fact> _facts = [];
    /// <summary>What the staff thinks of how they fit together. The real number is never shown, because nobody in the game knows it.</summary>
    [ObservableProperty] string _chemistryWords = "";
    [ObservableProperty] string _chemistrySure = "";
    public bool HasChosen => T != null;
    public string TeamName => T?.Name ?? "";
    public string State => Chosen?.Tag ?? "";
    public bool HasState => State != "";
    public IReadOnlyList<Fact> Members => T?.Members.Select(id => { var w = Game.World.Person(id); return new Fact(w.Name, $"Popularity {Whole(w.Over)}, {w.Disposition.ToLowerInvariant()}{(IsHere(id) ? "" : ", not under contract here")}"); }).ToList() ?? [];
    public double Experience => T?.Experience ?? 0;
    public string ExperienceText => Whole(Experience);
    public string ExperienceWord => Experience switch { >= 80 => "They know each other's every move.", >= 50 => "A well-drilled team.", >= 30 => "They work together well.", >= 15 => "They are getting used to each other.", _ => "Still new together. Every match as a pair adds 1." };
    public bool NotSplit => T is { Status: not TeamStatus.Split };
    public bool IsSplit => T is { Status: TeamStatus.Split };
    public bool Active { get => T?.Status == TeamStatus.Active; set { if (T is { Status: not TeamStatus.Split } t && value != Active) Do(Game.SetActive(t.Id, value)); } }

    // The finisher
    public static IReadOnlyList<Pick<string?>> Styles { get; } = [new(null, "Style not set"), new("Impact", "Impact (brawling)"), new("Top Rope", "Top rope (speed)"), new("Submission", "Submission (technical)")];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(FinisherChanged))] string _finisherName = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(FinisherChanged), nameof(Suits))] Pick<string?> _finisherStyle = Styles[0];
    public bool FinisherChanged => T is { Status: not TeamStatus.Split } t && ((FinisherName ?? "").Trim() != (t.Finisher ?? "") || FinisherStyle?.Value != t.Style);
    /// <summary>What the style is worth for these two.</summary>
    public string Suits => T == null ? "" : Fit(FinisherStyle?.Value, T.Members);
    string Fit(string? style, IReadOnlyList<int> who)
    {
        if (style == null) return "Choose a style that suits both of them and it adds up to 3 points to the ending of their matches.";
        double points = Game.Partners?.Finisher(style, who.Select(Game.World.Person).ToList()) ?? 0;
        return points switch { >= 2 => $"It suits them very well, and adds {points:F1} points to the ending of their matches.", >= 1 => $"It suits them, and adds {points:F1} points to the ending of their matches.", >= .1 => $"It suits them a little, and adds {points:F1} points to the ending of their matches.", _ => "It doesn't really suit them, so it adds nothing. It does no harm either." };
    }
    [RelayCommand] void SaveFinisher() { if (T is { } t) Do(Game.SetFinisher(t.Id, FinisherName, FinisherStyle?.Value)); }

    [RelayCommand] void Rename() { if (T is { } t) AskName($"Rename {t.Name}", "The old name is kept in their history.", "Rename them", t.Name, x => Game.RenameTeam(t.Id, x)); }
    [RelayCommand] void Split() { if (T is { } t) AskWhich($"Split {t.Name}?", $"They stop being a team. Their experience of {Whole(t.Experience)} and their history are kept, in case they get back together.", "Split them", "Why they split", Career.SplitReasons, Game.LikelyReason(t.Id), why => Game.SplitTeam(t.Id, why)); }
    [RelayCommand] void Reunite() { if (T is { } t) AskName($"Bring back {t.Name}", "They keep the experience they had.", "Bring them back", t.Name, x => Game.CreateTeam(t.A, t.B, x)); }

    // ----- A new one -----
    public IReadOnlyList<Worker> People => Wrestlers.ToList();
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NewText))] Worker? _first;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NewText))] Worker? _second;
    [ObservableProperty] string _newName = "";
    [ObservableProperty] string _newFinisher = "";
    partial void OnFirstChanged(Worker? value) => CreateProblem = "";
    partial void OnSecondChanged(Worker? value) => CreateProblem = "";
    partial void OnNewNameChanged(string value) => CreateProblem = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NewText))] Pick<string?> _newStyle = Styles[0];
    public string NewText
    {
        get
        {
            if (First == null || Second == null || First.Id == Second.Id) return "Pick two different people. Someone can be in more than one team.";
            if (Game.TeamFor(First.Id, Second.Id) is { } t) return t.Status == TeamStatus.Split ? $"They used to be {t.Name}, and still have the experience of {Whole(t.Experience)} from then." : $"They are already a team: {t.Name}.";
            string start = Game.World.Experience(First.Id, Second.Id) is > 0 and var x ? $"They have already wrestled together, so they start with an experience of {Whole(x)}. " : "They start with no experience together. ";
            return start + (NewStyle?.Value == null ? "" : Fit(NewStyle.Value, [First.Id, Second.Id]));
        }
    }
    [RelayCommand] void New() { (First, Second, NewName, NewFinisher, NewStyle, CreateProblem) = (null, null, "", "", Styles[0], ""); IsCreating = true; }
    [RelayCommand]
    void Create()
    {
        var (a, b) = (First?.Id ?? 0, Second?.Id ?? 0);
        Made(Game.CreateTeam(a, b, NewName, NewFinisher, NewFinisher.Trim() == "" ? null : NewStyle?.Value));
        if (IsLooking && Game.TeamFor(a, b) is { } t) Show(t.Id);
    }
}

// ----- Stables -----

public sealed record StableRow(Stable Stable, string Leader)
{
    public string Name => Stable.Name;
    public string Popularity => Stable.Ended != null || Stable.Members.Count == 0 ? "" : Stable.Popularity.ToString("F0", CultureInfo.InvariantCulture);
    public string Tag => Stable.Ended != null ? "Disbanded" : $"{Stable.Members.Count} member{(Stable.Members.Count == 1 ? "" : "s")}";
}
/// <summary>Someone in a stable. Picking a role here saves it right away.</summary>
public sealed class MemberCard(string name, string about, bool leads, string role, Action<string> give, IRelayCommand remove)
{
    public const string Plain = "Member";
    public static IReadOnlyList<string> Roles { get; } = [Plain, .. Career.StableRoles];
    public string Name => name;
    public string About => about;
    public bool Leads => leads;
    public bool Follows => !leads;
    public string? Role { get => role; set { if (value != null && value != role) { role = value; give(value); } } }
    public IRelayCommand Remove => remove;
}

public sealed partial class StablesViewModel : RecordsViewModel
{
    [ObservableProperty] bool _withEnded;
    partial void OnWithEndedChanged(bool value) => Refresh();
    [ObservableProperty] IReadOnlyList<StableRow> _rows = [];
    [ObservableProperty] StableRow? _chosen;

    public StablesViewModel(Career game, Action back) : base(game, back) => Refresh();

    protected override void Refresh() => Show(Chosen?.Stable.Id);
    void Show(int? keep)
    {
        Rows = Game.Stables.Where(s => s.Ended == null || WithEnded).OrderBy(s => s.Ended != null).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase).Select(s => new StableRow(s, s.Leader is { } l ? $"Led by {Name(l)}" : s.Ended != null ? "" : "Nobody in it yet")).ToList();
        Chosen = Rows.FirstOrDefault(r => r.Stable.Id == keep) ?? Rows.FirstOrDefault();
        if (Rows.Count == 0) OnChosenChanged(null);
    }

    Stable? S => Chosen?.Stable;
    bool _quiet;
    [ObservableProperty] IReadOnlyList<MemberCard> _members = [];
    [ObservableProperty] IReadOnlyList<Pick<int?>> _leaders = [];
    [ObservableProperty] Pick<int?>? _leader;
    [ObservableProperty] IReadOnlyList<Worker> _others = [];
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(AddCommand))] Worker? _joining;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasPast))] IReadOnlyList<PastRow> _past = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFormer))] IReadOnlyList<PastRow> _former = [];
    public bool HasPast => Past.Count > 0;
    public bool HasFormer => Former.Count > 0;
    partial void OnChosenChanged(StableRow? value)
    {
        _quiet = true;
        if (value?.Stable is { } s)
        {
            Members = s.Members.OrderByDescending(id => id == s.Leader).ThenBy(id => s.Roles.GetValueOrDefault(id) is { } r ? Array.IndexOf(Career.StableRoles.ToArray(), r) : 9).ThenBy(Name, StringComparer.OrdinalIgnoreCase).Select(id =>
            {
                var w = Game.World.Person(id);
                double up = Game.StablePull(s, id);
                string about = $"Popularity {Whole(w.Over)}{(Whole(w.Over + up) != Whole(w.Over) ? $" ({Whole(w.Over + up)} next to a stablemate)" : "")}, {(w.PositionName == "" ? "wrestler" : w.PositionName.ToLowerInvariant())}, {w.Disposition.ToLowerInvariant()}{(IsHere(id) ? "" : ", not under contract here")}";
                return new MemberCard(w.Name, about, id == s.Leader, s.Roles.GetValueOrDefault(id) ?? MemberCard.Plain, role => Do(Game.SetRole(s.Id, id, role == MemberCard.Plain ? null : role)),
                    new RelayCommand(() => AskWhich($"Remove {w.Name} from {s.Name}?", $"{(s.Members.Count - 1 < Game.StableFewest && s.Members.Count >= Game.StableFewest ? $"That leaves {s.Members.Count - 1}, and a stable needs {Game.StableFewest} before its name counts. " : "")}It remembers that {w.Name} was in it, and until when.", "Remove", "How it ends", Ways, Ways[0], how => Game.RemoveMember(s.Id, id, how == Ways[1]))));
            }).ToList();
            Alignments = [new(null, $"The same as the leader{(s.Leader is { } top ? $" ({Game.World.Person(top).Disposition.ToLowerInvariant()})" : "")}"), new("Face", "Face"), new("Heel", "Heel"), new("Tweener", "Tweener")];
            Alignment = Alignments.First(x => x.Value == s.ChosenAlignment);
            string popular = s.Members.Count == 0 ? "" : $" ({Name(s.Members.OrderByDescending(id => Game.World.Person(id).Over).ThenBy(id => id).First())})";
            Leaders = [new(null, $"The most popular member{popular}"), .. s.Members.Select(id => new Pick<int?>(id, Name(id)))];
            Leader = Leaders.First(l => l.Value == s.Chosen);
            Others = Wrestlers.Concat(Game.World.TalentRosters.GetValueOrDefault(Game.Promotion.Code) ?? []).Where(w => !s.Members.Contains(w.Id)).OrderBy(w => w.Name, StringComparer.OrdinalIgnoreCase).ToList();
            Joining = null;
            Former = Game.Memberships(s.Id).Where(m => m.To != null).Reverse().Select(m => new PastRow(Name(m.PersonId), m.LeftHow switch { "" => "Left", "Disbanded" => "Until the end", var how => how }, $"{(m.From == null ? "From before the game began" : When(m.From))} to {When(m.To)}")).ToList();
            Past = Game.StableEvents(s.Id).Take(40).Select(e => new PastRow(When(e.Date), e.Kind, e.Note)).ToList();
        }
        else (Members, Leaders, Leader, Alignments, Alignment, Former, Past) = ([], [], null, [], null, [], []);
        _quiet = false;
        OnPropertyChanged("");
    }
    partial void OnLeaderChanged(Pick<int?>? value) { if (!_quiet && value != null && S is { } s) Do(Game.SetLeader(s.Id, value.Value)); }

    public bool HasChosen => S != null;
    public bool HasNone => S == null;
    static readonly string[] Ways = ["Leaves on good terms", "Thrown out"];
    [ObservableProperty] IReadOnlyList<Pick<string?>> _alignments = [];
    [ObservableProperty] Pick<string?>? _alignment;
    partial void OnAlignmentChanged(Pick<string?>? value) { if (!_quiet && value != null && S is { } s) Do(Game.SetAlignment(s.Id, value.Value)); }
    /// <summary>Members who don't fit how the stable is seen. It is only a remark, and turns nobody.</summary>
    public string Mismatch
    {
        get
        {
            if (S is not { Ended: null } s) return "";
            var odd = s.Members.Where(id => s.Alignment is "Face" or "Heel" && Game.World.Person(id).Disposition is "Face" or "Heel" && Game.World.Person(id).Disposition != s.Alignment).ToList();
            return odd.Count == 0 ? "" : $"{MatchWords.Join(odd.Select(Name).ToList())} {(odd.Count == 1 ? "is" : "are")} a {(s.Alignment == "Face" ? "heel" : "face")} in a {s.Alignment.ToLowerInvariant()} stable. That changes nothing yet.".Replace("are a heel", "are heels").Replace("are a face", "are faces");
        }
    }
    public bool HasMismatch => Mismatch != "";
    public double Popularity => S is { Ended: null, Members.Count: > 0 } s ? s.Popularity : 0;
    public bool HasPopularity => S is { Ended: null, Members.Count: > 0 };
    public string PopularityText => Whole(Popularity);
    public string Reputation => S is not { Ended: null, Members.Count: > 0 } s ? "" : s.Members.Count < Game.StableFewest ? "" : s.Reputation switch
    {
        >= .05 and var x => $"What they did together lately adds {x:F1} to that.", <= -.05 and var x => $"What they did together lately takes {-x:F1} from that.", _ => "It comes from the leader and the members. What they do together will move it."
    };
    public bool HasReputation => Reputation != "";
    public string StableName => S?.Name ?? "";
    public bool IsOn => S is { Ended: null };
    public bool IsOver => S is { Ended: not null };
    public string Size => S switch { null => "", { Ended: { } day } => $"Disbanded on {When(day)}.", { Members.Count: var n } when n < Game.StableFewest => $"{Count(n, "member")}. It needs at least {Game.StableFewest} before its name counts and it can be used in angles.", { Members.Count: var n } => $"{Count(n, "member")}. It can have up to {Game.StableMost}." };
    bool CanAdd => Joining != null;
    [RelayCommand(CanExecute = nameof(CanAdd))] void Add() { if (S is { } s && Joining is { } w) Do(Game.AddMember(s.Id, w.Id)); }
    [RelayCommand] void Rename() { if (S is { } s) AskName($"Rename {s.Name}", "The old name is kept in its history.", "Rename it", s.Name, x => Game.RenameStable(s.Id, x)); }
    [RelayCommand] void Disband() { if (S is { } s) Ask($"Disband {s.Name}?", "Everyone leaves today. Who was in it, and when, is remembered.", "Disband it", () => Game.DisbandStable(s.Id)); }

    [RelayCommand] void Reform() { if (S is { } s) Ask($"Bring back {s.Name}?", Game.LastMembers(s.Id) is { Count: > 0 } last ? $"{MatchWords.Join(last.Select(Name).ToList())} {(last.Count == 1 ? "is" : "are")} in it again from today. Its history is kept, and its reputation starts again." : "Nobody was in it at the end, so it comes back empty. Its history is kept.", "Bring it back", () => Game.ReformStable(s.Id)); }

    [ObservableProperty] string _newName = "";
    partial void OnNewNameChanged(string value) => CreateProblem = "";
    [RelayCommand] void New() { (NewName, CreateProblem) = ("", ""); IsCreating = true; }
    [RelayCommand]
    void Create()
    {
        string name = NewName.Trim();
        Made(Game.CreateStable(name));
        if (IsLooking) Show(Game.Stables.Last(s => s.Name == name && s.Ended == null).Id);
    }
}
