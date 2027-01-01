using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using OmniGraft.Core;

namespace OmniGraft.App;

internal abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    /// An empty name tells the window that everything on the object may have changed.
    protected void Changed([CallerMemberName] string name = "") => PropertyChanged?.Invoke(this, new(name));

    protected void Set<T>(ref T field, T value, [CallerMemberName] string name = "")
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Changed(name);
    }
}

/// <summary>One usage limit, ready to show. Bar and Pace are percentages of the bar's length.</summary>
internal sealed record LimitRow(string Name, double Bar, string Left, string Resets, bool IsLow, bool IsAmber, double? Pace)
{
    public double Remaining { get; private init; }

    public static LimitRow From(Limit limit, Settings settings, DateTimeOffset now, DateTimeOffset? read = null, string? label = null)
    {
        var left = Math.Clamp(limit.Remaining, 0, 100);
        var pace = settings.ShowPace ? Forecast.EvenPace(limit, read ?? now) : null;
        return new(Wording.LimitName(label ?? limit.Name), settings.ShowUsed ? 100 - left : left,
            settings.ShowUsed ? Wording.Used(left) : Wording.Left(left),
            limit.Resets is null ? Wording.NoReset(left) : settings.ShowCountdown ? Wording.ResetsIn(limit.Resets, now) : Wording.Resets(limit.Resets, now),
            left < settings.RedBelow, left >= settings.RedBelow && left < settings.AmberBelow, settings.ShowUsed ? 100 - pace : pace) { Remaining = left, ShowsUsed = settings.ShowUsed, IsExtra = limit.Extra, EvenUse = pace is { } even ? MarkKey.EvenUse(even, settings.ShowUsed) : "",
            EvenWithin = pace is { } its ? Phrase.Of($"even use would be at {(settings.ShowUsed ? Wording.Used(its) : Wording.Left(its))}", "inside a sentence") : "" };
    }

    /// Inside a ring there is only room for the number.
    public string Short => Wording.Figure(Remaining, ShowsUsed);
    public string Caption => ShowsUsed ? Phrase.Of($"{Name} used", "a limit") : Phrase.Of($"{Name} left", "a limit");
    public bool ShowsUsed { get; private init; }
    public bool IsExtra { get; private init; }
    /// The person keeps it at the top.
    public bool IsPinned { get; init; }

    public bool ShowsPace => Pace is not null;
    /// Where the mark is, in words, for the mouse and for a screen reader.
    public string EvenUse { get; private init; } = "";
    /// The same behind the limit.
    private string EvenWithin { get; init; } = "";
    public GridLength BeforePace => new(Pace ?? 0, GridUnitType.Star);
    public GridLength AfterPace => new(100 - (Pace ?? 0), GridUnitType.Star);

    /// What a screen reader calls the item in the list.
    public override string ToString() => Spoken;
    public string LeftText => IsLow ? Phrase.Of($"Low: {Left}") : Left;
    public string Spoken => string.Join(Phrase.Comma, new[] { Phrase.Of($"{Name} limit"), LeftText, Resets }.Where(t => t.Length > 0));
    /// For a bar that has the mark.
    public string SpokenWithMark => Spoken + SpokenMark;
    public string SpokenMark => ShowsPace ? Phrase.Comma + EvenWithin : "";
}

internal sealed partial class AccountRow(Account account, bool installed) : Observable
{
    private Account account = account;
    private bool installed = installed;
    private bool? isOpen;
    /// Whether its files could only be deleted for good when it was last to go.
    public bool IsBinRefused { get; set; }
    private bool isHidden;
    private SignIn? signIn;
    private IReadOnlyList<LimitRow> limits = [];
    private bool restored, usageFailed, busy, hidesEmail, showsUsed, isMatch = true, isFirst;
    private Standing standing = Standing.None;
    private Layout layout;
    private bool unfolded, canMove = true;
    private AccountRow? listedAt;
    private string sharedText = "", ownFigures = "";
    private string outlook = "", readWith = "", plan = "", paid = "", subscribed = "", opened = "", age = "";

