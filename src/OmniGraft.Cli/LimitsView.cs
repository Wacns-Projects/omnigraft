using System.Globalization;
using System.Text.Json.Serialization;
using OmniGraft.Core;

/// <summary>One limit of an account as `omnigraft limits --json` gives it: who used it, what one percent buys and how full earlier windows were. Costs are in US dollars.
/// UsedPercent is null when the limit has reset since it was read. Notes are what to know about Counted, or why it is missing, and Why says why there is no estimate.</summary>
internal sealed record LimitAnswer(string App, string Name, string Limit, double? UsedPercent, bool HasReset, DateTimeOffset AsOf, DateTimeOffset? Since, DateTimeOffset? Resets, IReadOnlyList<string> CountedWith,
    LimitAnswer.Use? Counted, IReadOnlyList<string> Notes, LimitAnswer.Percent? OnePercent, string? Why, LimitAnswer.Past EarlierWindows)
{
    /// Resets that came before their time, the oldest first.
    public IReadOnlyList<Early> EarlyResets { get; init; } = [];
    internal sealed record Early(DateTimeOffset Seen, DateTimeOffset Due, double PercentLeftBefore, bool MayBeSavedReset, bool MayBeNewPlan);

    /// Whether more windows will come.
    [JsonIgnore] public bool IsKept { get; init; } = true;

    /// SharesOf is price or tokens. IsAtLeast says that more was used than was counted.
    internal sealed record Use(long Tokens, double CostUsd, long TokensWithoutPrice, bool IsAtLeast, string SharesOf, IReadOnlyList<Part> Projects, IReadOnlyList<Part> Conversations);
    internal sealed record Part(string Project, string? Id, DateTimeOffset First, double Share, long Tokens, double CostUsd, bool IsAtLeast);
    internal sealed record Percent(long Tokens, long TokensFrom, long TokensTo, double? CostUsd, double? CostUsdFrom, double? CostUsdTo, int Windows, DateTimeOffset Since, Step? Change);
    /// Compared by the list price of one percent in the middle window of each side. IsSamePlan is false when not every reading names the plan, and for Claude, whose sign-in can name an old one.
    internal sealed record Step(DateTimeOffset Since, double Times, double CostUsdBefore, double CostUsdSince, int WindowsBefore, int WindowsSince, bool IsSamePlan);
    /// IsOfOnePerson is false when the sign-in doesn't say whose the readings are.
    internal sealed record Past(int UsedUp, double? HalfUsedAtLeastPercent, double? FullestPercent, int EndedEarly, bool IsOfOnePerson, IReadOnlyList<Window> Windows);
    internal sealed record Window(DateTimeOffset Reset, double UsedPercent, bool IsAtLeast);

    private const int MostParts = 20;

    public static LimitAnswer Of(LimitCase its, LimitFacts facts)
    {
        var (worth, windows) = (facts.Worth, facts.Past);
        // Unknown is never shown as nothing.
        var use = facts.Shares is { } known && (known.Whole.Total > 0 || !facts.Doubt.HasFlag(LimitDoubt.NoCounts)) ? known : null;
        return new(Providers.Key(its.Account.Provider), its.Account.Name, its.Limit.Name, facts.HasReset ? null : 100 - its.Limit.Remaining, facts.HasReset, its.Read, facts.Since, its.Limit.Resets,
            [.. its.With.Where(w => Figures.KeyOf(w.Account) != Figures.KeyOf(its.Account)).Select(w => w.Account.Name)],
            use is null ? null : new(use.Whole.Total, Round(use.Whole.Cost), use.Whole.Unpriced, use.Whole.IsLow || facts.Doubt.HasFlag(LimitDoubt.NoCounts), use.ByPrice ? "price" : "tokens", Parts(use.Projects, false), Parts(use.Chats, true)),
            [.. About(its, facts, use)],
            worth.Worth is not { } one ? null : new(Whole(one.Tokens), Whole(one.LeastTokens), Whole(one.MostTokens), Dollars(one.Cost), Dollars(one.LeastCost), Dollars(one.MostCost), one.Windows, one.From,
                worth.Change is { } change ? new(change.Since, Math.Round(change.Times, 2), Round(change.Was), Round(change.Now), change.Before, change.After, change.IsSamePlan) : null),
            worth.Worth is null ? Text(worth) : null,
            new(windows.UsedUp, windows.Windows.Count == 0 ? null : windows.Half, windows.Windows.Count == 0 ? null : windows.Fullest, windows.Early, facts.AreSure, [.. windows.Windows.Select(w => new Window(w.Reset, w.Used, w.IsAtLeast))])) { IsKept = its.IsKept, EarlyResets = [.. facts.EarlyResets.Select(e => new Early(e.At, e.Due, e.LeftBefore, e.MayBeSaved, e.MayBePlan))] };
    }

    private static IEnumerable<string> About(LimitCase its, LimitFacts facts, LimitShares? use)
    {
        if (IsUnread(its)) yield return HistoryUnread;
        if (facts.HasReset) { yield return "It has reset since it was read. 'omnigraft usage' reads it anew."; yield break; }
        if (facts.Since is null) { yield return "It isn't known when it last reset, so what used it since can't be told."; yield break; }
        if (its.With.All(w => w.Count is null)) { yield return facts.Gap == NoWorth.CountingOff ? TokenLog.IsOff : "The chats couldn't be counted."; yield break; }
        if (facts.Doubt.HasFlag(LimitDoubt.NoCounts)) yield return use is null ? "It was used since the last reset, but the app saved no counts of that." : "More was used, but the app saved no counts of that.";
        if (use?.Whole.IsLow == true) yield return "The app marked some counts as too low, so it is at least that much.";
        if (facts.Gap != NoWorth.None) yield return "Some chats couldn't be counted.";
        else if (facts.Doubt.HasFlag(LimitDoubt.Missing)) yield return "Some chats may be missing, because the app had deleted them before they were counted.";
        if (facts.LeftOut > 0) yield return $"{Count(facts.LeftOut)} tokens are left out, as they were used with another sign-in.";
        if (facts.Doubt.HasFlag(LimitDoubt.SomebodyElse)) yield return "Somebody else may have been signed in for a part of it.";
        if (facts.Doubt.HasFlag(LimitDoubt.OtherSignIn)) yield return "Some of it can be of another sign-in on this PC.";
        if (facts.Doubt.HasFlag(LimitDoubt.Beside)) yield return "Some chats of another entry or an added folder may have used this limit too. They aren't counted here.";
        if (facts.Doubt.HasFlag(LimitDoubt.OtherModels)) yield return $"The limit is only for {its.Limit.Covers}, and other models are counted here too.";
    }

    private static bool IsUnread(LimitCase its) => its.With.Any(w => w.IsUnread);
    private static List<Part> Parts(IReadOnlyList<LimitTaker> all, bool named) =>
        [.. all.Take(MostParts).Select(t => new Part(t.First.Project.Length > 0 ? t.First.Project : "unknown", named ? t.First.Session : null, t.First.At, Math.Round(t.Share, 4), t.Sum.Total, Round(t.Sum.Cost), t.Sum.IsLow))];
    private static double Round(double dollars) => Math.Round(dollars, 4);
    private static double? Dollars(double? dollars) => dollars is { } known ? Round(known) : null;
    private static long Whole(double tokens) => (long)Math.Round(tokens);
    private static string Count(long tokens) => tokens.ToString("N0", CultureInfo.InvariantCulture);

    private const string HistoryUnread = "The history of limits couldn't be read.";
    private const string HistoryOff = "No history of limits is kept now. 'omnigraft settings history on' turns it on.";
    private static string Text(LimitWorth worth) => worth.Why switch
    {
        NoWorth.Unrecorded => "The app doesn't save the counts of everything.",
        NoWorth.SomeModels => "The limit is for some models only, and it isn't certain which replies count.",
        NoWorth.CountingOff => TokenLog.IsOff,
        NoWorth.Unread => HistoryUnread,
        NoWorth.NewPlan => $"The plan changed. It takes {LimitWorth.Needed} windows since then with at least {LimitWorth.LeastUsed:0}% used here while OmniGraft ran, and there {(worth.Windows == 1 ? "is" : "are")} {worth.Windows}.",
        NoWorth.NotCounted => "Tokens aren't counted, or some couldn't be.",
        NoWorth.NoHistory => HistoryOff,
        NoWorth.Unsure => "It can't be told whether enough of the readings and tokens are of one person.",
        NoWorth.PaidOtherwise => "Another limit was often used up, so that something else may have paid.",
        NoWorth.Elsewhere => "The limit often fell while nothing was used on this PC.",
        NoWorth.TooMixed => "It differs too much from one window to the next.",
        _ => $"It takes {LimitWorth.Needed} windows with at least {LimitWorth.LeastUsed:0}% used here while OmniGraft ran, and there {(worth.Windows == 1 ? "is" : "are")} {worth.Windows}.",
    };

    /// For a person. Money is as the person chose to see it.
    public IEnumerable<string> Lines(TokenChoices choices)
    {
        static string At(DateTimeOffset at) => at.ToLocalTime().ToString("ddd d MMM HH:mm", CultureInfo.InvariantCulture);
        string Money(double dollars)
        {
            var amount = choices.Convert(dollars);
            var isSmall = amount is > 0 and < 0.01;
            return (isSmall ? "<" : "") + (isSmall ? 0.01 : amount).ToString(choices.IsInDollars ? "$#,0.00" : "#,0.00", CultureInfo.InvariantCulture) + (choices.IsInDollars ? "" : " " + choices.Currency);
        }
        // Only what is all used is 100%.
        static string Full(double percent) => percent is > 99 and < 100 ? ">99%" : $"{Math.Ceiling(percent):0}%";
        static string Share(double part) => part is > 0 and < 0.01 ? "<1%" : $"{Math.Round(Math.Round(part * 100, 6), MidpointRounding.AwayFromZero):0}%";

        yield return $"{Providers.Label(Providers.Parse(App))} ({Name}), {Limit}: {(UsedPercent is { } used ? $"{Full(used)} used" : "has reset")}, read {At(AsOf)}";
        if (Counted is { } use && Since is { } since)
        {
            yield return $"  Counted here since {At(since)}: {Count(use.Tokens)}{(use.IsAtLeast ? "+" : "")} tokens{(use.TokensWithoutPrice < use.Tokens ? $", {Money(use.CostUsd)}{(use.TokensWithoutPrice > 0 || use.IsAtLeast ? "+" : "")} by API price" : "")}"
                + (CountedWith.Count > 0 ? $", together with {string.Join(" and ", CountedWith)}, which share the limit" : "");
            foreach (var part in use.Projects.Take(5)) yield return $"    {Share(part.Share),4}  {part.Project}";
            // Each share is rounded already, so nothing left can look like a little.
            if (use.Projects.Count > 5) yield return $"    {Share(Math.Max(0.0001, 1 - use.Projects.Take(5).Sum(p => p.Share))),4}  others";
        }
        foreach (var note in Notes) yield return "  " + note;
        yield return "  One percent: " + (OnePercent is not { } one ? $"not known. {Why}"
            : $"about {Count(one.Tokens)} tokens, mostly {Count(one.TokensFrom)} to {Count(one.TokensTo)}"
                + (one.CostUsd is { } cost ? $", or {Money(cost)}{(Money(one.CostUsdTo!.Value) is ['<', ..] ? "" : $", mostly {Money(one.CostUsdFrom!.Value)} to {Money(one.CostUsdTo.Value)}")}" : "") + $". An estimate from {one.Windows} windows since {At(one.Since)}.");
        if (OnePercent?.Change is { } change)
            yield return $"  Since about {At(change.Since)} it seems to buy {change.Times.ToString("0.0#", CultureInfo.InvariantCulture)} times as much as before: {Money(change.CostUsdSince)} by API price in {change.WindowsSince} windows, and {Money(change.CostUsdBefore)} in the {change.WindowsBefore} before. The service {(change.IsSamePlan ? "" : "or the plan ")}may have changed, but steady use elsewhere would look the same.";
        var past = EarlierWindows;
        yield return "  Earlier windows: " + (past.Windows.Count == 0 ? Notes.Contains(HistoryUnread) ? "couldn't be read." : IsKept ? "none known yet." : Why == HistoryOff ? "none known." : $"none known. {HistoryOff}" : $"{past.UsedUp} of {past.Windows.Count} used up. In at least half of them, {Full(past.HalfUsedAtLeastPercent!.Value)} or more was used, and {Full(past.FullestPercent!.Value)} in the fullest."
            + (past.Windows.Count(w => w.IsAtLeast) is > 0 and var unsure ? $" {unsure} may have been fuller, as nothing was read shortly before the reset." : "")
            + " Windows without use aren't counted." + (past.IsOfOnePerson ? "" : " They may be of more than one person, as the sign-in doesn't say whose they are."));
        if (EarlyResets is [.., var last])
            yield return $"  Early resets: {EarlyResets.Count}. The last one was seen {At(last.Seen)} with {last.PercentLeftBefore:0}% left, and was due {At(last.Due)}.{(last.MayBeSavedReset ? " Using a saved reset would look the same." : "")}{(last.MayBeNewPlan ? " A new plan would look the same." : "")}";
    }
}

