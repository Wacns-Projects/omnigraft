using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using OmniGraft.Core;

namespace OmniGraft.App;

internal enum Period { Today, Week, Month, All, Own }
internal enum SplitBy { Account, Model, Project, Chat }

/// <summary>One column of the chart. Height is a part of the highest, from 0 to 1.</summary>
internal sealed record TokenBar(string Spoken, double Height)
{
    public GridLength Above => new(1 - Height, GridUnitType.Star);
    public GridLength Filled => new(Height, GridUnitType.Star);
    /// How the column is made up, from the bottom, in parts that add up to 1. Empty for one that isn't split by app.
    public IReadOnlyList<(Provider App, double Share)> Parts { get; init; } = [];
    public override string ToString() => Spoken;
}

/// <summary>An app in the legend.</summary>
internal sealed record AppKey(Provider Provider)
{
    public string Name => Providers.Label(Provider);
}

/// <summary>The limits of one account that are running now.</summary>
internal sealed record LimitGroup(string Name, Provider Provider, IReadOnlyList<TokenLine> Lines);

/// <summary>One line of the list. Share is a percentage of the largest line. Chat is the key of a chat that can be opened; it holds a folder, so it is never shown.</summary>
internal sealed record TokenLine(string Name, string Detail, string Tokens, string Price, double Share, string Chat = "")
{
    /// Whether it is compared with the largest line, by a bar.
    public bool Compares { get; init; } = true;
    /// The app the whole line belongs to, for its colour. Null for one that several apps share, and where nothing is coloured.
    public Provider? Provider { get; init; }
    /// The names of its apps, where the name of the line doesn't have them.
    public string Apps { get; init; } = "";
    /// The limit and its account apart, where the line is about one.
    public string Limit { get; init; } = "";
    public string Owner { get; init; } = "";
    public LimitRow? Read { get; init; }
    public bool IsRead => Read is not null;
    public string AsOf { get; init; } = "";
    /// What is left or used of the limit, in words.
    public string LimitText => Read is { } read ? read.LeftText + AsOf : Phrase.Of("Not known", "a limit");
    public string LimitSpoken => Phrase.Of($"{Name} limit, {LimitText}{Read?.SpokenMark}");
    public string Under => string.Join(Phrase.Comma, new[] { Apps, Detail }.Where(t => t.Length > 0));
    public bool Opens => Chat.Length > 0;
    public string OpenText => Phrase.Of($"Show the replies of {Name}, {Detail}");
    public string PriceText => Price.Length > 0 ? Price : "-";
    /// Without a number, the app saved none, and that isn't zero.
    public string TokensText => Tokens.Length > 0 ? Phrase.Of($"{Tokens} tokens") : Phrase.Of("tokens not recorded");
    public override string ToString() => Tokens.Length == 0 ? $"{Name}, {TokensText}" : $"{Name}, {TokensText}, {(Price.Length > 0 ? Price : Phrase.Of("no known price"))}";
}

/// <summary>The window of a limit that is running now: from its last reset to the next. Used is whether any of the limit is gone.</summary>
internal sealed record WindowStart(Account Account, string Label, DateTimeOffset Start, DateTimeOffset Resets, bool Used = true)
{
    /// The limit itself, as last read. Null when it isn't known.
    public LimitRow? Read { get; init; }
    /// When that was, once it matters.
    public string AsOf { get; init; } = "";
}

/// <summary>A model or project the window can be narrowed to. Name is its path when two projects have the same name. Chosen is shared by the whole list.</summary>
internal sealed class FilterChoice((string Key, string Name, string Path) what, HashSet<string> chosen, Action changed) : Observable
{
    public (string Key, string Name, string Path) What => what;
    public string Name => what.Name;
    /// Null, or an empty tip would show.
    public string? Path => what.Path.Length > 0 ? what.Path : null;
    public bool IsChosen
    {
        get => chosen.Contains(what.Key);
        set
        {
            if (value ? !chosen.Add(what.Key) : !chosen.Remove(what.Key)) return;
            Changed();
            changed();
        }
    }
    public void Look() => Changed(nameof(IsChosen));
}

/// <summary>The tokens window: what was used in a period, over time and split up. Used from the UI thread only.</summary>
internal sealed partial class TokensModel : Observable
{
    internal const int MostLines = 50;
    /// The list draws all of its lines at once.
    internal const int MostReplies = 200;
    /// More than these are listed only when asked for, or what stands below would be out of reach.
    internal const int FewLines = 8;
    private const int MostDays = 62;
    private const string Every = "";
    /// Neither app was there before. An earlier day typed by mistake would need thousands of columns.
    internal static readonly DateTime Oldest = new(2020, 1, 1);

    private sealed record View(string Total, string Change, string Price, string PriceNote, string Reused, string ReusedNote, string Parts,
        IReadOnlyList<TokenBar> Bars, string From, string To, string Highest, IReadOnlyList<TokenLine> Lines, string More)
    {
        /// The change alone, for a place that says already what it is about.
        public string ChangeAlone { get; init; } = "";
        /// Whether it is about the price and not the tokens.
        public bool IsPriceChange { get; init; }
        /// The replies these figures are made of.
        public IReadOnlyList<(Account Account, TokenUse Use)> Uses { get; init; } = [];
        /// Why the lines add up to more than the total, or "".
        public string Copies { get; init; } = "";
        public DateTime Made { get; init; }
        /// The chat whose replies the lines are, or "".
        public string ChatName { get; init; } = "";
        public string ChatNote { get; init; } = "";
        /// From when on no chats are missing, when that is within the period. Otherwise "".
        public string Missing { get; init; } = "";
        /// "day", "hour" or "month".
        public string Step { get; init; } = "day";
        /// The apps the columns are split by. Empty when there is only one.
        public IReadOnlyList<AppKey> Apps { get; init; } = [];
        /// The column in the middle, and the room to its left that puts its name right below it.
        public string Middle { get; init; } = "";
        public double MiddleFrom { get; init; }
    }

    private static string MayBeDefault => Phrase.Of("Claude Code inside an extra Claude window may be counted under Default.");

    private static readonly View Nothing = new("", "", "", "", "", "", "", [], "", "", "", [], "");

    private readonly IBackend backend;
    private readonly Func<IReadOnlyList<Account>> listed;
    private IReadOnlyList<Account> accounts = [];
    private readonly Func<DateTimeOffset> now;
    private readonly Func<IReadOnlyList<WindowStart>> windows;
    private readonly Func<(IReadOnlyList<Subscription> List, string Problem)> plans;
    private readonly CancellationTokenSource closed;
    private readonly Dictionary<string, TokenCount> counted = [];
    private DateTimeOffset? done;
    /// The accounts as the last count found them.
    private IReadOnlyList<string> found = [];
    /// The accounts without the added folders, at the last look.
    private IReadOnlyList<Account> looked = [];
    private PriceTable prices = new(new());
    /// When each account's records were last begun to be read. What was written after that may not be counted.
    private readonly Dictionary<string, DateTimeOffset> begun = [];
    /// Until when the counts that are shown have everything. Set only together with a count that has ended.
    private readonly Dictionary<string, DateTimeOffset> countedTo = [];
    /// The accounts whose records couldn't be read by the last count.
    private readonly HashSet<string> missing = [];
    /// Those of them whose folder couldn't be found.
    private readonly HashSet<string> away = [];
    private View view = Nothing;
    private ActivityYear? year;
    /// Every reply of the chosen accounts that fits the filter, whatever the period, since when they are complete, and what else to know about them.
    private (IReadOnlyList<TokenUse> Uses, DateTimeOffset Whole, string Note) fitting = ([], default, "");
    /// What the lines about limits were made from.
    private IReadOnlyList<WindowStart> shownWindows = [];
    /// What the lines about plans were made from.
    private (IReadOnlyList<Subscription> List, string Problem) shownPlans = ([], "");
    private Period period = Period.Month;
    private SplitBy split;
    private string account = Every, state = "";
    private bool byPrice = true, counting, relisting;
    /// A folder was added during a count, which knows nothing of it.
    private bool recount;
    private DateTime ownFrom, ownTo;
    /// The last dates that made sense, which are the ones on screen.
    private (DateTime First, DateTime Last) own;
    private string notADate = "";
    private string? openChat;
    /// How erasing went.
    private string answer = "";
    /// Those whose records couldn't be read, and those whose folder can't be found. Named only when it is shown.
    private IReadOnlyList<Account> failed = [], gone = [];
    private string Unread => string.Join(" ", new[]
    {
        failed.Count > 0 ? Phrase.Of($"The records of {And(failed.Select(Title))} couldn’t be read. Try again in a moment.") : "",
        gone.Count > 0 ? Phrase.Count(gone.Count, $"The folder of {And(gone.Select(Title))} can’t be found now, so the last counts are shown.", $"The folders of {And(gone.Select(Title))} can’t be found now, so the last counts are shown.") : "",
    }.Where(t => t.Length > 0));
    /// The parts of a list as they are said, such as “a and b”.
    internal static string And(IEnumerable<string> parts) => parts.DefaultIfEmpty("").Aggregate((all, next) => Phrase.Of($"{all} and {next}"));
    /// Empty shows everything. Not saved, because a window that opens with parts missing would puzzle.
    private readonly HashSet<string> models = [], projects = new(StringComparer.OrdinalIgnoreCase);
    private bool filterOpen, allLines;
    private int asked;