    public Account Account { get => account; set { (account, tags) = (value, null); Changed(""); } }
    public bool Installed { get => installed; set { installed = value; Changed(""); } }
    public bool? IsOpen { get => isOpen; set { if (isOpen != value) { isOpen = value; Changed(""); } } }
    /// Open since before an update of its app, and so in the version before it.
    public OldRun? Old { get => old; set { if (old != value) { old = value; Changed(""); } } }
    private OldRun? old;
    private string OldBrief => old is not null && isOpen == true ? Phrase.Of("older version", "a state") : "";
    public string OldText => old is null || isOpen != true ? "" : Phrase.Of($"Still runs version {old.Runs}. Version {old.Installed} is installed.")
        + " " + Phrase.Of(CanQuit ? "Restart it to use that one." : "Close and open it in its own window to use that one.");
    public bool CanRestartOld => OldText.Length > 0 && CanQuit;
    public string RestartOldSpoken => Phrase.Of($"Restart {FullName} in the installed version");
    /// Open, but with no window.
    public bool IsHidden { get => isHidden; set { if (isHidden != value) { isHidden = value; Changed(""); } } }
    public SignIn? SignIn { get => signIn; set { if (signIn != value) { signIn = value; Changed(""); } } }
    /// Empty where another entry lists them in the main window.
    public IReadOnlyList<LimitRow> Limits { get => listedAt is null ? limits : []; set { Set(ref limits, value); Changed(nameof(Tightest)); Changed(nameof(OtherLimits)); Changed(nameof(HasLimits)); PanelLimitsChanged(); } }
    /// The same, whatever the main window lists or leaves out.
    public IReadOnlyList<LimitRow> AllLimits => limits;
    public bool HasLimits => Chosen.Count > 0;
    /// Stands in for the bars, or explains why they are old.
    public string UsageNote { get => NoteWords(); set => SayNote(() => value); }
    /// The same for a sentence with a time, asked for whenever it is read, as another clock can be chosen.
    public void SayNote(Func<string> words) { var isSame = NoteWords() == words(); NoteWords = words; if (!isSame) Changed(""); }
    public Func<string> NoteWords { get; private set; } = Nothing;
    private static readonly Func<string> Nothing = () => "";
    /// The entry that shows the limits says it for both. But each entry of Claude is read by itself, and its own sign-in can be what failed.
    public string ShownNote => NoteAt(listedAt);
    private string NoteAt(AccountRow? at) => at is null ? OwnNote : usageFailed && Provider == Provider.Claude ? ShownProblem : "";
    /// What is only said of its own reading doesn't belong beside newer figures, except that it failed.
    public string OwnNote => OwnWords();
    /// The note as it is now, whatever is read later. Only the part from outside is searched for names, each time it is shown.
    public Func<string> OwnWords
    {
        get
        {
            var (note, problem) = (Newest == this || usageFailed ? NoteWords : Nothing, ProblemWords);
            return () => problem() is { Length: > 0 } why ? note().Replace(why, Shown(why)) : note();
        }
    }
    /// Why the last reading failed, without what is shown instead.
    public string Problem { get => ProblemWords(); set => ProblemWords = () => value; }
    public Func<string> ProblemWords { get; set; } = Nothing;
    /// It can be from before the names were hidden.
    private string ShownProblem => Shown(Problem);
    private static string Shown(string problem) => HiddenNames.Said(problem, Phrase.Of("Usage couldn’t be read."));
    public bool UsageFailed
    {
        get => usageFailed;
        set
        {
            // Otherwise the next failure would bring back a reason from before a reading that worked.
            if (!value) (IsUnpaid, Refused, Block) = (false, null, null);
            Set(ref usageFailed, value);
        }
    }
    /// What the last reading failed with. A reading that works ends it.
    public bool IsUnpaid { get => usageFailed && field; set; }
    /// The service has blocked the account, or wants it verified.
    public BlockedException? Block { get => usageFailed ? field : null; set; }
    public bool IsBlocked => Block is not null;
    public string BlockSpoken => Phrase.Of($"Help page of {Providers.Label(account.Provider)} about this");
    /// Why the service doesn't let its limits be read. A wait that comes after it doesn't change that.
    public string? Refused { get => usageFailed ? field : null; set; }
    public bool Busy { get => busy; set { busy = value; Changed(""); } }

    /// What to expect: when a limit runs out, and resets that are saved up.
    public string Outlook { get => listedAt is null ? outlook : ""; set => Set(ref outlook, value); }
    /// The part of it that changes how the figures are to be read, which stands with them in the list.
    public string Soon { get => listedAt is null ? soon : ""; set => Set(ref soon, value); }
    private string soon = "";
    /// Which sign-in the figures come from, when that is worth saying.
    public string ReadWith { get => listedAt is null ? readWith : ""; set { if (readWith != value) { readWith = value; Changed(""); } } }
    public string Plan { get => plan; set { if (plan != value) { plan = value; Changed(""); } } }
    /// Until when the plan is paid, in words.
    public string Paid { get => paid; set { if (paid != value) { paid = value; Changed(""); } } }
    /// What the person's own list of subscriptions says about this account.
    public string Subscribed { get => subscribed; set { if (subscribed != value) { subscribed = value; Changed(""); } } }
    /// Names, initials, tags and notes are asked for anew. Emails can have been hidden before, so HidesEmail doesn't tell of it.
    public void NamesChanged() => Changed("");
    /// Another clock was chosen.
    public void TimesChanged() => Changed("");
    public bool HidesEmail { get => hidesEmail; set { if (hidesEmail != value) { hidesEmail = value; Changed(""); } } }
    public bool ShowsUsed { get => showsUsed; set { if (showsUsed != value) { showsUsed = value; Changed(""); } } }
    /// Fits what the person searches for.
    public bool IsMatch { get => isMatch; set => Set(ref isMatch, value); }
    /// The first one shown, so it needs no line above it.
    public bool IsFirst { get => isFirst; set => Set(ref isFirst, value); }