/// <summary>`omnigraft limits`. Asks no service: it goes by what the app and this command have read, and by the counts on this PC.</summary>
internal static class LimitsView
{
    public const string NotRead = "no limit of whoever is signed in there was read yet. 'omnigraft usage' reads them.";
    private const string Note = "Shares are of what was counted on this PC, never of the limit. Services don't say how they count models, or what was used elsewhere.";

    /// 1 when something of every account couldn't be read, so that a script doesn't take that for an answer.
    public static int Code(IReadOnlyList<Account> accounts, IReadOnlyCollection<Account> failed) => accounts.Count > 0 && accounts.All(failed.Contains) ? 1 : 0;

    public static string Unread(Exception e) => $"something of it couldn't be read, so its figures aren't whole. {(e is GraftException ? e.Message : "Another program may hold a file. Try again in a moment.")}";

    /// <summary>Accounts without a reading go to notRead, and what can't be read is told to failed and costs only itself. Counting says how far the count of an account is.</summary>
    public static List<LimitAnswer> Answers(AccountStore store, IReadOnlyList<Account> accounts, Action<Account> notRead, Action<Account, Exception>? failed = null, Func<Account, IProgress<double>?>? counting = null) =>
        [.. Cases(store, accounts, notRead, failed, counting).Select(c => LimitAnswer.Of(c.Case, c.Facts))];