    public TokensModel(IBackend backend, Func<IReadOnlyList<Account>> listed, Func<DateTimeOffset> now, CancellationToken quitting, Func<IReadOnlyList<WindowStart>>? windows = null,
        Func<(IReadOnlyList<Subscription> List, string Problem)>? plans = null)
    {
        (this.backend, this.listed, this.now, this.windows) = (backend, listed, now, windows ?? (() => []));
        this.plans = plans ?? (() => ([], ""));
        var today = now().LocalDateTime.Date;
        own = (ownFrom, ownTo) = (today.AddDays(-29), today);
        LookAtAccounts();
        closed = CancellationTokenSource.CreateLinkedTokenSource(quitting);
    }

    /// They can be added, renamed and removed while the window is open.
    private void LookAtAccounts()
    {
        var all = looked = listed();
        accounts = [.. all, .. TokenPlaces.Accounts(Choices, all)];
        foreach (var gone in counted.Keys.Except(accounts.Select(Key)).ToList()) counted.Remove(gone);
        foreach (var gone in begun.Keys.Except(accounts.Select(Key)).ToList()) begun.Remove(gone);
        foreach (var gone in countedTo.Keys.Except(accounts.Select(Key)).ToList()) countedTo.Remove(gone);
        missing.IntersectWith(accounts.Select(Key));
        away.IntersectWith(missing);
        if (account != Every && accounts.All(a => Key(a) != account)) account = Every;
        List<KeyValuePair<string, string>> choices = [new(Every, Phrase.Of("All accounts")), .. accounts.Select(a => new KeyValuePair<string, string>(Key(a), Title(a)))];
        if (choices.SequenceEqual(AccountChoices)) return;
        // The box would show nothing if its list changed under a choice, so it has none meanwhile.
        relisting = true;
        Changed(nameof(Account));
        AccountChoices = choices;
        Changed(nameof(AccountChoices));
        relisting = false;
        Changed(nameof(Account));
    }

    public Period Period { get => period; set { if (value != period) openChat = null; Set(ref period, value); notADate = ""; Changed(nameof(IsOwn)); _ = ShowAsync(); } }
    public bool IsOwn => period == Period.Own && IsOn;
    /// The first and last day of the person's own dates, both included. A box that was emptied hands back null.
    public DateTime? OwnFrom { get => ownFrom; set => Choose(value ?? ownFrom, ownTo); }
    public DateTime? OwnTo { get => ownTo; set => Choose(ownFrom, value ?? ownTo); }
    /// Both boxes keep what was chosen, so that they can be changed in any order.
    public string DateProblem => notADate.Length > 0 ? notADate : ownFrom > ownTo ? Phrase.Of("The first day must not be after the last day.") : "";

    private void Choose(DateTime first, DateTime last)
    {
        (ownFrom, ownTo, notADate) = (first.Date, last.Date, "");
        Changed(nameof(OwnFrom));
        Changed(nameof(OwnTo));
        Changed(nameof(DateProblem));
        if (ownFrom > ownTo) return;
        if (own != (ownFrom, ownTo)) openChat = null;
        own = (ownFrom, ownTo);
        _ = ShowAsync();
    }

    /// The box goes back to the day it had.
    public void RefuseDate(string text)
    {
        notADate = Phrase.Of($"“{text}” isn’t a date. Type one like {now().LocalDateTime.ToString("d", Wording.Dates)}.");
        Changed(nameof(DateProblem));
    }

    /// What was refused is no longer in the box.
    public void ForgetRefused()
    {
        if (notADate.Length == 0) return;
        notADate = "";
        Changed(nameof(DateProblem));
    }

    public SplitBy Split { get => split; set { if (value != split) (openChat, allLines) = (null, false); Set(ref split, value); _ = ShowAsync(); } }
    /// Whether the chart and the order of the list follow the price instead of the number of tokens.
    public bool ByPrice { get => byPrice; set { Set(ref byPrice, value); _ = ShowAsync(); } }
    /// A list that is being filled hands back null.
    public string? Account { get => relisting ? null : account; set { if (value is null) return; if (value != account) openChat = null; Set(ref account, value); _ = ShowAsync(); } }
    public IReadOnlyList<KeyValuePair<string, string>> AccountChoices { get; private set; } = [];