    /// Beside the figures: the answer to what the person did, or how old they are.
    public string ReadNote => Answer.Length > 0 ? Answer : Age;
    /// The same without what was opened, for where that has a place of its own.
    public string LimitNote => Asked.Length > 0 ? Asked : Age;
    /// A refresh clears what was opened, so that is always the later one.
    public string Answer => opened.Length > 0 ? Opened : Asked;
    /// How a refresh of this account goes.
    public string Asked { get => AskedWords(); set => SayAsked(() => value); }
    public void SayAsked(Func<string> words) { var isSame = Asked == words(); AskedWords = words; if (isSame) return; Changed(nameof(ReadNote)); Changed(nameof(LimitNote)); }
    public Func<string> AskedWords { get; private set; } = Nothing;
    /// What Asked says from the moment it is asked for until it is there.
    public static string Refreshing() => Phrase.Of("Refreshing…");
    public bool IsRefreshing => Asked == Refreshing();
    /// That its web page or a terminal was opened, or why not. Apart from Asked, because it says nothing about the limits. An error can be from before the names were hidden.
    public string Opened { get => openedWords?.Invoke() ?? HiddenNames.Said(opened, Phrase.Of("The terminal couldn’t be opened.")); set => SetOpened(value, null); }
    /// The same for a sentence of our own, asked for whenever it is read. An account can be called like a word in it, such as “work”.
    public void SayOpened(Func<string> words) => SetOpened(words(), words);
    public bool Says(Func<string> words) => openedWords == words;
    private Func<string>? openedWords;
    private void SetOpened(string text, Func<string>? words)
    {
        var isSame = opened == text;
        (opened, openedWords) = (text, words);
        if (isSame) return;
        Changed(nameof(ReadNote));
        Changed(nameof(NoteSaysAgain));
        Changed(nameof(Opened));
    }
    public bool NoteSaysAgain => opened.Length == 0;
    public DateTimeOffset? OpenedAt { get; set; }
    /// Its place in the list after a move, to say so beside the button.
    public string Placed { get => placed; set => Set(ref placed, value); }
    private string placed = "";
    public DateTimeOffset? PlacedAt { get; set; }
    public bool IsDragged { get => isDragged; set => Set(ref isDragged, value); }
    private bool isDragged;
    /// Where the account that is dragged would land beside this one.
    public Drop Drop { get => drop; set => Set(ref drop, value); }
    private Drop drop;
    public string Age { get => listedAt is null ? age : ""; set { if (age != value) { age = value; Changed(nameof(PanelAge)); Changed(nameof(ReadNote)); Changed(nameof(LimitNote)); } } }
    public DateTimeOffset? AskedAt { get; set; }

