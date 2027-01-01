using OmniGraft.Core;
using static Arguments;
using static Common;

/// <summary>Limits, sign-ins and tokens.</summary>
internal static class UsageCommands
{
    public static async Task<int> ShowStatus(Input input)
    {
        // An app that is named needs no account.
        List<Provider> apps = input.Words.Length == 1 ? [App(input.Words[0])]
            : [.. Store().All().Where(a => !a.IsDefault || Apps.FindDesktop(a.Provider) is not null || Apps.FindCli(a.Provider) is not null).Select(a => a.Provider).Distinct()];
        var answers = await Task.WhenAll(apps.Select(async a => (App: a, Page: ServiceStatus.PageOf(a), Faults: await ServiceStatus.ReadAsync(a, default))));
        if (input.Has("--json"))
            WriteJson(answers.Select(a => new { app = Providers.Key(a.App), page = a.Page, read = a.Faults is not null, faults = a.Faults?.Select(f => new { title = f.Title, impact = f.Impact, since = f.Since, mayBeFixed = f.MayBeFixed }) }));
        else
            foreach (var (text, isProblem) in StatusView.Lines([.. answers.Select(a => (a.App, a.Faults))]))
                (isProblem ? Console.Error : Console.Out).WriteLine(text);
        var pages = answers.Where(a => a.Page is not null).ToList();
        return pages.Count > 0 && pages.All(a => a.Faults is null) ? 1 : 0;
    }

    public static int ShowPast(Input input)
    {
        var store = Store();
        var app = input.Words.Length > 0 ? App(input.Words[0]) : (Provider?)null;
        if (input.Words.Length == 1 && !AppParts.HasLimits(app!.Value)) throw new GraftException(Usage.NotYet(app.Value));
        var accounts = input.Words.Length == 2 ? [Chosen(input)] : UsageAnswer.Listed(store.All(), app);
        if (accounts.Count == 0 && !input.Has("--json")) { Console.WriteLine(UsageAnswer.WhyNone(store.All(), app)); return 0; }
        // How far the count of an account is, while its line is still open.
        var shown = -1;
        void EndCount() { if (shown >= 0) Console.Error.WriteLine(); shown = -1; }
        var failed = new HashSet<Account>();
        var answers = LimitsView.Answers(store, accounts, a => { EndCount(); Console.Error.WriteLine($"{Title(a)}: {LimitsView.NotRead}"); },
            (a, e) => { EndCount(); failed.Add(a); Console.Error.WriteLine($"{Title(a)}: {LimitsView.Unread(e)}"); }, Console.IsErrorRedirected ? null : a =>
            {
                EndCount();
                return new Direct(part => { if ((int)(part * 100) is var now && now > shown) Console.Error.Write($"\rCounting {Title(a)}: {shown = now}% "); });
            });
        EndCount();
        if (input.Has("--json")) WriteJson(answers);
        else foreach (var line in LimitsView.Lines(answers, TokenChoices.Load(store.Root))) Console.WriteLine(line);
        return LimitsView.Code(accounts, failed);
    }