    /// Every model and project of the chosen accounts, whatever the period.
    public ObservableCollection<FilterChoice> Models { get; } = [];
    public ObservableCollection<FilterChoice> Projects { get; } = [];
    public bool CanFilter => Models.Count > 0;
    public bool IsFilterOpen { get => filterOpen && CanFilter; set { Set(ref filterOpen, value); } }
    public bool IsFiltered => models.Count + projects.Count > 0;
    public string FilterText => IsFiltered ? Phrase.Of($"F_ilter: {string.Join(Phrase.Comma, new[]
    {
        models.Count == 0 ? "" : Phrase.Count(models.Count, $"1 model", $"{Numbers.Count(models.Count):count} models"),
        projects.Count == 0 ? "" : Phrase.Count(projects.Count, $"1 project", $"{Numbers.Count(projects.Count):count} projects"),
    }.Where(t => t.Length > 0))}") : Phrase.Of("F_ilter");

    public void ShowEverything()
    {
        models.Clear();
        projects.Clear();
        foreach (var choice in Models.Concat(Projects)) choice.Look();
        Filtered();
    }

    private void Filtered()
    {
        openChat = null;
        Changed(nameof(IsFiltered));
        Changed(nameof(FilterText));
        _ = ShowAsync();
    }

    /// Changes only what is different, so that the keyboard stays where it is.
    private void Fill(ObservableCollection<FilterChoice> list, List<(string Key, string Name, string Path)> wanted, HashSet<string> chosen)
    {
        var stays = wanted.ToHashSet();
        for (var i = 0; i < wanted.Count; i++)
        {
            while (i < list.Count && !stays.Contains(list[i].What)) list.RemoveAt(i);
            if (i == list.Count || list[i].What != wanted[i]) list.Insert(i, new(wanted[i], chosen, Filtered));
        }
        while (list.Count > wanted.Count) list.RemoveAt(list.Count - 1);
    }

    public string Total => view.Total;
    public string Change => view.Change;
    public string Price => view.Price;
    public string PriceNote => view.PriceNote;
    public string Reused => view.Reused;
    public string ReusedNote => view.ReusedNote;
    public string Parts => view.Parts;
    public IReadOnlyList<TokenBar> Bars => view.Bars;
    public string From => view.From;
    public string To => view.To;
    public string Highest => view.Highest;
    public IReadOnlyList<AppKey> Apps => view.Apps;
    public string Middle => view.Middle;
    public GridLength BeforeMiddle => new(view.MiddleFrom, GridUnitType.Star);
    public GridLength AfterMiddle => new(1 - view.MiddleFrom, GridUnitType.Star);
    public IReadOnlyList<TokenLine> Lines => view.Lines;
    /// The first of them, until the person asks for all. The replies of a chat are always all there, as the last ones matter most.
    public IReadOnlyList<TokenLine> ShownLines => !HasMany || allLines ? Lines : few;
    /// Kept, because a new list would take the keyboard's place with it.
    private IReadOnlyList<TokenLine> few = [];
    public bool HasMany => !InChat && Lines.Count > FewLines + 2;
    public string ManyText => allLines ? Phrase.Of("S_how fewer") : Phrase.Of($"S_how all {Numbers.Count(Lines.Count)}");
    public void ShowMany()
    {
        allLines = !allLines;
        Changed(nameof(ShownLines));
        Changed(nameof(ManyText));
        Changed(nameof(More));
    }
    public string More => $"{(HasMany && !allLines ? "" : view.More)} {view.Copies}".Trim();
    private static string HasCopies => Phrase.Of("These add up to more than the total, because a copied conversation counts at each account that has it, and once in the total.");

    /// The change stands with the figure that it is about.
    public string PriceChange => view.IsPriceChange ? view.ChangeAlone : "";
    public string TokensChange => view.IsPriceChange ? "" : view.ChangeAlone;
    /// A chat is named by its project and time, never by its text.
    public string ChatName => view.ChatName;
    public string ChatNote => view.ChatNote;
    public bool InChat => view.ChatName.Length > 0;
    public bool IsSplit => !InChat;

    /// Lists the replies of a chat in place of the chats, until something else is chosen.
    public Task OpenChatAsync(string chat) { openChat = chat; return ShowAsync(); }
    public Task CloseChatAsync() { openChat = null; return ShowAsync(); }

    /// The tokens since each limit last reset. They follow the account and the filter, but not the period, because each window begins at a time of its own.
    public IReadOnlyList<TokenLine> SinceReset { get; private set; } = [];
    public bool HasReset => SinceReset.Count > 0;
    public IReadOnlyList<LimitGroup> LimitGroups { get; private set; } = [];
    public string LimitsNote => Phrase.Of(SinceReset.Any(l => l.Read is { ShowsUsed: true }) ? "A bar shows how much of the limit is used, as last read." : "A bar shows how much of the limit is left, as last read.") + " "
        + Phrase.Of("Below it are the tokens counted on this PC since the reset, whoever was signed in, and their estimated API price, which is not a bill. The limit also counts use on other devices and in the apps.");
    public MarkKey? LimitsMark => MarkKey.For(SinceReset.Select(l => l.Read));

    /// The last 30 days of each account beside the price of its plans. They follow the account, but neither the period nor the filter, because a plan is paid by the month and for every model.
    public IReadOnlyList<PlanLine> Plans { get; private set; } = [];
    public string PlansScale => Plans.All(p => p.Times is null) ? "" : Phrase.Of("The plan price, 100%. A bar going past it means the same use would cost more through the API than your plan.") + GoesOn;
    private string GoesOn => Plans.Any(p => p.Times > p.Scale) ? " " + Phrase.Of($"A bar with an arrow goes on past {$"{PlanValue.Most * 100:0}%"}.") : "";
    public MarkKey? PlansMark => PlansScale is { Length: > 0 } its
        ? new(its, Phrase.Of("the plan price, 100%. A bar going past it means the same use would cost more through the API than your plan.", "inside a sentence") + GoesOn) : null;
    /// Which accounts were used without a price to compare with, or why the list of subscriptions can't be read.
    public string PlansNote { get; private set; } = "";
    public bool HasPlans => IsOn && (Plans.Count > 0 || PlansNote.Length > 0);
    public bool HasNoPlans => IsOn && !HasPlans && IsSettled;

    /// The month so far beside the budget, for every account, whatever is chosen here. Null without one.
    public BudgetState? Month { get; private set; }
    public string MonthText => IsOff ? "" : Month is { } month ? month.Reached ? Phrase.Of($"This month: {month.Amounts}. The budget is reached.") : Phrase.Of($"This month: {month.Amounts}.")
        : Choices.Budget is not { } budget ? ""
        : Budget.Compares(Choices) ? "" : Phrase.Of($"Your budget is {Budget.Written(budget)}. To compare it, choose {budget.Currency} under More > Prices and currency, or save an amount in {Choices.Currency}.");
    public string BudgetLabel => Phrase.Of($"Bu_dget for a month, in {Choices.Currency}");
    public string BudgetName => Phrase.Of($"Budget for a month, in {Choices.Currency}");
    private string budgetText = "", filledIn = "", budgetAnswer = "";
    /// What is in the box, saved or not.
    /// Not saved yet.
    public bool HasTypedBudget => budgetText.Trim() != filledIn;
    public string BudgetText { get => budgetText; set { if (value == budgetText) return; isFromBefore = false; Set(ref budgetText, value); AnswerBudget(""); } }
    /// Beside the button.
    public string BudgetAnswer => budgetAnswer;
    private void AnswerBudget(string text, bool refuses = false) { (budgetAnswer, isRefused) = (text, refuses); Changed(nameof(BudgetAnswer)); }
    /// The amount in the box was refused, and it is still there.
    private bool isRefused;
    /// It couldn't be read before the form of numbers changed. Read in the new one it could be another number than was meant, so it waits until the person types it again.
    private bool isFromBefore;
    private void RefuseBudget(string text) => AnswerBudget((isFromBefore ? Phrase.Of($"“{text}” was typed before the form of numbers changed, so it could mean another number now. Type it again, like {Numbers.Example(80.5)}.")
        : Numbers.Read(text).Unclear is { Length: > 0 } unclear ? unclear : Phrase.Of($"“{text}” isn’t an amount. Type a number above 0, like {Numbers.Example(80.5)}.")) + " " + Phrase.Of("Nothing has changed yet."), refuses: true);

    public bool TellBudget
    {
        get => Choices.TellBudget;
        set
        {
            if (value != Choices.TellBudget) AnswerBudget(Save(now => now with { TellBudget = value }));
            Changed();
        }
    }

    /// What was typed and not saved yet stays.
    private void FillBudget()
    {
        var saved = Choices.Budget is { } budget && budget.Currency == Choices.Currency ? Numbers.ToType(budget.Amount) : "";
        if (budgetText == filledIn) budgetText = saved;
        filledIn = saved;
        // By chance it is what is saved.
        if (budgetText == filledIn && isFromBefore) { isFromBefore = false; AnswerBudget(""); }
    }

    /// An empty box takes the budget away.
    public void SaveBudget()
    {
        var (text, currency) = (budgetText.Trim(), Choices.Currency);
        // First, or a number too large for the other kind would fail.
        var amount = !isFromBefore && Wording.Number(text) is { } number && number < (double)TokenChoices.BudgetLimit ? Math.Round((decimal)number, 2, MidpointRounding.AwayFromZero) : 0;
        if (text.Length == 0 && Choices.Budget is null) { AnswerBudget(Phrase.Of("Type an amount first.")); return; }
        if (text.Length > 0 && !TokenChoices.FitsBudget(amount)) { RefuseBudget(text); return; }
        var problem = Save(now => now with { Budget = text.Length == 0 ? null : new(amount, currency) });
        if (problem.Length == 0) { budgetText = filledIn; Changed(nameof(BudgetText)); }
        AnswerBudget(problem.Length > 0 ? problem : Phrase.Of(text.Length == 0 ? "The budget is removed." : "Saved."));
    }

    /// Every model that was counted, whatever is chosen here, and every one with a price of its own. Those without a price come first.
    public IReadOnlyList<string> PricedModels() =>
        counted.Values.SelectMany(c => c.Uses).Select(u => u.Model).Distinct().Select(Prices.Name).Concat(Choices.Prices.Keys).Concat(Choices.SameAs.Keys).Distinct()
            .OrderBy(n => PriceFor(n) is not null).ThenBy(n => n, StringComparer.Ordinal).ToList();
    public Price? PriceFor(string name) => prices.For(name);
    public TokenChoices Choices { get; private set; } = new();
    /// Why the person's own prices aren't used, or "".
    public string ChoicesProblem { get; private set; } = "";

    private void ReadChoices()
    {
        try { (Choices, ChoicesProblem) = (backend.LoadTokenChoices(), ""); }
        catch (GraftException e) { (Choices, ChoicesProblem) = (new() { Places = Choices.Places }, e.Message + " " + Phrase.Of("Until then, list prices and US dollars are used, new chats aren’t counted and folders you added may be missing.")); }
        prices = new(Choices);
        FillBudget();
    }

    /// The file may have been put right since the last count.
    public Task LookAtChoicesAsync()
    {
        var before = Problem;
        ReadChoices();
        if (Problem != before) Changed(nameof(Problem));
        return ShowAsync();
    }

    /// Changes what is saved, which can be more than was read last. Says what went wrong, or nothing.
    public string Save(Func<TokenChoices, TokenChoices> change)
    {
        try { (Choices, ChoicesProblem) = (backend.ChangeTokenChoices(change), ""); }
        catch (Exception e) when (IsUnreadable(e)) { return App.Problem.Describe(e, Phrase.Of("This couldn’t be saved.")); }
        prices = new(Choices);
        FillBudget();
        _ = ShowAsync();
        return "";
    }

    /// The calendar follows the account and the measure, but not the period.
    public IReadOnlyList<ActivityDay>? Year => year?.Days;
    public bool HasYear => year is { ActiveDays: > 0 };
    public string YearText => year?.Summary ?? "";
    public string DaysUsed => year?.UsedAlone ?? "";
    public string Streak => year is { StreakAlone: { Length: > 0 } running } ? running : Phrase.Of("None", "no streak");
    public string LongestStreak => year?.LongestAlone ?? "";
    public string YearNote => $"{Phrase.Of(byPrice ? "A stronger colour means a higher price." : "A stronger colour means more tokens.")} {year?.Note}".TrimEnd();

    public string ChartName => view.Step switch
    {
        "hour" => Phrase.Of(byPrice ? "Estimated price per hour" : "Tokens per hour"),
        "month" => Phrase.Of(byPrice ? "Estimated price per month" : "Tokens per month"),
        _ => Phrase.Of(byPrice ? "Estimated price per day" : "Tokens per day"),
    };
    public bool HasUse => view.Lines.Count > 0;
    /// What is on screen comes from a count. A later count leaves it there until it knows better, or the page would jump.
    private bool IsSettled => !counting || done is not null;
    public bool IsEmpty => IsSettled && !HasUse && Unread.Length == 0 && !IsOff;
    public string EmptyText => Phrase.Of(IsFiltered ? "No tokens fit this period and filter." : "No tokens were used in this period.");
    public string EmptyHint =>
        counted.Values.All(c => c.Uses.Count == 0) ? Phrase.Of($"What you do with {Tools} on this PC shows up here after the next count.")
        : Phrase.Of(IsFiltered ? "Choose another period, or take something out of the filter." : "Choose a longer period or another account.");
    /// Kimi and Grok only for somebody who has them.
    private string Tools
    {
        get
        {
            string[] all = ["Claude Code", "Codex", "Antigravity", .. Has(Provider.Kimi) ? ["Kimi Code"] : Array.Empty<string>(), .. Has(Provider.Grok) ? ["Grok Build"] : Array.Empty<string>()];
            return Phrase.Of($"{string.Join(Phrase.Comma, all.SkipLast(1))} or {all[^1]}");
        }
    }
    private bool Has(Provider app) => accounts.Any(a => a.Provider == app);
    /// The first count, when there is nothing to show yet.
    public bool IsFirstCount => !IsSettled && !HasUse && IsOn;
    public bool HasNoReset => !HasReset && !IsFirstCount && !HasLooks;
    public bool HasNoYear => !HasYear && !IsFirstCount;
    /// It may only seem that nothing was used.
    public bool IsUnread => IsSettled && !HasUse && Unread.Length > 0 && IsOn;
    public string UnreadText => Phrase.Of("Some records couldn’t be read, and the others show no use here.");
    public string NoYearText => Unread.Length > 0 ? UnreadText : Phrase.Of(IsFiltered ? "No tokens of the last year fit this filter." : "No tokens were used in the last year.");
    public string Missing => view.Missing;

    /// What is being counted, or when that was last done.
    public string State => counting ? state : answer.Length > 0 ? answer : done is { } at ? Phrase.Of($"Counted {Wording.At(at, now())}") : "";
    private void Say(string text) { state = text; Changed(nameof(State)); }
    /// What the last count couldn’t read, and why the person’s own prices aren’t used.
    public string Problem => $"{Unread} {ChoicesProblem}".Trim();
    public bool CanCount => !counting;
    /// Nothing is counted, and no counts are kept.
    public bool IsOff => Choices.Off;
    public bool IsOn => !IsOff;
    public bool CanRefresh => CanCount && IsOn;
    /// Why counting couldn't be turned on, beside its button.
    public string OnAnswer { get; private set; } = "";

    public string About => string.Join(" ", new[]
    {
        Estimate, Phrase.Of("It is not what your plan costs."), InCurrency, Phrase.Of("OmniGraft reads only the counts in the chat records on this PC, and sends nothing anywhere."), MayBeDefault,
        accounts.Any(a => a.Provider == Provider.Antigravity) ? Phrase.Of("Many replies of Antigravity don’t name their model, and OmniGraft knows no prices for Gemini.") : "",
        Has(Provider.Kimi) ? Phrase.Of("Requests that you stop or that fail aren’t in Kimi’s records, and those whose tokens it only estimated are left out. Names such as kimi-for-coding stand for changing models and have no list price.") : "",
        Has(Provider.Grok) ? Phrase.Of("Grok saves counts only since version 1.0.14, and none for shortening a conversation. A turn of Grok that you stop is counted only if another one ends before Grok is closed.") : "",
        Has(Provider.Kimi) || Has(Provider.Grok) ? Phrase.Of("So what you really used can be higher.") : "",
    }.Where(t => t.Length > 0));

    private string InCurrency
    {
        get
        {
            if (Choices.IsInDollars) return "";
            var rate = $"{Choices.Rate.ToString("0.##########", Numbers.Of())} {Choices.Currency}";
            return Choices.RateSet is { } day ? Phrase.Of($"It is shown in {Choices.Currency} at the rate you typed on {Date(day)}: 1 US dollar is {rate}.")
                : Phrase.Of($"It is shown in {Choices.Currency} at the rate you typed: 1 US dollar is {rate}.");
        }
    }
    internal static string Date(DateOnly day) => day.ToDateTime(default).ToString("d MMMM yyyy", Wording.Dates);
    public DateOnly Today => DateOnly.FromDateTime(now().LocalDateTime);
    private string Estimate => Choices.Changes is > 0 and var many
        ? Phrase.Count(many, $"The price is an estimate of what these tokens would cost through the API, at list prices of {Date(Prices.Checked)}, with your change to 1 model.",
            $"The price is an estimate of what these tokens would cost through the API, at list prices of {Date(Prices.Checked)}, with your changes to {Numbers.Count(many):count} models.")
        : Phrase.Of($"The price is an estimate of what these tokens would cost through the API, at list prices of {Date(Prices.Checked)}.");

    private static string Key(Account a) => $"{a.Provider}/{a.DataDir}";
    private static string Title(Account a) => ChatsModel.TitleOf(a);

    /// Shows the last count at once, then adds what is new. One that nobody asked for doesn't name each account, a text that can take more lines.
    public async Task CountAsync(bool again = false, bool quiet = false)
    {
        if (counting) return;
        counting = true;
        state = Phrase.Of("Counting…");
        (answer, OnAnswer) = ("", "");
        ReadChoices();
        LookAtAccounts();
        found = Names(looked);
        if (IsOff) (again, state, failed, gone) = (false, "", [], []);
        Changed("");
        var cancel = closed.Token;
        try
        {
            if (IsOff)
            {
                await ClearAsync();
                try { await Task.Run(backend.FinishErasingTokens, cancel); }
                catch (Exception e) when (IsUnreadable(e)) { answer = App.Problem.Describe(e, Phrase.Of("Some counts couldn’t be erased.")); }
            }
            else if (!again && counted.Count == 0)
            {
                foreach (var a in accounts)
                    try { counted[Key(a)] = await Task.Run(() => backend.SavedTokens(a), cancel); }
                    catch (Exception e) when (IsUnreadable(e)) { } // Counting it, below, says so.
                await ShowAsync();
            }
            // Nothing is counted, but the prices in use may have changed.
            if (ChoicesProblem.Length > 0) await ShowAsync();
            var (unread, lost) = (new List<Account>(), new List<Account>());
            // A file that can't be read may say that counting is off.
            foreach (var a in IsOff || ChoicesProblem.Length > 0 ? [] : accounts)
            {
                if (!IsListed(a)) continue;
                // Also when it can't be read, or every look would try again and say so.
                begun[Key(a)] = now();
                away.Remove(Key(a));
                try
                {
                    // Made here, so that it reports on this thread.
                    var progress = new Progress<double>(part => { if (counting && !quiet) Say(Phrase.Of($"Counting {Title(a)}: {$"{Math.Floor(part * 100):0}%"}")); });
                    if (await backend.CountWhileListedAsync(a, () => IsListed(a), again, progress, cancel) is { } count) (counted[Key(a)], countedTo[Key(a)]) = (count, begun[Key(a)]);
                    else counted.Remove(Key(a));
                    missing.Remove(Key(a));
                    if (IsListed(a) && await Task.Run(() => TokenPlaces.IsGone(a))) { lost.Add(a); missing.Add(Key(a)); away.Add(Key(a)); }
                }
                catch (Exception e) when (IsUnreadable(e)) { unread.Add(a); missing.Add(Key(a)); }
                await ShowAsync();
            }
            (failed, gone) = (unread, lost);
            if (Problem.Length > 0) Changed(nameof(Problem));
            if (IsOn && ChoicesProblem.Length == 0) done = now();
        }
        catch (OperationCanceledException) { }
        finally
        {
            counting = false;
            Changed("");
        }
        if (!recount || cancel.IsCancellationRequested) return;
        recount = false;
        await CountAsync();
    }

    /// Another clock or form of numbers was chosen. What was typed for the budget and isn't saved yet is written in the new form too, or it would be read as another number.
    public Task TimesChanged()
    {
        if (budgetForm != Numbers.Of() && budgetText != filledIn && budgetText.Trim().Length > 0)
        {
            if (!isFromBefore && Numbers.Read(budgetText, budgetForm).Exact is { } typed) budgetText = Numbers.ToType(typed);
            else isFromBefore = true;
        }
        budgetForm = Numbers.Of();
        FillBudget();
        if (isFromBefore || isRefused) RefuseBudget(budgetText.Trim());
        Changed("");
        return ShowAsync();
    }
    /// The form that the box for the budget is written in.
    private NumberFormatInfo budgetForm = Numbers.Of();

    /// The names were hidden, or can be seen again. Everything with one is added up anew.
    public Task NamesChanged()
    {
        LookAtAccounts();
        if (found.Count > 0) found = Names(looked);
        (answer, OnAnswer) = (HiddenNames.Said(answer, ""), HiddenNames.Said(OnAnswer, ""));
        if (counting) state = Phrase.Of("Counting…");
        Changed("");
        return ShowAsync();
    }

    private Task ClearAsync()
    {
        counted.Clear();
        begun.Clear();
        countedTo.Clear();
        missing.Clear();
        away.Clear();
        (openChat, done) = (null, null);
        return ShowAsync();
    }

    /// What the person has to know before they erase the counts.
    public string EraseQuestion => Phrase.Of("Erase all token counts and stop counting?") + "\n\n"
        + (counted.Values.SelectMany(c => c.Uses).Select(u => u.At).DefaultIfEmpty(DateTimeOffset.MaxValue).Min() is var first && first < DateTimeOffset.MaxValue
            ? Phrase.Of($"The counts go back to {Date(DateOnly.FromDateTime(first.LocalDateTime))}.") + " " : "")
        + Phrase.Of("Claude Code deletes old chats after a while, and chats that are gone can’t be counted again, even if you turn counting on later. This can’t be undone.") + "\n\n"
        + Phrase.Of("The chats of Claude and Codex stay as they are, and so do your prices, currency, budget and list of folders.");

    /// Deletes every count and stops counting. Says how it went beside the buttons.
    public async Task EraseAsync()
    {
        if (counting) return;
        // Nothing may be counted meanwhile.
        (counting, state, failed, gone, OnAnswer) = (true, Phrase.Of("Erasing…"), [], [], "");
        Changed("");
        try
        {
            await Task.Run(backend.EraseTokens);
            answer = Phrase.Of("The counts are erased.");
        }
        catch (Exception e) when (IsUnreadable(e)) { answer = App.Problem.Describe(e, Phrase.Of("The counts couldn’t be erased.")); }
        try
        {
            ReadChoices();
            // It is a long text, which the bar has no room for.
            if (ChoicesProblem.Length > 0) answer = Phrase.Of("Nothing was erased. The reason is above.");
            // Even when a file is left, it is not shown again.
            if (IsOff) await ClearAsync();
        }
        finally
        {
            counting = false;
            Changed("");
        }
    }

    public async Task TurnOnAsync()
    {
        var problem = "";
        // What couldn't be erased would be there again once counting is on.
        try { await Task.Run(backend.FinishErasingTokens); }
        catch (Exception e) when (IsUnreadable(e)) { problem = App.Problem.Describe(e, Phrase.Of("Some counts couldn’t be erased.")); }
        if (problem.Length == 0) problem = Save(now => now with { Off = false });
        if (problem.Length > 0)
        {
            OnAnswer = problem;
            Changed(nameof(OnAnswer));
        }
        else await CountAsync();
    }

    /// Counts the chats of a .claude or .codex folder beside those of the accounts. Gives the folder, or why not.
    public async Task<(TokenPlace? Added, string Problem)> AddPlaceAsync(string folder)
    {
        try
        {
            var (provider, real) = await Task.Run(() => TokenPlaces.Look(folder));
            if (Save(now => TokenPlaces.With(now, provider, real, listed())) is { Length: > 0 } problem) return (null, problem);
            LookAtAccounts();
            _ = CountSoonAsync();
            return (Choices.Places[^1], "");
        }
        catch (Exception e) when (IsUnreadable(e)) { return (null, App.Problem.Describe(e, Phrase.Of("The folder couldn’t be read."))); }
    }

    private Task CountSoonAsync()
    {
        recount = counting;
        return counting ? Task.CompletedTask : CountAsync();
    }

    /// Says what went wrong, or nothing.
    public string RenamePlace(TokenPlace place, string name)
    {
        var problem = Save(now => TokenPlaces.Renamed(now, place, name, listed()));
        if (problem.Length == 0) LookAtAccounts();
        return problem;
    }

    /// Takes a folder off the list and deletes its counts, never the folder. Says what went wrong, or nothing.
    public async Task<string> RemovePlaceAsync(TokenPlace place)
    {
        if (Save(now => TokenPlaces.Without(now, place)) is { Length: > 0 } problem) return problem;
        LookAtAccounts();
        var shown = ShowAsync();
        try { if (!TokenPlaces.SharesCounts(place, listed())) await Task.Run(() => backend.ForgetTokens(place.ToAccount())); }
        catch (Exception e) when (IsUnreadable(e)) { return App.Problem.Describe(e, Phrase.Of("The folder is off the list, but its counts couldn’t be deleted.")); }
        await shown;
        return "";
    }

    /// Why a folder's chats aren't counted now, or "".
    public async Task<string> PlaceStateAsync(TokenPlace place) =>
        await Task.Run(() => TokenPlaces.IsGone(place.ToAccount()))
            ? (TokenPlaces.LinuxOf(place.Folder) is { } linux ? Phrase.Of($"Linux ({linux}) isn’t running, or the folder can’t be found in it.") : Phrase.Of("The folder can’t be found now.")) + " " + Phrase.Of("Its last counts are still shown.")
        : accounts.All(a => Key(a) != Key(place.ToAccount())) ? Phrase.Of("Not counted, because it is the same as, inside or around a folder that is counted already.") : "";

    private bool IsListed(Account a) => a.IsPlace ? Choices.Places.Any(p => Key(p.ToAccount()) == Key(a)) : listed().Any(b => Key(a) == Key(b));
    private static bool IsUnreadable(Exception e) => TokenCounting.IsUnreadable(e);

    public void Close() => closed.Cancel();

    /// "Today" moves on at midnight and a limit's window at its reset, and so does what is on screen.
    public Task LookAgainAsync()
    {
        Changed(nameof(State));
        if (view.Made == default || IsOff) return Task.CompletedTask;
        var running = windows();
        // The last count knows nothing of a window that began after it, and would say that nothing was used. With nothing used that is true,
        // and some services then move the start on with each reading. The clock may also have been ahead, and hidden such a window.
        if (running.Any(w => w.Used && begun.TryGetValue(Key(w.Account), out var from) && (w.Start > from || from > now()))) return CountAsync(quiet: true);
        if (view.Made.Date != now().LocalDateTime.Date || !running.Select(Bare).SequenceEqual(shownWindows.Select(Bare)) || !Same(plans(), shownPlans)) return ShowAsync();
        if (!running.SequenceEqual(shownWindows)) ShowReadings(running);
        // The chosen limit isn't among these after its reset, or while nothing of it is used, and a reading of it can have come.
        else if (lookAt != NoLimit && running.All(w => LookKey(w.Account, w.Label) != lookAt)) _ = LookAsync();
        return Task.CompletedTask;
    }

    /// Without what was read of the limit itself, which changes with every reading and counts no tokens.
    private static WindowStart Bare(WindowStart window) => window with { Read = null, AsOf = "" };

    /// Only the bars of the limits are made again. In the other lists, a new reading would take the place away from the person.
    private void ShowReadings(IReadOnlyList<WindowStart> running)
    {
        var read = running.ToLookup(w => (Title(w.Account), Wording.LimitName(w.Label)));
        SinceReset = SinceReset.Select(l => read[(l.Owner, l.Limit)].FirstOrDefault() is { } w ? l with { Read = w.Read, AsOf = w.AsOf } : l).ToList();
        shownWindows = running;
        GroupLimits();
        foreach (var name in new[] { nameof(SinceReset), nameof(LimitGroups), nameof(LimitsNote), nameof(LimitsMark) }) Changed(name);
        ListLooks();
    }

    private void GroupLimits() => LimitGroups = SinceReset.GroupBy(l => l.Owner).Select(g => new LimitGroup(g.Key, g.First().Provider!.Value, g.ToList())).ToList();

    /// The person came back to the page, maybe days after the last count, or with another account.
    public Task ComeBackAsync() =>
        IsOn && !counting && (done is not { } at || (now() - at).Duration() > Fresh || !found.SequenceEqual(Names(listed()))) ? CountAsync(quiet: true) : LookAgainAsync();

    /// How long a count is good enough for someone who comes back.
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(3);
    private static List<string> Names(IReadOnlyList<Account> its) => its.Select(a => $"{Key(a)} {Title(a)}").ToList();

    private static bool Same((IReadOnlyList<Subscription> List, string Problem) one, (IReadOnlyList<Subscription> List, string Problem) other) =>
        one.Problem == other.Problem && one.List.SequenceEqual(other.List);

    /// The replies on screen, for a file.
    public Task<string> ExportAsync()
    {
        var (shown, own) = (view.Uses, prices);
        return Task.Run(() => TokenExport.Csv(shown, own));
    }

    /// Not during a count, which would leave out what isn't counted yet.
    public bool CanPicture => !counting && fitting.Uses.Count > 0;

    /// The period on screen, then each year with a reply.
    public IReadOnlyList<RecapPeriod> RecapPeriods()
    {
        var time = now().LocalDateTime;
        var (first, end, _) = Start(time);
        var (title, name) = period switch
        {
            Period.Today => (Phrase.Of("Today"), Phrase.Of("On screen: today")),
            Period.Week => (Phrase.Of("Last 7 days"), Phrase.Of("On screen: last 7 days")),
            Period.Month => (Phrase.Of("Last 30 days"), Phrase.Of("On screen: last 30 days")),
            Period.All => (Phrase.Of("All time"), Phrase.Of("On screen: all time")),
            // The dates count only while counting is on.
            _ => (Phrase.Of("My tokens"), IsOwn ? Phrase.Of("On screen: own dates") : Phrase.Of("On screen: my tokens")),
        };
        var (from, to) = period == Period.All ? ((DateOnly?)null, Today) : (DateOnly.FromDateTime(first), DateOnly.FromDateTime(end).AddDays(-1));
        RecapPeriod Year(int year) => new(Phrase.Of($"{year} in review"), Phrase.Of($"{year} in review"), new(year, 1, 1), year < time.Year ? new(year, 12, 31) : Today, IsYear: true);
        return [new(name, title, from, to),
            .. fitting.Uses.Select(u => u.At.LocalDateTime.Year).Distinct().Where(y => y >= Oldest.Year && y <= time.Year).OrderDescending().Select(Year)];
    }

    /// Null when nothing was used in the period.
    public Task<Recap?> RecapAsync(RecapPeriod period)
    {
        var (from, own, weekStart) = (fitting, prices, WeekStart);
        return Task.Run(() => Recap.Of(from.Uses, period, from.Whole, own, weekStart, from.Note));
    }

    private static DayOfWeek WeekStart => System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;

    private List<(Account Account, TokenCount Count)> Chosen() =>
        accounts.Where(a => (account == Every || Key(a) == account) && counted.ContainsKey(Key(a))).Select(a => (a, counted[Key(a)])).ToList();

    /// The first moment, the first moment after it, and the number of days.
    private (DateTime First, DateTime End, int Days) Start(DateTime time)
    {
        var tomorrow = time.Date.AddDays(1);
        if (period == Period.All) return (DateTime.MinValue, DateTime.MaxValue, 0);
        // Days still to come have nothing to show or to compare.
        var (first, end) = period switch
        {
            Period.Today => (time.Date, tomorrow),
            Period.Week => (tomorrow.AddDays(-7), tomorrow),
            Period.Month => (tomorrow.AddDays(-30), tomorrow),
            _ => (own.First > Oldest ? own.First : Oldest, own.Last < tomorrow ? own.Last.AddDays(1) : tomorrow),
        };
        return (first, end, (end - first).Days);
    }

    /// What is being added up now. A box that is ticked can't wait for it, but a test can.
    internal Task Showing { get; private set; } = Task.CompletedTask;
    private Task ShowAsync() => Showing = AddUpAsync();

    private async Task AddUpAsync()
    {
        var turn = ++asked;
        var (uses, moment, running, paid, choice) = (Chosen(), now(), windows(), plans(), (split, byPrice, openChat, prices));
        var time = moment.LocalDateTime;
        var (first, end, days) = Start(time);
        var (onlyModels, onlyProjects) = (models.ToHashSet(models.Comparer), projects.ToHashSet(projects.Comparer));
        var (weekStart, oneAccount) = (WeekStart, account != Every && accounts.Count > 1);
        var unreadable = accounts.Any(a => (account == Every || Key(a) == account) && missing.Contains(Key(a)));
        var incomplete = missing.ToHashSet();
        // The budget is for every account, also those that aren't chosen.
        var (every, notAll) = (counted.Values.ToList(), missing.Count > 0 || accounts.Any(a => !counted.ContainsKey(Key(a))));
        // Hundreds of thousands of replies take a moment to add up.
        var (made, madeYear, fits, sinceReset, compared, month, allModels, allProjects) = await Task.Run(() =>
        {
            var all = uses.SelectMany(a => a.Count.Uses);
            var (inModels, inProjects) = (all.Select(u => u.Model).ToHashSet(models.Comparer), all.Select(u => u.Project).ToHashSet(projects.Comparer));
            // What another account had, or one that was removed, has no box any more to take it off with.
            onlyModels.IntersectWith(inModels);
            onlyProjects.IntersectWith(inProjects);
            bool Fits(TokenUse u) => (onlyModels.Count == 0 || onlyModels.Contains(u.Model)) && (onlyProjects.Count == 0 || onlyProjects.Contains(u.Project));
            var shared = inProjects.CountBy(Folder, StringComparer.CurrentCultureIgnoreCase).Where(f => f.Value > 1).Select(f => f.Key).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
            // A copied conversation is at two accounts, and was paid for once. Its project can differ between them, so what was chosen goes first.
            var once = TokenCopies.Once(uses.SelectMany(a => a.Count.Uses.Where(Fits).Select(u => (a.Account, u))));
            var fitted = once.Select(u => u.Use).ToList();
            var whole = uses.Where(a => a.Count.Uses.Count > 0).Select(a => a.Count.Whole).DefaultIfEmpty().Max();
            var parts = new[] { oneAccount ? Phrase.Of("one account", "what is counted") : "", onlyModels.Count > 0 ? Phrase.Of("some models", "what is counted") : "", onlyProjects.Count > 0 ? Phrase.Of("some projects", "what is counted") : "" }.Where(p => p.Length > 0).ToList();
            return (Make(uses, once, Fits, time, first, end, days, choice.split, choice.byPrice, choice.openChat, choice.prices),
                ActivityYear.Of(fitted, whole, DateOnly.FromDateTime(time), choice.byPrice, weekStart, prices: choice.prices),
                (fitted, whole, $"{(parts.Count > 0 ? Phrase.Of($"Counts only {And(parts)}.") : "")} {(unreadable ? Phrase.Of("Some records couldn’t be read, so tokens may be missing.") : "")}".Trim()),
                running.Join(uses, w => Key(w.Account), a => Key(a.Account), (w, a) => Since(w, a.Count, Fits, moment, choice.prices)).ToList(),
                uses.Where(a => !a.Account.IsPlace).Select(a => Compared(a.Account, a.Count, paid.List, time, incomplete.Contains(Key(a.Account)), choice.prices)).ToList(),
                Budget.Of(every, notAll, time, choice.prices),
                Sorted(inModels.Select(m => (m, ModelOf(m), ""))), Sorted(inProjects.Select(p => (p.ToLowerInvariant(), shared.Contains(Folder(p)) ? HiddenNames.Folder(p) : Folder(p), HiddenNames.Folder(p)))));
        });
        if (turn != asked) return; // Something else was chosen meanwhile.
        models.IntersectWith(onlyModels);
        projects.IntersectWith(onlyProjects);
        Fill(Models, allModels, models);
        Fill(Projects, allProjects, projects);
        (view, year, fitting, SinceReset, shownWindows) = (made with { Made = time }, madeYear, fits, sinceReset, running);
        few = view.Lines.Take(FewLines).ToList();
        GroupLimits();
        Month = month;
        (Plans, shownPlans) = (PlanValue.OnOneScale(compared.Select(c => c.Line).OfType<PlanLine>()), paid);
        var unpaid = compared.Where(c => c is { Line: null, Used: true }).Select(c => c.Name).ToList();
        PlansNote = paid.Problem.Length > 0 ? paid.Problem : unpaid.Count > 0 ? Phrase.Of($"No price in your list for {string.Join(Phrase.Comma, unpaid)}. Add what you pay under Subscriptions and choose the account there.") : "";
        // It has no replies left here, such as after its account was removed.
        if (!InChat) openChat = null;
        Changed("");
        ListLooks();
    }

    private static List<(string Key, string Name, string Path)> Sorted(IEnumerable<(string Key, string Name, string Path)> choices) =>
        choices.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(c => c.Key, StringComparer.Ordinal).ToList();

    private static TokenLine Since(WindowStart window, TokenCount count, Func<TokenUse, bool> fits, DateTimeOffset now, PriceTable prices)
    {
        var sum = TokenSum.Of(count.Uses.Where(u => u.At >= window.Start && fits(u)), prices);
        var isUnknown = count.IsUnknownSince(window.Start.LocalDateTime);
        return new($"{Title(window.Account)}, {Wording.LimitName(window.Label)}",
            count.Whole > window.Start ? Phrase.Of($"Since {Wording.At(window.Start, now)}, resets {Wording.When(window.Resets, now)}. Some chats may be missing")
                : Phrase.Of($"Since {Wording.At(window.Start, now)}, resets {Wording.When(window.Resets, now)}"),
            isUnknown ? "" : TokensOf(sum), isUnknown ? "" : sum.Total == 0 ? Wording.Cost(0, prices.Choices) : PriceOf(sum, prices.Choices), 0)
            { Compares = false, Provider = window.Account.Provider, Owner = Title(window.Account), Limit = Wording.LimitName(window.Label), Read = window.Read, AsOf = window.AsOf };
    }

    private static (string Name, bool Used, PlanLine? Line) Compared(Account account, TokenCount count, IReadOnlyList<Subscription> plans, DateTime time, bool incomplete, PriceTable prices)
    {
        // The same days as "Last 30 days".
        var end = time.Date.AddDays(1);
        var first = end.AddDays(-30);
        var sum = TokenSum.Of(count.Uses.Where(u => u.At.LocalDateTime is var at && at >= first && at < end), prices);
        var own = plans.Where(p => p.Account == MainModel.LinkTo(account) && !p.HasEnded(DateOnly.FromDateTime(time))).ToList();
        return (Title(account), sum.Total > 0, PlanValue.Of(Title(account), own, sum, incomplete || count.Whole.LocalDateTime > first, prices, count.IsUnknownSince(first)) is { } line ? line with { Provider = account.Provider } : null);
    }

    private static View Make(List<(Account Account, TokenCount Count)> accounts, List<(Account Account, TokenUse Use)> once, Func<TokenUse, bool> fits, DateTime time, DateTime first, DateTime end, int days, SplitBy split, bool byPrice, string? openChat, PriceTable prices)
    {
        var every = once.Select(u => (u.Account, u.Use, At: u.Use.At.LocalDateTime)).ToList();
        var chosen = every.Where(u => u.At >= first && u.At < end).ToList();
        // What each account and each of its chats holds, copies too.
        var held = accounts.SelectMany(a => a.Count.Uses.Where(fits).Select(u => (a.Account, Use: u, At: u.At.LocalDateTime))).Where(u => u.At >= first && u.At < end).ToList();
        var isHeld = split is SplitBy.Account or SplitBy.Chat;
        // Only for an app that deletes chats, and not when it keeps them for longer than it has been there.
        var whole = accounts.Where(a => a.Count.Uses.Count > 0).Select(a => a.Count.Whole.LocalDateTime).DefaultIfEmpty().Max();
        var missing = whole > first && whole > Oldest ? Phrase.Of($"Claude chats from before {Date(DateOnly.FromDateTime(whole))} may be missing, because Claude Code deletes old chats.") : "";
        if (chosen.Count == 0) return Nothing with { Missing = missing };
        // How far the period has come.
        var last = time < end ? time : end.AddTicks(-1);

        // Months from before the first count say nothing.
        var begin = days is > 0 and <= MostDays ? first : new[] { first, every.Min(u => u.At).Date }.Max();
        var columns = Columns(begin, last > begin ? last : begin, hours: days == 1);
        // Each reply is priced once, for its column and its app. All other sums of the period are made of these.
        var parts = FillByApp(columns, chosen.Select(u => (u.Use, u.At, u.Account.Provider)), prices);
        var none = TokenSum.Of([]);
        var sums = parts.Select(p => p.Aggregate(none, (a, b) => a + b)).ToList();
        var sum = sums.Aggregate(none, (a, b) => a + b);
        var apps = Enumerable.Range(0, InOrder.Length).Where(a => parts.Any(p => p[a].Replies > 0)).ToList();
        var several = apps.Count > 1;

        // As far into the period before as this one has come, or a day just begun would always look quiet.
        var (change, changeAlone, isPriceChange) = ("", "", false);
        // An app that deletes old chats would make the period before look quiet as well.
        if (days > 0 && accounts.All(a => a.Count.Uses.Count == 0 || a.Count.Whole.LocalDateTime <= first.AddDays(-days)))
        {
            var before = TokenSum.Of(every.Where(u => u.At >= first.AddDays(-days) && u.At <= last.AddDays(-days)).Select(u => u.Use), prices);
            // Tokens without a price would make a price that only seems to fall or rise.
            var priced = byPrice && sum.Unpriced == 0 && before.Unpriced == 0;
            var (is_, was) = priced ? (sum.Cost, before.Cost) : (sum.Total, (double)before.Total);
            // What it is compared with, which fits each of the sentences below.
            var than = days > 1 ? Phrase.Count(days, $"the one day before", $"the {Numbers.Count(days):count} days before", "what use is compared with")
                : first == time.Date ? Phrase.Of("yesterday by this time", "what use is compared with") : Phrase.Of("the day before", "what use is compared with");
            if (was > 0)
            {
                changeAlone = Math.Round((is_ / was - 1) * 100) switch
                {
                    0 => Phrase.Of($"About the same as {than}"),
                    >= 100 => Phrase.Of($"{(is_ / was).ToString("0.#", Numbers.Of())} times {than}"),
                    > 0 and var more => Phrase.Of($"{$"{more:0}%"} more than {than}"),
                    var less => Phrase.Of($"{$"{-less:0}%"} less than {than}"),
                };
                var within = Math.Round((is_ / was - 1) * 100) == 0 ? Phrase.Of($"about the same as {than}", "inside a sentence") : changeAlone;
                change = priced ? Phrase.Of($"Price: {within}") : Phrase.Of($"Tokens: {within}");
                isPriceChange = priced;
            }
        }

        double Measure(TokenSum s) => byPrice ? s.Cost : s.Total;
        string Says(TokenSum s) => byPrice ? PriceOf(s, prices.Choices) is { Length: > 0 } price ? price : Phrase.Of("no known price") : Phrase.Of($"{TokensOf(s)} tokens");

        var highest = sums.Max(Measure);
        string Total(int i) => sums[i].Replies == 0 ? Phrase.Of($"{columns[i].Name}: nothing") : $"{columns[i].Name}: {Says(sums[i])}";
        TokenBar Bar(int i)
        {
            var used = several ? apps.Where(a => parts[i][a].Replies > 0).ToList() : [];
            return new(Total(i) + (used.Count > 0 ? $" ({string.Join(Phrase.Comma, used.Select(a => $"{Providers.Label(InOrder[a])} {Says(parts[i][a])}"))})" : ""), highest > 0 ? Measure(sums[i]) / highest : 0)
                { Parts = Measure(sums[i]) is > 0 and var measure ? used.Where(a => Measure(parts[i][a]) > 0).Select(a => (InOrder[a], Measure(parts[i][a]) / measure)).ToList() : [] };
        }
        var bars = columns.Select((_, i) => Bar(i)).ToList();

        var groups = (isHeld ? held : chosen).GroupBy(u => split switch
        {
            SplitBy.Account => Key(u.Account),
            SplitBy.Model => u.Use.Model,
            SplitBy.Project => u.Use.Project.ToLowerInvariant(),
            _ => ChatKey(u.Account, u.Use),
        }).Select(g => (g.First().Account, First: g.MinBy(u => u.At), Sum: TokenSum.Of(g.Select(u => u.Use), prices),
            Apps: several && split is SplitBy.Model or SplitBy.Project ? g.Select(u => u.Account.Provider).Distinct().Order().ToList() : [g.First().Account.Provider]))
            .OrderByDescending(g => Measure(g.Sum)).ThenByDescending(g => g.Sum.Total).ToList();
        var most = Measure(groups[0].Sum);
        var lines = groups.Take(MostLines).Select(g =>
        {
            var use = g.First.Use;
            var chat = split == SplitBy.Chat ? ChatKey(g.Account, use) : "";
            var (name, detail) = split switch
            {
                SplitBy.Account => (Title(g.Account), ""),
                SplitBy.Model => (ModelOf(use.Model), ""),
                SplitBy.Project => (Folder(use.Project), HiddenNames.Folder(use.Project)),
                _ => (Folder(use.Project), $"{g.First.At.ToString("g", Wording.Dates)}, {Title(g.Account)}"),
            };
            return new TokenLine(name, detail, TokensOf(g.Sum), PriceOf(g.Sum, prices.Choices), most > 0 ? Measure(g.Sum) / most * 100 : 0, chat)
            {
                // With one app there is nothing to tell apart.
                Provider = several && g.Apps.Count == 1 ? g.Apps[0] : null,
                Apps = several && split is SplitBy.Model or SplitBy.Project ? And(g.Apps.Select(Providers.Label)) : "",
            };
        }).ToList();
        var note = groups.Count > MostLines ? Phrase.Of($"The {MostLines} largest of {Numbers.Count(groups.Count)} are shown. Export has all of them.") : "";

        var (chatName, chatNote) = ("", "");
        if (openChat is not null && held.Where(u => ChatKey(u.Account, u.Use) == openChat).OrderBy(u => u.At).ToList() is { Count: > 0 } replies)
        {
            var chatSum = TokenSum.Of(replies.Select(u => u.Use), prices);
            chatName = $"{Folder(replies[0].Use.Project)}, {replies[0].At.ToString("g", Wording.Dates)}";
            var (used, costs) = (Phrase.Of($"{TokensOf(chatSum)} tokens"), PriceOf(chatSum, prices.Choices) is { Length: > 0 } price ? price : Phrase.Of("no known price"));
            chatNote = string.Join(" ", new[]
            {
                Phrase.Count(replies.Count, $"1 reply in this period, {used}, {costs}.", $"{Numbers.Count(replies.Count):count} replies in this period, {used}, {costs}."), Phrase.Of("Replies by its agents are included."),
                replies[0].Account.Provider == Provider.ChatGpt ? Phrase.Of("Older versions of Codex may have saved several replies as one.") : "",
                replies[0].Account.Provider == Provider.Grok ? Phrase.Of("Grok saves one sum for each turn, so its requests are shown with equal shares.") : "", chatSum.IsLow ? $"{TooLow}." : "",
            }.Where(t => t.Length > 0));
            var latest = replies.TakeLast(MostReplies).Select(u => (u.At, u.Use, Sum: TokenSum.Of([u.Use], prices))).ToList();
            var largest = latest.Max(u => Measure(u.Sum));
            // With seconds, because several replies can come within a minute.
            lines = latest.Select(u => new TokenLine(u.At.ToString("G", Wording.Dates), $"{ModelOf(u.Use.Model)}. {PartsOf(u.Sum)}", TokensOf(u.Sum), PriceOf(u.Sum, prices.Choices),
                largest > 0 ? Measure(u.Sum) / largest * 100 : 0) { Provider = several ? replies[0].Account.Provider : null }).ToList();
            note = replies.Count > MostReplies ? Phrase.Of($"The latest {MostReplies} of {Numbers.Count(replies.Count)} are shown. Export has all of them.") : "";
        }

        return new(TokensOf(sum), change, PriceOf(sum, prices.Choices) is { Length: > 0 } all ? all : Phrase.Of("Unknown", "a price"),
            sum.Unpriced == 0 ? sum.IsLow ? TooLow : "" : sum.IsLow ? Phrase.Of($"Without {Wording.Tokens(sum.Unpriced)} tokens whose model has no known price. Grok marked some of its counts as too low")
                : Phrase.Of($"Without {Wording.Tokens(sum.Unpriced)} tokens whose model has no known price"),
            sum.Reused is { } reused ? $"{Math.Floor(reused * 100):0}%" : "", sum.Saved > 0 ? Phrase.Of($"Saved about {Wording.Cost(sum.Saved, prices.Choices)}") : "",
            PartsOf(sum),
            bars, columns[0].Name, columns.Count > 1 ? columns[^1].Name : "", highest > 0 ? Phrase.Of($"Highest: {Total(bars.FindIndex(b => b.Height == 1))}") : "", lines, note)
            {
                ChangeAlone = changeAlone, IsPriceChange = isPriceChange, Copies = isHeld && chatName.Length == 0 && held.Count > chosen.Count ? HasCopies : "",
                Uses = held.Select(u => (u.Account, u.Use)).ToList(), ChatName = chatName, ChatNote = chatNote, Missing = missing,
                Step = days == 1 ? "hour" : (last - begin).TotalDays <= MostDays ? "day" : "month",
                Apps = several ? apps.Select(a => new AppKey(InOrder[a])).ToList() : [],
                Middle = columns.Count >= 5 ? columns[columns.Count / 2].Name : "",
                // Half a column to the right of the middle when their number is even.
                MiddleFrom = columns.Count % 2 == 0 ? 1.0 / columns.Count : 0,
            };
    }

    /// Its agents share the chat's own id, but another account can have the same one.
    private static string ChatKey(Account account, TokenUse use) => $"{Key(account)}/{use.Session}";

    internal static string ModelOf(string model) => model.Length > 0 ? model : Phrase.Of("Model not recorded");

    private static string PartsOf(TokenSum sum) =>
        Phrase.Of($"Input {Wording.Tokens(sum.Input)}, read from cache {Wording.Tokens(sum.CacheRead)}, written to cache {Wording.Tokens(sum.CacheWrite)}, output {Wording.Tokens(sum.Output)}");

    internal static string TooLow => Phrase.Of("Grok marked some of its counts as too low");
    /// "+" where it is at least this much.
    internal static string TokensOf(TokenSum sum) => Wording.Tokens(sum.Total) + (sum.IsLow ? "+" : "");

    /// "+" where part of the tokens has no known price or was counted too low, and nothing where none has a price.
    internal static string PriceOf(TokenSum sum, TokenChoices? choices = null) => sum.Unpriced == sum.Total ? "" : Wording.Cost(sum.Cost, choices ?? new()) + (sum.Unpriced > 0 || sum.IsLow ? "+" : "");

    private static string Folder(string path) => path.Length == 0 ? Phrase.Of("Project not recorded") : ChatsModel.NameOf(path);

    /// The order of the apps in a column, from the bottom.
    private static readonly Provider[] InOrder = [.. Enum.GetValues<Provider>().Where(AppParts.HasTokens)];

    /// What was used from the start of each column to the next.
    internal static List<TokenSum> Fill(List<(DateTime From, string Name)> columns, IEnumerable<(TokenUse Use, DateTime At)> uses, PriceTable prices) =>
        FillByApp(columns, uses.Select(u => (u.Use, u.At, Provider.Claude)), prices).Select(p => p[0]).ToList();

    /// The same for each app, in the order above.
    internal static List<TokenSum[]> FillByApp(List<(DateTime From, string Name)> columns, IEnumerable<(TokenUse Use, DateTime At, Provider App)> uses, PriceTable prices)
    {
        var filled = new List<TokenUse>?[columns.Count, InOrder.Length];
        var starts = columns.Select(c => c.From).ToArray();
        foreach (var (use, at, app) in uses)
        {
            var column = Array.BinarySearch(starts, at);
            if (column < 0) column = ~column - 1;
            if (column >= 0) (filled[column, Array.IndexOf(InOrder, app)] ??= []).Add(use);
        }
        return Enumerable.Range(0, columns.Count).Select(c => Enumerable.Range(0, InOrder.Length).Select(a => TokenSum.Of(filled[c, a] ?? [], prices)).ToArray()).ToList();
    }

    /// Hours for a day, days for up to two months, and months beyond that.
    internal static List<(DateTime From, string Name)> Columns(DateTime begin, DateTime end, bool hours)
    {
        var columns = new List<(DateTime, string)>();
        if (hours)
            for (var hour = 0; hour < 24; hour++) columns.Add((begin.AddHours(hour), ClockTime.Text(begin.AddHours(hour))));
        else if ((end - begin).TotalDays <= MostDays)
            for (var day = begin.Date; day <= end; day = day.AddDays(1)) columns.Add((day, day.ToString("ddd d MMM", Wording.Dates)));
        else
            for (var month = new DateTime(begin.Year, begin.Month, 1); month <= end; month = month.AddMonths(1)) columns.Add((month, month.ToString("MMM yyyy", Wording.Dates)));
        return columns;
    }
}