    public bool Reading { get; set; }
    public bool SigningIn { get; set; }
    /// Figures from the last time OmniGraft ran.
    public bool Restored { get => restored; set { if (restored != value) { restored = value; Changed(""); } } }
    /// The last time OmniGraft looked, even if there was nothing to ask the service.
    public DateTimeOffset? LastTried { get; set; }
    /// What was saved about it has been looked up, which is right only once: later it is out of date.
    public bool LookedUp { get; set; }
    public DateTimeOffset? WaitUntil { get; set; }
    /// Readings that have failed since one worked.
    public int Failures { get; set; }
    /// What the log says of the last of them.
    public (string Text, int Round)? FailureLogged { get; set; }
    public DateTimeOffset? LastRead { get; set; }
    /// The last reading was refused because the omnigraft command had just read it.
    public bool HeldBack { get; set; }
    /// The last look brought nothing, because a conversation of Antigravity was at work, or Grok hasn’t written its limit down.
    public bool AtWork { get; set; }
    /// The figures are so old that they say little about now, though nothing failed.
    public bool IsOutdated { get; set; }
    public DateTimeOffset? LastSuccess { get => lastSuccess; set { if (lastSuccess != value) { lastSuccess = value; Changed(""); } } }
    private DateTimeOffset? lastSuccess;
    public IReadOnlyList<Limit> RawLimits { get; set; } = [];
    /// The time of the reading from which limits were left out, because they have reset since.
    public DateTimeOffset? OverOf { get; set; }
    /// Those limits as they were read then, for the closer look at one. A new reading takes their place.
    public (IReadOnlyList<Limit> Limits, DateTimeOffset Read)? Over { get; set; }
    public SavedResets? SavedResets { get; set; }
    /// How many there are, also when that is none. Null when it isn't known, and until the first reading of this run.
    public int? SavedCount { get; set; }
    /// What this entry read last since OmniGraft started, for resets that come early.
    public IReadOnlyList<LimitReading> Seen { get; set; } = [];
    public Spending? Spending { get; set; }
    public string? Stopped { get; set; }
    /// The sign-in these figures were read with, as in UsageReport.
    public string? Source { get; set; }
    /// The last answer had no limit of a day or less.
    public bool NoShortLimit { get; set; }
    /// A mark of whose figures these are.
    public string? Who { get; set; }
    /// The Claude sign-in they were read with.
    public ClaudeLogin? ReadAs { get; set; }
    /// Whose the last figures were that are not here any more. Counts only while there are none.
    public ReadOf? LastOf { get; set; }
    /// The same for the history, with the ChatGPT workspace where the service names it.
    public string? WhosePast { get; set; }
    /// The mark of the person last seen with a free plan. Kept when the figures are not.
    public string? FreeFor { get; set; }
    /// The same for accounts that use up one allowance, by the last answer.
    public string? Allowance { get; set; }
    /// What the sign-in itself says goes first, as that is known before anything is read.
    public string? Shares => account.Paused || account is { LimitsOnly: true, Provider: Provider.ChatGpt } ? null : signIn?.Allowance ?? Allowance;
    public AccountRow? SharesWith { get; set; }
    /// All entries that certainly use its allowance, itself among them. Empty when it is alone.
    public IReadOnlyList<AccountRow> Joined { get; set; } = [];
    /// The one of them with the newest reading, whose figures all of them show. What an entry has read stays its own, so that nothing is left when they part.
    public AccountRow Newest { get => newest ?? this; set { if (Newest != value) { newest = value; Changed(""); } } }
    private AccountRow? newest;
    /// When the figures shown were read.
    public DateTimeOffset? ReadAt => Newest.lastSuccess;
    /// What its limits were last written from, to know when that has to be done again.
    public object? Written { get; set; }
    public object WrittenFrom => (Newest, ReadAt, IsCurrent, SharesWith);
    /// The entry that stands for all of them everywhere but in the main window, so that no filter or search there changes it. Null when it is this one.
    public AccountRow? StandsAt { get => standsAt; set { if (standsAt != value) { standsAt = value; Changed(""); } } }
    private AccountRow? standsAt;
    /// The entry whose levels count for the account that both use. Only one of them is read, so without this it would depend on which.
    public AccountRow? LevelsAt { get; set; }
    /// The entry for the same account that shows the limits in place of this one in the main window.
    public AccountRow? ListedAt { get => listedAt; set { if (listedAt != value) { listedAt = value; Changed(""); } } }
    /// Which other entries are signed in to the same account, when its limits are listed once.
    /// A guessed limit and figures of the person's own command, one on each line. They always say that they are.
    public string OwnFigures { get => HiddenNames.Own(ownFigures); set { if (ownFigures != value) { ownFigures = value; Changed(nameof(OwnFigures)); } } }
    public string SharedText { get => sharedText; set { if (sharedText != value) { sharedText = value; Changed(""); } } }
    /// More about whose the sign-ins are, for the details only.
    public string UsesText { get => usesText; set { if (usesText != value) { usesText = value; Changed(""); } } }
    private string usesText = "";
    /// Why it wasn't read on this network, or null.
    public Func<string>? AwayWords { get; set; }
    /// What its open app needs of this PC, or "".
    public string NeedsText { get; set { if (field != value) { field = value; Changed(nameof(NeedsText)); } } } = "";
    /// Set while the service is asked. Ends with what came of it, as ReadUsageAsync returns it.
    public Task<bool?>? Asking { get; set; }