    public static async Task<int> ShowUsage(Input input, int? every)
    {
        if (input.Has("--watch") && input.Has("--json")) throw new UsageError("--watch can't be combined with --json.");
        if (every is not null && !input.Has("--watch")) throw new UsageError("--every works only with --watch.");
        IReadOnlyList<Account> Listed() => input.Words.Length switch
        {
            0 => UsageAnswer.Listed(Store().All(), null),
            1 when !AppParts.HasLimits(App(input.Words[0])) => throw new GraftException(Usage.NotYet(App(input.Words[0]))),
            1 => UsageAnswer.Listed(Store().All(), App(input.Words[0])),
            _ => [Chosen(input)],
        };
        var accounts = Listed();
        if (accounts.Count == 0)
        {
            if (input.Has("--json")) WriteJson(Array.Empty<object>());
            else Console.WriteLine(UsageAnswer.WhyNone(Store().All(), input.Words.Length == 1 ? App(input.Words[0]) : null));
            return 0;
        }
        if (input.Has("--watch"))
        {
            using var stop = new CancellationTokenSource();
            await WatchView.RunAsync(Listed, every ?? 5, Title, stop);
            return 0;
        }
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var all = Store().All();
        var readings = (await Usage.OnceEachAsync(accounts, a => Task.Run(() => ReadUsage(a, all, timeout.Token)), a => AccountNetwork.Allows(a, AccountStore.DefaultRoot))).Select(r => r.Answer with { Account = r.Account }).ToList();
        var (now, (daysOff, refreshEvery), shares) = (DateTimeOffset.UtcNow, DayChoices(), new Dictionary<(Account, Limit), DailyShare?>());
        foreach (var r in readings.Where(r => r.Usage.Limits.Count > 0))
        {
            var past = PastOf(r);
            foreach (var l in r.Usage.Limits) shares[(r.Account, l)] = DailyShare.Of(l, past, r.Usage.AsOf ?? now, DailyShare.IsCurrent(r.Usage, refreshEvery, now), daysOff, now);
        }

        if (input.Has("--json"))
            WriteJson(readings.Select(r => UsageAnswer.Of(r.Account, r.Usage, r.Error, now, l => shares[(r.Account, l)])));
        else
        {
            var rows = readings.Where(r => r.Error is null).SelectMany(r => r.Usage.Limits.Count == 0
                ? [[Providers.Label(r.Account.Provider), r.Account.Name, r.Usage.Plan ?? "-", "none reported", "-", "-", "-"]]
                : r.Usage.Limits.Select(l => new[]
                {
                    // Rounded down, so a limit never looks better than it is.
                    Providers.Label(r.Account.Provider), r.Account.Name, r.Usage.Plan ?? "-", l.Name, $"{Math.Floor(l.Remaining):0}%",
                    l.Resets?.ToLocalTime().ToString("ddd d MMM HH:mm", System.Globalization.CultureInfo.InvariantCulture) ?? "-", UsageAnswer.Today(shares[(r.Account, l)], now),
                })).ToList();
            if (rows.Count > 0) WriteTable(["APP", "NAME", "PLAN", "LIMIT", "LEFT", "RESETS", "TODAY"], rows);
            foreach (var line in UsageAnswer.AboutToday(shares.Values, daysOff)) Console.WriteLine(line);
            foreach (var r in readings)
                if (LimitSource.ToName(r.Usage.Source, r.Account.ReadFrom) is { } name) Console.WriteLine($"{Title(r.Account)}: read with {name}'s sign-in.");
            foreach (var r in readings)
                if (LimitText.AsOf(r.Usage, now) is { } old) Console.WriteLine($"{Title(r.Account)}: {old}");
            foreach (var r in readings.Where(r => r.Error is null))
                if (readings.First(o => o.Usage == r.Usage) is var first && first.Account != r.Account) Console.WriteLine($"{Title(r.Account)}: the same account as '{first.Account.Name}', so it was read once.");
            foreach (var r in readings.Where(r => r.Error is not null)) Console.Error.WriteLine($"{Title(r.Account)}: {r.Error}");
        }
        // One that took too long may still be saving a sign-in.
        await Usage.FinishAsync();
        return readings.All(r => r.Error is not null) ? 1 : 0;
    }