    internal static IEnumerable<(LimitCase Case, LimitFacts Facts)> Cases(AccountStore store, IReadOnlyList<Account> accounts, Action<Account> notRead, Action<Account, Exception>? failed = null, Func<Account, IProgress<double>?>? counting = null)
    {
        var (choices, isKept) = (TokenChoices.Load(store.Root), IsHistoryKept(store.Root));
        var (log, gate, history, prices) = (new TokenLog(store.Root, store: store), new ReadGate(store.Root), new LimitHistory(store.Root), new PriceTable(choices));
        var users = store.All().Where(Apps.IsListed).UnionBy(accounts, Figures.KeyOf).Select(a => (SignIn: SignIn.Read(a) with { Claude = Usage.ClaudeLoginsOf(a) }, Last: LastReading.Of(a, gate), Account: a))
            .Select(a => (a.SignIn, a.Last, User: new LimitUser(a.Account, a.SignIn, null, a.Last?.Source, a.Last is not null, a.SignIn.Claude?.Of(a.Last?.Source)))).ToList();
        var (all, begun, entries) = (users.Select(u => u.User).ToList(), DateTimeOffset.UtcNow, new Dictionary<string, LimitEntry>());

        T? Try<T>(Account account, Func<T> read) where T : class
        {
            try { return read(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or GraftException or AggregateException) { failed?.Invoke(account, e); return null; }
        }
        LimitEntry Entry(LimitUser user)
        {
            var (account, signIn, last) = (user.Account, user.SignIn!, users.First(u => u.User == user).Last);
            if (entries.TryGetValue(Figures.KeyOf(account), out var known)) return known;
            // The same marks as the app gives a reading.
            var who = Figures.Mark(account, signIn.Allowance) ?? (last?.Source is not null || account.Provider == Provider.Claude ? last?.Organisation : Figures.WhoIs(account, signIn));
            var past = Try(account, () => history.Load(account));
            return entries[Figures.KeyOf(account)] = Counted(new(account, last?.Source, who, Figures.Mark(account, signIn.Claude?.Of(last?.Source)?.Who), signIn.Claude, past ?? []) { IsUnread = past is null });
        }
        LimitEntry Counted(LimitEntry entry)
        {
            var account = entry.Account;
            var its = entry with
            {
                Gap = choices.Off ? NoWorth.CountingOff : NoWorth.None,
                Count = choices.Off ? null : Try(account, () => log.Update(account, counting?.Invoke(account))), Until = begun,
            };
            return TokenPlaces.IsGone(account) ? its.Lost() : its;
        }
        // The folders the person added, which have no sign-in that is ever looked at.
        var folders = new Lazy<List<LimitEntry>>(() => [.. TokenPlaces.Accounts(choices, all.Select(u => u.Account)).Where(p => accounts.Any(a => a.Provider == p.Provider)).Select(p => Counted(new(p, null, null, null, null, [])))]);
        // Also those that are paused, as they can still be used.
        var claudes = all.Where(u => u.Account.Provider == Provider.Claude).ToList();
        var owners = new Lazy<ChatOwners>(() => ChatOwners.Of(claudes.Select(u => u.Account)));
        foreach (var account in accounts)
        {
            var its = users.First(u => Figures.KeyOf(u.User.Account) == Figures.KeyOf(account));
            var limits = its.Last?.Limits.Where(l => !l.Extra).ToList() ?? [];
            if (limits.Count == 0) { notRead(account); continue; }
            var with = SharedLimits.Of(its.User, all, u => u);
            List<LimitEntry> uses = [.. with.Select(Entry)];
            var isClaude = account.Provider == Provider.Claude;
            List<LimitEntry> beside = [.. all.Where(u => u.Account.Provider == account.Provider).Except(with).Select(u => isClaude ? Entry(u) : Entry(u).NextTo(its.SignIn.Allowance, its.SignIn.Email, u.SignIn)), .. folders.Value.Where(f => f.Account.Provider == account.Provider)];
            foreach (var limit in limits)
            {
                var one = new LimitCase(account, limit, its.Last!.Read, its.Last.Limits, uses, beside, isKept) { Owners = isClaude ? owners.Value : ChatOwners.None };
                yield return (one, one.Look(prices, DateTimeOffset.UtcNow));
            }
        }
    }

    /// Settings that can't be read say nothing against it.
    private static bool IsHistoryKept(string root)
    {
        try { return SettingTable.Find("history")!.In(SettingsFile.Look(root)).Word == "on"; }
        catch (GraftException) { return true; }
    }

    public static IEnumerable<string> Lines(IReadOnlyList<LimitAnswer> answers, TokenChoices choices) =>
        answers.Count == 0 ? [] : [.. answers.SelectMany(a => a.Lines(choices).Append("")), Note];
}