    private string App => Providers.Label(account.Provider);
    public Provider Provider => account.Provider;
    /// On its coloured square.
    public string Letter => HiddenNames.Letter(account);
    /// Under it, when the person chose one.
    public string? Colour => account.Colour;
    /// In place of the letter, when the person chose one.
    public string? Picture => HiddenNames.Picture(account);
    /// Under the name in the list. All else about the account is beside the list.
    public string Brief => string.Join(Phrase.Comma, new[] { isOpen == true ? State : "", OldBrief, signIn?.SignedIn == true && PlanText.Length > 0 ? PlanText : Identity }.Where(t => t.Length > 0));
    public string AppAndState => string.Join(Phrase.Comma, new[] { App, State }.Where(t => t.Length > 0));
    /// Shown beside the list.
    public bool IsChosen { get => isChosen; set => Set(ref isChosen, value); }
    private bool isChosen;
    /// One of several that something is to be done with. Never together with IsChosen.
    public bool IsPicked { get => isPicked; set => Set(ref isPicked, value); }
    private bool isPicked;
    public string PickSpoken => Phrase.Of($"Choose {FullName}");
    public string Name => HiddenNames.Name(account);
    public string FullName => HiddenNames.FullName(account);
    /// For what is saved or handed on, and never for the screen.
    /// The same in every language, as it is saved with a notice.
    public string RealName => account.IsDefault ? nameof(Account.Default) : account.Name;
    public string RealNameShown => account.IsDefault ? Phrase.Of("Default", "an account") : account.Name;
    public string RealFullName => account.IsDefault ? FullName : Phrase.Of($"{App} account {account.Name}");
    public string Origin => account.IsDefault ? Phrase.Of($"{App}’s own account") : GrokBot.Is(account) ? Phrase.Of("Limit and conversations of the Grok Bot app") : account.LimitsOnly ? Phrase.Of("Limits only, from another folder") : account.IsPersonsFolder ? Phrase.Of("In a folder of yours") : account.Imported ? Phrase.Of("From Claude Graft") : "";
    /// Its command has a key or a token of its own instead of a sign-in.
    public bool UsesKey { get; set { if (field == value) return; field = value; Changed(""); } }
    public string Identity => signIn switch
    {
        null => Phrase.Of("Checking sign-in…"),
        { SignedIn: false } when UsesKey => Phrase.Of("Uses a key in the terminal"),
        { SignedIn: false } => Phrase.Of("Not signed in"),
        { Email.Length: > 0 } when hidesEmail => Phrase.Of(HiddenNames.Hides ? "Signed in" : "Signed in, email hidden"),
        { Email: { Length: > 0 } email } => email,
        { SignedIn: true } => Phrase.Of("Signed in"),
        // Antigravity may keep its sign-in where it isn't looked for. But its limits could be read.
        _ when IsCurrent && lastSuccess is not null => Phrase.Of("Signed in"),
        _ => Phrase.Of("Can’t tell whether it’s signed in"),
    };
    /// Of its app only the command is known, which opens in a terminal. Nobody can tell whether that is still open.
    public bool IsInTerminal => !AppParts.HasDesktop(account.Provider);
    public string State => account.LimitsOnly || IsInTerminal ? PageIsOn ? Phrase.Of("Web page on") : "" : isOpen switch { true when isHidden => Phrase.Of("Open, hidden"), true => Phrase.Of("Open", "a state"), false => Phrase.Of("Closed", "a state"), null => "" };
    public bool ShowsOpen => isOpen == true;
    public string PlanText => plan.Length > 0 && signIn?.SignedIn != false ? UsageReport.TeamPlan(plan) ? Phrase.Of($"{plan} plan, team account") : Phrase.Of($"{plan} plan") : "";
    public string SignInEndText { get => signInEnd; set => Set(ref signInEnd, value); }
    private string signInEnd = "";
    public string PaidText => signIn?.SignedIn != false ? paid : "";
    /// Tags and notes often say who it is.
    public IReadOnlyList<string> Tags => HiddenNames.Hides ? [] : tags ??= account.Tags;
    private IReadOnlyList<string>? tags;
    public string TagText => TextOf(Tags);
    internal static string TextOf(IReadOnlyList<string> tags) => string.Join(Phrase.Comma, tags) is { Length: > 0 } its ? Phrase.Count(tags.Count, $"Tag: {its}", $"Tags: {its}") : "";
    public string Note => HiddenNames.Hides ? "" : account.Note ?? "";
    /// Kimi Code brings a web page of its own. OmniGraft started it, and it ends with OmniGraft.
    public bool PageIsOn { get => pageIsOn; set { if (pageIsOn != value) { pageIsOn = value; Changed(""); } } }
    private bool pageIsOn;
    public bool HasOwnPage => KimiPages.Fits(account);
    public string PageAction => pageIsOn ? Phrase.Of("O_pen web page again") : Phrase.Of("O_pen web page of Kimi Code");
    public string PageNote => !pageIsOn ? "" : Phrase.Of("Kimi’s web page is on until you stop it or OmniGraft ends. Until then, don’t use this account in a terminal: two Kimis at once can each renew the sign-in, and the account could be signed out.");
    /// The default account is the app's own, so it can't be renamed, moved or removed here.
    public bool IsExtra => !account.IsDefault;
    /// False for a folder of another tool, of which only the limits are shown.
    public bool CanOpen => !account.LimitsOnly;
    public bool OpensApart => IsExtra && CanOpen;
    public bool SignsIn => OpensApart && AppParts.SignsInByCommand(account.Provider);
    /// In a window of OmniGraft and not in a terminal.
    public bool CanSignInHere => OpensApart && AppParts.SignsInHere(account.Provider);
    public string SignInAction => account.Provider == Provider.Claude ? Phrase.Of("_Sign in to Claude Code…") : account.Provider == Provider.Antigravity ? Phrase.Of("_Sign in to agy…") : signIn?.SignedIn == true ? Phrase.Of("_Sign in again…") : Phrase.Of("_Sign in…");
    public string BrowserAction => Phrase.Of($"O_pen {OwnBrowser.Site(account.Provider).Name} as this account");

    public bool Matches(string search) => search.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(word =>
        new[] { FullName, Origin, Note, PlanText, hidesEmail ? "" : Identity }.Concat(Tags.Select(t => "#" + t)).Any(t => t.Contains(word, StringComparison.CurrentCultureIgnoreCase)));