    /// The history only makes today's share more exact, so a file that can't be read costs no more than that.
    public static IReadOnlyList<LimitReading> PastOf(Reading its)
    {
        try { return DailyShare.PastOf(new(AccountStore.DefaultRoot), its.Account, its.Usage, SignIn.Read(its.Account) with { Organisation = Usage.OrganisationMark(its.Account) }); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    /// What today's share goes by in the settings of the window.
    public static (IReadOnlyList<DayOfWeek> DaysOff, int RefreshEvery) DayChoices()
    {
        try
        {
            var its = SettingsFile.Look(AccountStore.DefaultRoot);
            return (DailyShare.DaysOffIn(its), DailyShare.RefreshEveryIn(its));
        }
        catch (GraftException) { Console.Error.WriteLine("The settings can't be read, so TODAY counts every day as a working day."); return ([], 10); }
    }

    public static int Resets(Input input)
    {
        var (store, now) = (Store(), DateTimeOffset.UtcNow);
        IReadOnlyList<Account> accounts = input.Words.Length == 2 ? [Chosen(input)]
            : [.. store.All().Where(a => (!a.IsDefault || Apps.FindDesktop(a.Provider) is not null || Apps.FindCli(a.Provider) is not null) && (input.Words.Length == 0 || a.Provider == App(input.Words[0])))];
        var all = AccountResets.Look(store.Root, accounts, now);
        var (plans, problem) = ResetsView.Plans(store.Root);
        var rows = ResetsView.Rows(all, plans, input.Words.Length == 0, DateOnly.FromDateTime(now.LocalDateTime));
        if (input.Has("--json")) WriteJson(ResetsView.Json(all, rows, problem));
        else foreach (var line in ResetsView.Lines(all, rows, Title, now, problem)) Console.WriteLine(line);
        return 0;
    }

    /// 0 is said only for figures that are known. The other two answers have codes of their own, so that a script can tell them from a mistake.
    public static async Task<int> Check(Input input, int least, string? limit, TimeSpan longest)
    {
        var account = Chosen(input);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var answer = await ReadUsage(account, Store().All(), timeout.Token);
        var now = DateTimeOffset.UtcNow;
        var reading = answer.Error is null ? LastReading.From(answer.Usage, now) : LastReading.Of(account, new(Store().Root));
        var check = QuotaCheck.Of(reading, least, limit, longest, answer.Error, now);
        await Usage.FinishAsync();
        switch (check.Result)
        {
            case Quota.Enough: Console.WriteLine($"{Title(account)} has at least {least}% left: {check.Why}"); return 0;
            case Quota.TooLow: Console.WriteLine($"{Title(account)} has less than {least}% left: {check.Why}"); return 3;
            default: Console.Error.WriteLine($"It isn't known whether {Title(account)} has {least}% left. {check.Why}"); return 4;
        }
    }

    public static int Tokens(Input input, string? file, DateTime? from, DateTime? to, List<string> models, List<string> projects)
    {
        string? One(params string[] options) => options.Where(input.Has).ToList() is var given && given.Count < 2 ? given.FirstOrDefault()
            : throw new UsageError($"Choose one of {string.Join(", ", options)}.");
        var (period, by, form) = (One("--today", "--week", "--month"), One("--by-model", "--by-project", "--by-day"), One("--json", "--csv"));
        if (period is not null && (from ?? to) is not null) throw new UsageError($"--from and --to can't be combined with {period}.");
        if (from > to) throw new UsageError("The day in --from must not be after the day in --to.");
        if (file is not null && form != "--csv") throw new UsageError("--out works only with --csv.");
        if (form == "--csv" && by is not null) throw new UsageError("--csv lists every reply, so it can't be combined with --by-model, --by-project or --by-day.");
        var store = Store();
        // First, because a count takes longer than finding out that these can't be read.
        var choices = TokenChoices.Load(store.Root);
        if (choices.Off) throw new GraftException(TokenLog.IsOff);
        var all = store.All();
        var accounts = all.Concat(TokenPlaces.Accounts(choices, all)).Where(a => input.Words.Length == 0 || a.Provider == App(input.Words[0])).ToList();
        // An account and an added folder can have the same name. Both count then, each on a line of its own.
        if (input.Words.Length == 2) accounts = accounts.Where(a => a.Name.Equals(input.Words[1], StringComparison.OrdinalIgnoreCase)).ToList() is { Count: > 0 } named ? named : [Chosen(input)];

        var first = period switch
        {
            "--today" => DateTime.Today, "--week" => DateTime.Today.AddDays(-6), "--month" => DateTime.Today.AddDays(-29), _ => from ?? DateTime.MinValue,
        };
        // Names as this command prints them. A folder can also be given without its path.
        projects = projects.Select(p => p.Replace('/', '\\').TrimEnd('\\')).ToList();
        bool Fits(TokenUse use)
        {
            var (day, model, project) = (use.At.LocalDateTime.Date, use.Model.Length > 0 ? use.Model : "unknown", use.Project.Length > 0 ? use.Project : "unknown");
            return day >= first && !(day > to) && (models.Count == 0 || models.Contains(model, StringComparer.OrdinalIgnoreCase))
                && (projects.Count == 0 || projects.Any(p => p.Equals(project, StringComparison.OrdinalIgnoreCase) || !p.Contains('\\') && project.EndsWith('\\' + p, StringComparison.OrdinalIgnoreCase)));
        }
        var prices = new PriceTable(choices);
        var log = new TokenLog(store.Root, store: store);
        var uses = new List<(Account Account, TokenUse Use)>();
        foreach (var account in accounts)
        {
            if (TokenPlaces.IsGone(account)) Console.Error.WriteLine($"{account.HomeDir} isn't there now, so its last counts are used.");
            // The first count of a long history can take a minute.
            var shown = -1;
            var progress = Console.IsErrorRedirected ? null : new Direct(part =>
            {
                if ((int)(part * 100) is var now && now > shown) Console.Error.Write($"\rCounting {Title(account)}: {shown = now}% ");
            });
            uses.AddRange(log.Update(account, progress).Uses.Where(Fits).Select(u => (account, u)));
            if (shown >= 0) Console.Error.WriteLine();
        }
        if (file is not null)
        {
            File.WriteAllText(file, TokenExport.Csv(uses, prices), new System.Text.UTF8Encoding(true));
            Console.WriteLine($"Saved {uses.Count} replies in {Path.GetFullPath(file)}.");
            return 0;
        }
        // Otherwise a folder name in another alphabet becomes question marks. A spreadsheet needs the mark at the start.
        // Not for a pipe, where PowerShell expects what the console uses.
        if (Output.IsFile)
            Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), new System.Text.UTF8Encoding(form == "--csv")) { AutoFlush = true });
        if (form == "--csv") { Console.Write(TokenExport.Csv(uses, prices)); return 0; }