    // The default account belongs to the app, so it can be brought forward but not closed from here.
    // With no window there is nothing to close, and the person needs a way to get the window back.
    public bool CanClose => isOpen == true && !isHidden && !account.IsDefault;
    public bool CanQuit => isOpen == true && !account.IsDefault;
    public string Action => busy ? Phrase.Of(Closes ? "Closing…" : "Opening…") : PanelAction;
    /// While it is busy, whether that is to close it.
    public bool Closes { get; set; }
    public string ActionSpoken => !busy ? PanelActionSpoken : Closes ? Phrase.Of($"Closing… {FullName}") : Phrase.Of($"Opening… {FullName}");
    public string MenuSpoken => Phrase.Of($"More for {FullName}");
    public string Spoken => string.Join(Phrase.Comma, new[] { FullName, Badge, string.Join(Phrase.Comma, Tags), Origin, State, OldBrief, Identity, PlanText, PaidText, SignInEndText, Subscribed, Note, SharedText, TwinText, StrangerText, ReadWith }.Where(t => t.Length > 0));

    /// What a screen reader calls the item in the list.
    public override string ToString() => Spoken;

    /// The limits the person wants to see, in their order.
    public IReadOnlyList<(Limit Limit, string Label, bool Pinned)> Chosen { get; set; } = [];
    /// A limit for one kind of work only counts when there is no other.
    public IEnumerable<(Limit Limit, string Label, bool Pinned)> MainChosen => Chosen.Any(l => !l.Limit.Extra) ? Chosen.Where(l => !l.Limit.Extra) : Chosen;
    private IEnumerable<Limit> Main => MainChosen.Select(l => l.Limit);
    public double? LowestLeft => Chosen.Count == 0 ? null : Main.Min(l => l.Remaining);
    /// Nothing can be used once the service has stopped the account, whatever its limits say.
    public double? Usable => IsCurrent && Newest.Stopped is not null && LowestLeft is not null ? 0 : LowestLeft;
    public DateTimeOffset? SoonestReset => Main.Min(l => l.Resets);
    /// Read by this run of OmniGraft, and the last reading worked.
    public bool ReadingIsCurrent => !usageFailed && !Restored && !IsOutdated;
    /// The same for the figures shown. They are at least as new as those of any entry whose last reading worked.
    public bool IsCurrent => Joined.Count == 0 ? ReadingIsCurrent : Joined.Any(r => r.ReadingIsCurrent && r.lastSuccess is not null);
    public bool HasPlenty => IsCurrent && LowestLeft is not null && Standing is not (Standing.Low or Standing.UsedUp);

    public Standing Standing { get => standing; set { if (standing != value) { standing = value; Changed(""); } } }
    /// The line above the list says which one has the most left, so the row needn't while it is there. The panel by the clock has no such line.
    public string Badge => listedAt is null && (standing != Standing.MostLeft || !LineSaysMost) ? StandingText : "";
    public bool LineSaysMost { get; set { if (field != value) { field = value; Changed(""); } } }
    private string StandingText => standing switch
    {
        Standing.Blocked => Phrase.Of("Blocked", "an account"), Standing.Verify => Phrase.Of("Verify first", "an account"), Standing.Unpaid => Phrase.Of("Payment overdue"), Standing.UsedUp => Phrase.Of("Used up"), Standing.Low => Phrase.Of("Low", "how much is left"), Standing.ResetsSoon => Phrase.Of("Use soon"),
        Standing.MostLeft => Phrase.Of("Most left", "an account"), _ => "",
    };
    public string? BadgeHelp => standing == Standing.ResetsSoon && Badge.Length > 0 ? Phrase.Of("A longer limit resets within a day, and a good part of it is still unused") : null;
    public bool IsUrgent => standing is Standing.Blocked or Standing.Verify or Standing.Unpaid or Standing.UsedUp or Standing.Low;

    public Layout Layout { get => layout; set { if (layout != value) { (layout, unfolded) = (value, false); Changed(""); } } }
    public bool CanFold => layout == Layout.Lines || layout == Layout.FoldPlenty && HasPlenty;
    /// Shown as one line.
    public bool IsFolded => CanFold && !unfolded;
    public void Fold() { unfolded = !unfolded; Changed(""); }
    /// By hand, which is gone with the program.
    public bool IsOpened => unfolded;
    public string FoldSpoken => IsFolded ? Phrase.Of($"Show the details of {FullName}") : Phrase.Of($"Hide the details of {FullName}");
    /// The limit with the least left, for the one line. A pinned one goes first, as the badge still tells that another is low.
    /// Old figures have no badge, so there it does not hide a low one.
    public LimitRow? Tightest => TightestOf(Limits);
    /// The same, whatever the main window lists or leaves out.
    public LimitRow? TightestOfAll => TightestOf(limits);
    private LimitRow? TightestOf(IReadOnlyList<LimitRow> limits)
    {
        var lowest = (limits.Any(l => !l.IsExtra) ? limits.Where(l => !l.IsExtra) : limits).MinBy(l => l.Remaining);
        return !IsCurrent && lowest is { IsLow: true } ? lowest : limits.Where(l => l.IsPinned).MinBy(l => l.Remaining) ?? lowest;
    }
    /// What goes below it in the panel by the clock.
    public IReadOnlyList<LimitRow> OtherLimits => Others(Limits, Tightest);
    private static List<LimitRow> Others(IReadOnlyList<LimitRow> limits, LimitRow? first) => first is null ? [] : limits.Where(l => !ReferenceEquals(l, first)).ToList();
    /// Only the person's own order can be changed by hand.
    public bool CanMove { get => canMove; set { if (canMove != value) { canMove = value; Changed(""); } } }
    public bool ShowsMove => IsExtra && canMove;
    /// In a small space, "sign in first" says it all.
    public string PanelNote => signIn is { SignedIn: false } ? Phrase.Of("Not signed in") : NoteAt(standsAt);
    // The panel by the clock and the main window can each list the limits at another entry.
    public LimitRow? PanelTightest => standsAt is null ? TightestOf(limits) : null;
    public IReadOnlyList<LimitRow> PanelOthers => Others(limits, PanelTightest);
    public string PanelBadge => standsAt is null ? StandingText : "";
    /// " as of 10:02" while the figures say little about now, else "".
    public string AsOf { get; set; } = "";
    public string PanelAge => standsAt is null ? age : "";
    public string PanelReadWith => standsAt is null ? readWith : "";
    public string PanelShared { get => panelShared; set { if (panelShared != value) { panelShared = value; Changed(""); } } }
    private string panelShared = "";
    /// A pause is about the checks. Without any, nothing here could end it.
    public bool ShowsInPanel => !account.Paused || !HasReadableLimits;
    public bool ChecksUsage => !account.Paused && HasReadableLimits;
    public bool HasReadableLimits => AppParts.HasLimits(account.Provider);
    /// Never "Close": the panel is for looking and opening.
    public string PanelAction => isOpen == true ? Phrase.Of("Show", "the window of an account") : Phrase.Of("Open", "an account");
    public string PanelActionSpoken => isOpen == true ? Phrase.Of($"Show {FullName}", "the window of an account") : Phrase.Of($"Open {FullName}", "an account");
    public string TrayText => TrayTextAs(Name);
    /// After the name of its app, or with it.
    public string TrayTextWithApp => TrayTextAs(HiddenNames.WithApp(account));
    /// The figures of an app that writes them down itself are often old, so there they come with their time.
    private string TrayTextAs(string name) => standsAt is null && Usable is { } left ? $"{name}: {(showsUsed ? Wording.Used(left) : Wording.Left(left))}{(AppParts.LimitsAreHere(Provider) ? AsOf : "")}" : name;
}

internal sealed class AppGroup(Provider provider) : Observable
{
    // One that few people have isn't there until it is found.
    private bool installed = AppParts.HasDesktop(provider), hasOther, isHidden, isWanted = true;
    private string together = "", version = "", fault = "";
    private readonly AppUpdates? updates;