        // A copied conversation is at two accounts, and was paid for once.
        var once = TokenCopies.Once(uses);
        var groups = (by switch
        {
            "--by-model" => once.GroupBy(u => u.Use.Model.Length > 0 ? u.Use.Model : "unknown"),
            "--by-project" => once.GroupBy(u => u.Use.Project.Length > 0 ? u.Use.Project : "unknown", StringComparer.OrdinalIgnoreCase),
            "--by-day" => once.GroupBy(u => u.Use.At.LocalDateTime.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)),
            _ => uses.GroupBy(u => Title(u.Account)),
        }).Select(g => (Name: g.Key, Sum: TokenSum.Of(g.Select(u => u.Use), prices))).ToList();
        groups = (by == "--by-day" ? groups.OrderBy(g => g.Name, StringComparer.Ordinal) : groups.OrderByDescending(g => g.Sum.Total)).ToList();
        if (form == "--json")
        {
            WriteJson(groups.Select(g => new
            {
                name = g.Name, input = g.Sum.Input, cacheRead = g.Sum.CacheRead, cacheWrite = g.Sum.CacheWrite, output = g.Sum.Output, total = g.Sum.Total,
                replies = g.Sum.Replies, costUsd = Math.Round(g.Sum.Cost, 4), tokensWithoutPrice = g.Sum.Unpriced, isAtLeast = g.Sum.IsLow,
            }));
            return 0;
        }
        if (groups.Count == 0)
        {
            Console.WriteLine(models.Count + projects.Count == 0 ? "No tokens were found for this time."
                : "No tokens were found for this time, model and project. Use names in full, as --by-model and --by-project show them.");
            return 0;
        }
        var total = TokenSum.Of(once.Select(u => u.Use), prices);
        string[] Line(string name, TokenSum sum) =>
            [name, .. new[] { sum.Input, sum.CacheRead, sum.CacheWrite, sum.Output, sum.Total }.Select(n => n.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)),
                sum.Unpriced == sum.Total ? "-" : choices.Convert(sum.Cost).ToString(choices.IsInDollars ? "$#,0.00" : "#,0.00", System.Globalization.CultureInfo.InvariantCulture) + (choices.IsInDollars ? "" : " " + choices.Currency) + (sum.Unpriced > 0 || sum.IsLow ? "+" : "")];
        WriteTable([by switch { "--by-model" => "MODEL", "--by-project" => "PROJECT", "--by-day" => "DAY", _ => "ACCOUNT" }, "INPUT", "CACHE READ", "CACHE WRITE", "OUTPUT", "TOTAL", "API PRICE"],
            groups.Select(g => Line(g.Name, g.Sum)).Concat(groups.Count > 1 ? [Line("Total", total)] : []));
        Console.WriteLine($"\nAPI price: an estimate at list prices of {Prices.Checked.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)}{(choices.Changes > 0 ? $" with the prices you changed ({choices.Changes})" : "")}, not what your plan costs."
            + (choices.IsInDollars ? "" : string.Create(System.Globalization.CultureInfo.InvariantCulture, $" In {choices.Currency} at the rate you typed{(choices.RateSet is { } day ? $" on {day:yyyy-MM-dd}" : "")}: 1 USD is {choices.Rate:0.##########} {choices.Currency}."))
            + (by is null && groups.Count > 1 && once.Count < uses.Count ? " The accounts add up to more than the total, because a copied conversation counts at each account that has it, and once in the total." : "")
            + (total.Unpriced > 0 ? " + means some tokens have no known price and aren't in it." : "")
            + (total.IsLow ? " Grok marked some of these counts as too low, so what has them is at least that much." : "")
            + (uses.Any(u => u.Account.Provider is Provider.Kimi or Provider.Grok) ? " Kimi and Grok don't save the use of everything that was stopped, so the real use can be higher." : ""));
        return 0;
    }

    public static async Task<Reading> ReadUsage(Account account, IReadOnlyList<Account> all, CancellationToken cancel)
    {
        try { return new(account, await Usage.ReadAsync(account, new(AccountStore.DefaultRoot), all, cancel), null); }
        catch (GraftException e) { return new(account, new([]), e.Message); }
        catch (OperationCanceledException) { return new(account, new([]), "The service took too long to answer. Try again later."); }
        catch (Exception e) { return new(account, new([]), $"Its usage couldn't be read ({e.GetType().Name})."); }
    }
}