    public Provider Provider { get; } = provider;
    public string Label => Providers.Label(Provider);
    /// What a screen reader calls the item in the list.
    public override string ToString() => Label;
    public ObservableCollection<AccountRow> Rows { get; } = [];
    public bool Installed { get => installed; set { installed = value; Changed(""); } }
    /// The maker's app for Windows is here, of whom OmniGraft knows only the command.
    public bool HasOther { get => hasOther; set { hasOther = value; Changed(""); } }
    /// Where only a command is known, that is what is missing. Somebody can have the app of the same name open.
    public string LabelAndState => installed ? Label : AppParts.HasDesktop(Provider) ? Phrase.Of($"{Label} (not installed)") : Phrase.Of($"{Apps.ProgramName(Provider)} (command not found)");
    public string Missing => installed ? "" : AppParts.HasDesktop(Provider) ? Phrase.Of($"{Label} for Windows isn’t installed on this PC.")
        : hasOther ? Phrase.Of($"The {Label} app for Windows was found, but OmniGraft can’t open it as an account yet. Accounts here are of {Apps.ProgramName(Provider)} in a terminal, which has its own sign-in. Its command {Apps.CliName(Provider)} wasn’t found on this PC.")
        : Phrase.Of($"Accounts here are of {Apps.ProgramName(Provider)} in a terminal. Its command {Apps.CliName(Provider)} wasn’t found on this PC.");
    /// An app of which only a command is known shows nowhere until the command, its sign-in or an account is there.
    public bool IsThere => AppParts.HasDesktop(Provider) || installed || Rows.Count > 0;
    public bool HasRows => Rows.Count > 0 && !IsHidden;
    /// The person left this app out of the list.
    public bool IsHidden { get => isHidden; set { isHidden = value; Changed(""); } }
    public bool ShowsInPanel => !IsHidden && Rows.Any(r => r.ShowsInPanel);
    /// The rows on screen, in the order chosen.
    public ObservableCollection<AccountRow> Listed { get; } = [];
    public string Together { get => together; set => Set(ref together, value); }
    /// Which version of the app is here. Only Claude has this line.
    public string Version { get => version; set => Set(ref version, value); }
    public string VersionTip { get => versionTip; set => Set(ref versionTip, value); }
    private string versionTip = "";
    /// Which open accounts still run the version before an update, and how a restart of just those goes.
    public string OldNote => Restarting.Length > 0 ? Restarting : Old is not { Count: > 0 } ? ""
        : Phrase.Count(Old.Count, $"{MainModel.Listed([.. Old.Select(r => r.Name)])} is still open in an older version of {Label}.", $"{MainModel.Listed([.. Old.Select(r => r.Name)])} are still open in an older version of {Label}.")
            + (OldToLeave.Count == 0 ? "" : " " + (OldToRestart.Count == 0 ? Phrase.Of("Close and open it in its own window to use the new one.") : Phrase.Of($"Close “{OldToLeave[0].Name}” in its own window.")));
    private IReadOnlyList<AccountRow> Old => [.. Rows.Where(r => r.OldText.Length > 0)];
    public IReadOnlyList<AccountRow> OldToRestart => [.. Old.Where(r => r.CanQuit)];
    public IReadOnlyList<AccountRow> OldToLeave => [.. Old.Where(r => !r.CanQuit)];
    public bool CanRestartOld => OldToRestart.Count > 0 && !IsRestarting;
    public string RestartOldSpoken => Phrase.Of($"Restart the accounts that are open in an older version of {Label}");
    /// From the question until it is answered or done, and what came of it. Asked for whenever it is read, as it can have a name in it.
    public Func<string> RestartSays { get; set { field = value; OldChanged(); } } = () => "";
    private string Restarting => RestartSays();
    public bool IsRestarting { get; set { field = value; OldChanged(); } }
    public void OldChanged()
    {
        Changed(nameof(OldNote));
        Changed(nameof(Caution));
        Changed(nameof(CanRestartOld));
    }
    /// Those with a session at work while an update waits that would close every open account of the app.
    public IReadOnlyList<AccountRow> Endangered { get; set { if (field.SequenceEqual(value)) return; field = value; Changed(nameof(Caution)); } } = [];
    public string Caution => Endangered.Count == 0 ? "" : Phrase.Count(Endangered.Count,
        $"An update of {Label} is waiting. Don’t install it yet: it closes every open account, and {MainModel.Listed([.. Endangered.Select(r => r.Name)])} is still at work.",
        $"An update of {Label} is waiting. Don’t install it yet: it closes every open account, and {MainModel.Listed([.. Endangered.Select(r => r.Name)])} are still at work.");
    public string CautionTitle => Phrase.Of($"An update of {Label} is waiting");
    /// What the maker's status page reports, or "".
    public string Fault { get => fault; set => Set(ref fault, value); }
    public string FaultPage => ServiceStatus.PageOf(Provider) is { } page ? new Uri(page).Host : "";
    public string FaultPageSpoken => Phrase.Of($"Open the status page of {ServiceStatus.MakerOf(Provider)}, {FaultPage}");
    /// Looks for a newer version and installs it. Only Claude has it.
    public ClaudeInstaller? Installer { get; init; }
    /// What came of an update of the app. Only those have it that close all accounts for one.
    public AppUpdates? Updates
    {
        get => updates;
        init
        {
            updates = value;
            if (value is not null) value.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(AppUpdates.Text)) Changed(nameof(ShowsGroup)); };
        }
    }
    public bool HasMatch { get; private set; }
    /// What came of an update is said here, also when no account fits. It may have closed them all.
    public bool ShowsGroup => !IsHidden && IsThere && (isWanted || updates is { Text.Length: > 0 });

    public void Match(string search, Filter filter, string tag = "")
    {
        foreach (var row in Rows) row.IsMatch = !IsHidden && row.Matches(search) && Listing.Fits(row, filter) && (tag.Length == 0 || row.Tags.Contains(tag, AccountTags.Same));
    }

    /// Lists the rows that fit, and the app itself when nothing is left out.
    public void Arrange(bool all, SortBy sort)
    {
        var wanted = Listing.Sort(Rows.Where(r => r.IsMatch), sort).ToList();
        foreach (var gone in Listed.Except(wanted).ToList()) Listed.Remove(gone);
        // Moved one by one, so that the keyboard stays on the row it is on.
        for (var i = 0; i < wanted.Count; i++)
        {
            var at = Listed.IndexOf(wanted[i]);
            if (at < 0) Listed.Insert(i, wanted[i]);
            else if (at != i) Listed.Move(at, i);
        }
        foreach (var row in Rows) row.IsFirst = wanted.Count > 0 && row == wanted[0];
        HasMatch = wanted.Count > 0;
        isWanted = HasMatch || all;
        Changed("");
    }
}
