using OmniGraft.Core;

namespace OmniGraft.App;

/// What is done with an account: opened, closed, added, moved, described and removed.
internal sealed partial class MainModel
{
    /// Whether the person still wants the folder counted. If that can't be read they do, or its counts would be forgotten.
    private bool HasPlace(Account account)
    {
        try { return backend.LoadTokenChoices().Places.Any(p => p.Provider == account.Provider && Files.Same(p.Folder, account.HomeDir!)); }
        catch (Exception e) when (TokenCounting.IsUnreadable(e)) { return true; }
    }

    public Task OpenAsync(AccountRow row) => OpenAsync(row, null);

    private async Task OpenAsync(AccountRow row, Func<string>? said)
    {
        if (row.Busy) return;
        // It says beside the account how that went.
        if (row.IsInTerminal) { await OpenTerminalAsync(row); return; }
        row.Busy = true;
        try
        {
            RefuseWhileErasing(row.Account);
            if (await Task.Run(() => backend.OpenQuestion(row.Account)) is { } question && !ConfirmOpen(question)) return;
            // One that was just added said so where its name was typed.
            if (said is null && row.IsOpen != true && SignIn.Question(row.Account, row.SignIn) is { } risk && !ConfirmOpen(risk)) return;
            if (await Task.Run(() => backend.Warning(row.Account)) is { } warning && (said is not null || warned.Add(row)))
                Say(() => $"{said?.Invoke()} {warning}".TrimStart());
            if (row.IsOpen != true) FollowerOf(row.Provider)?.OpensByHand(row.Account);
            await LaunchAsync(row.Account);
            Log(new(LogEvent.Opened, row.Account));
        }
        catch (Exception e) { Say(() => Problem.Describe(e, Phrase.Of($"{row.FullName} couldn’t be opened.")), true); }
        finally { row.Busy = false; }
        await PollAsync();
    }

    /// Closes the account for good. An app that only hides its window is stopped, so ask the person first.
    public async Task CloseAsync(AccountRow row)
    {
        if (row.Busy) return;
        var (result, problem) = await EndAsync(row);
        if (problem is not null) Say(() => Problem.Describe(problem, Phrase.Of($"{row.FullName} couldn’t be closed.")), true);
        else if (result == CloseResult.StillOpen) Say(() => Phrase.Of($"“{row.Name}” is still open. It may be asking you something: check its window. To stop it anyway, choose Quit in its menu."), true);
        await PollAsync();
    }

    public async Task QuitAsync(AccountRow row)
    {
        if (row.Busy) return;
        // It can have been removed while the person was asked, and another one can use its folder now.
        if (!AllRows.Contains(row)) { Say(() => Phrase.Of($"{row.FullName} isn’t in the list any more, so nothing was done."), true); return; }
        (row.Closes, row.Busy) = (true, true);
        FollowerOf(row.Provider)?.Closes(row.Account);
        try
        {
            await Task.Run(() => backend.Quit(row.Account));
            Log(new(LogEvent.Closed, row.Account));
            Say("");
        }
        catch (Exception e) { FollowerOf(row.Provider)?.StaysOpen(row.Account); Say(() => Problem.Describe(e, Phrase.Of($"{row.FullName} couldn’t be stopped.")), true); }
        finally { (row.Closes, row.Busy) = (false, false); }
        await PollAsync();
    }

    /// Adds an account and opens it for signing in. Returns what is wrong, or null.
    public async Task<string?> AddAsync(Provider provider, string name)
    {
        var (added, problem) = await AddOnlyAsync(provider, name);
        if (added is not { } row) return problem;
        var account = row.Account;
        if (row.IsInTerminal) Say(() => Phrase.Of($"Added “{HiddenNames.Name(account)}”. Choose “Sign in” in its menu next."));
        else if (row.Installed)
        {
            string said() => $"{Phrase.Of($"Added “{HiddenNames.Name(account)}”. Sign in once in the {Providers.Label(provider)} window that opens.")} {SignIn.Caution(provider)}".TrimEnd();
            Say(said);
            _ = OpenAsync(row, said);
        }
        else Say(() => Phrase.Of($"Added “{HiddenNames.Name(account)}”. {Providers.Label(provider)} for Windows isn’t installed, so for now only a terminal can use it."));
        return null;
    }

    /// Adds an account and leaves it closed. Neither a row nor a problem means that the list couldn't be read.
    public Task<(AccountRow? Row, string? Problem)> AddOnlyAsync(Provider provider, string name) => AddOnlyAsync(provider, () => backend.Add(provider, name));

    /// Hands back why the login of the usual ChatGPT couldn't be moved to a new account, or null.
    public async Task<string?> KeepLoginAsync(AccountRow usual, string name)
    {
        var (row, problem) = await AddOnlyAsync(usual.Provider, () => backend.KeepLogin(name));
        if (row is null) return problem;
        _ = ReadUsageAsync(usual);
        Say(() => Phrase.Of($"The sign-in is in “{HiddenNames.Name(row.Account)}” now. Your usual {Providers.Label(row.Provider)} is signed out."));
        return null;
    }

    private async Task<(AccountRow? Row, string? Problem)> AddOnlyAsync(Provider provider, Func<Account> add)
    {
        Account account;
        try { account = await Task.Run(add); }
        catch (Exception e) { return (null, Problem.Describe(e, Phrase.Of("The account couldn’t be added."))); }
        Log(new(LogEvent.Added, account));
        // It would seem lost in a hidden app.
        Show(provider, true);
        await LoadAsync();
        var row = Rows.FirstOrDefault(r => r.Account.DataDir == account.DataDir);
        if (row is not null) _ = ReadUsageAsync(row);
        return (row, null);
    }

    /// Accounts that can be saved in a file, in their order.
    public IReadOnlyList<AccountRow> Exportable => AllRows.Where(r => AccountFile.CanSave(r.Account)).ToList();

    /// Saves accounts in a file. Says what came of it, with the names as they are when it is asked.
    public async Task<Func<string>> ExportAccountsAsync(string file, IReadOnlyList<AccountRow> rows, string? password)
    {
        SavedAccounts saved;
        try
        {
            saved = await Task.Run(() => backend.ExportAccounts(file, rows.Select(r => r.Account).ToList(), password));
        }
        catch (Exception e) { return () => Problem.Describe(e, Phrase.Of("The accounts couldn’t be exported.")); }
        await LoadAsync();
        // Says beside each that its checks are off now.
        foreach (var row in rows.Where(r => r.Account.Paused)) _ = ReadUsageAsync(row);
        return () => Phrase.Count(saved.Count, $"Saved 1 account in {HiddenNames.Folder(Path.GetFileName(file))}.", $"Saved {Wording.Plain(saved.Count):count} accounts in {HiddenNames.Folder(Path.GetFileName(file))}.")
            + string.Concat(saved.Without.Select(w => " " + WentWithout(HiddenNames.Name(w.Account), HiddenNames.Said(w.Why, ""))))
            + (password is null ? "" : saved.Logins.Count == 0 ? saved.Without.Count > 0 ? "" : " " + Phrase.Of("None of them has a login that can go along.")
                : " " + Phrase.Of($"The login of {Listed(saved.Logins.Select(HiddenNames.Name).ToList())} is in it.") + " " + (saved.Logins.Count == 1 ? Phrase.Of("Import it on the other PC, and don’t use that account here any more.") : Phrase.Of("Import it on the other PC, and don’t use those accounts here any more.")));
    }
    private static string WentWithout(string name, string why) => why.Length == 0 ? Phrase.Of($"“{name}” went without its login.") : $"{Phrase.Of($"“{name}” went without its login:")} {why}";

    internal static string Listed(IReadOnlyList<string> names) => names.Count == 1 ? $"“{names[0]}”" : Phrase.Of($"{string.Join(Phrase.Comma, names.SkipLast(1).Select(n => $"“{n}”"))} and “{names[^1]}”");

    /// What is in a file with accounts, or why it can't be read.
    public async Task<(IReadOnlyList<AccountOffer> Offers, string Problem, bool NeedsPassword)> LookAtAccountsAsync(string file, string? password)
    {
        try { return (await Task.Run(() => backend.LookAtAccounts(file, password)), "", false); }
        catch (PasswordNeeded) { return ([], "", true); }
        catch (Exception e) { return ([], Problem.Describe(e, Phrase.Of("The file couldn’t be read.")), false); }
    }

    /// Imports accounts of a file, all or none. Says what came of it, with the names as they are when it is asked. Left are those not chosen whose login is in the file too.
    public async Task<(bool Done, Func<string> Answer)> ImportAccountsAsync(IReadOnlyList<AccountOffer> offers, bool onlyHere, IReadOnlyList<string>? left = null)
    {
        IReadOnlyList<Account> added;
        try { added = await Task.Run(() => backend.ImportAccounts(offers, onlyHere)); }
        catch (Exception e) { return (false, () => Problem.Describe(e, Phrase.Of("The accounts couldn’t be imported."))); }
        // They would seem lost in a hidden app.
        foreach (var app in added.Select(a => a.Provider).Distinct()) Show(app, true);
        await LoadAsync();
        foreach (var row in Rows.Where(r => added.Any(a => a.DataDir == r.Account.DataDir)).ToList()) _ = ReadUsageAsync(row);
        // They come back in the order of the offers.
        var toSignIn = added.Where((_, i) => !offers[i].HasLogin).ToList();
        static string Names(IEnumerable<Account> its) => Listed(its.Select(HiddenNames.Name).ToList());
        return (true, () => Phrase.Of($"Imported {Names(added)}.")
            + (toSignIn.Count == 0 ? "" : " " + Phrase.Of($"Open {Names(toSignIn)} and sign in once."))
            // Those have no other name than the one in the file.
            + (left is { Count: > 0 } ? " " + (HiddenNames.Hides ? Phrase.Count(left.Count, $"Keep the file: it still has the login of 1 account, which you didn’t import.", $"Keep the file: it still has the login of {Wording.Plain(left.Count):count} accounts, which you didn’t import.")
                    : Phrase.Of($"Keep the file: it still has the login of {Listed(left)}, which you didn’t import."))
                : offers.All(o => !o.HasLogin) ? "" : " " + Phrase.Of("Now delete the file: it still holds the login, also in the Recycle Bin and in backups.")));
    }

    public Task<(string? Chosen, string? Place)> ProgramAsync(Provider app, bool isApp) => Task.Run(() => (backend.ChosenProgram(app, isApp), isApp ? backend.AppPlace(app) : null));
    /// Null for the one that OmniGraft finds by itself. Hands back why it couldn't be chosen, or "".
    public async Task<string> ChooseProgramAsync(Provider app, bool isApp, string? file)
    {
        try { await Task.Run(() => backend.ChooseProgram(app, isApp, file)); return ""; }
        catch (Exception e) when (e is not OutOfMemoryException) { return Problem.Describe(e, Phrase.Of("The choice couldn’t be saved.")); }
    }
    public Task<(string Folder, bool IsChosen)> UsualHomeAsync(Provider app) => Task.Run(() => backend.UsualHome(app));
    public async Task<string> ChooseUsualHomeAsync(Provider app, string? folder)
    {
        try { await Task.Run(() => backend.ChooseUsualHome(app, folder)); }
        catch (Exception e) when (e is not OutOfMemoryException) { return Problem.Describe(e, Phrase.Of("The choice couldn’t be saved.")); }
        // The sign-in and the limits are read from there now.
        await LoadAsync();
        return "";
    }
    public Task<IReadOnlyList<CommandCopy>> FindCommandsAsync(Provider app) => Task.Run(() => backend.FindCommands(app));
    /// Null for the answer while offline, when nobody is asked.
    public async Task<(IReadOnlyDictionary<string, string> Newer, bool Complete)?> NewerCommandsAsync(IReadOnlyList<CommandCopy> copies) =>
        IsOffline ? null : await Task.Run(() => backend.NewerCommandsAsync(copies));
    /// Without a copy it is an installation.
    private readonly Dictionary<Provider, (CommandCopy? Copy, Task<string> Ended)> commandUpdates = [];
    /// The update that still runs in a terminal. The window it was started from may be closed by now.
    public (CommandCopy? Copy, Task<string> Ended)? CommandUpdate(Provider app) => commandUpdates.TryGetValue(app, out var its) && !its.Ended.IsCompleted ? its : null;
    /// Ends when the person closes the terminal. Hands back why it didn't open, or "".
    public Task<string> UpdateCommandAsync(CommandCopy copy)
    {
        // Two at once could get in each other's way.
        if (CommandUpdate(copy.App) is { } running) return running.Ended;
        var ended = RunInTerminalAsync(() => backend.UpdateCommandAsync(copy));
        commandUpdates[copy.App] = (copy, ended);
        return ended;
    }
    /// The same with the maker's installer. An app of which only the command is known is in the list once it is there.
    public Task<string> InstallCommandAsync(Provider app)
    {
        if (CommandUpdate(app) is { } running) return running.Ended;
        var ended = InstallAsync();
        commandUpdates[app] = (null, ended);
        return ended;

        async Task<string> InstallAsync()
        {
            var problem = await RunInTerminalAsync(() => backend.InstallCommandAsync(app));
            if (problem.Length == 0) await LoadAsync();
            return problem;
        }
    }
    private static async Task<string> RunInTerminalAsync(Func<Task> run)
    {
        try { await Task.Run(run); return ""; }
        catch (Exception e) { return Problem.Describe(e, Phrase.Of("The terminal couldn’t be opened.")); }
    }

    public Task<IReadOnlyList<string>> FindSignInsAsync() => Task.Run(backend.FindSignIns);

    /// Lists another tool's folder, to show the limits of the sign-in in it. Gives the account, or why not.
    public async Task<(Account? Added, string Problem)> WatchAsync(string folder)
    {
        Account account;
        try { account = await Task.Run(() => backend.Watch(folder)); }
        catch (Exception e) { return (null, Problem.Describe(e, Phrase.Of("The folder couldn’t be added."))); }
        Show(account.Provider, true);
        await LoadAsync();
        if (Rows.FirstOrDefault(r => r.Account.DataDir == account.DataDir) is { } row) _ = ReadUsageAsync(row);
        return (account, "");
    }

    public async Task<string?> RenameAsync(AccountRow row, string name)
    {
        try { row.Account = await Task.Run(() => backend.Rename(row.Account, name)); }
        catch (Exception e) { return Problem.Describe(e, Phrase.Of("The account couldn’t be renamed.")); }
        Log(new(LogEvent.Renamed, row.Account));
        edits++;
        // Other entries may name it.
        ShowUsage();
        Say(() => Phrase.Of($"Renamed to “{row.Name}”."));
        return null;
    }

    /// What is on the square of an account. "" takes the person's own away, and null leaves what is saved, which can be more than was read.
    public async Task<string?> MarkAsync(AccountRow row, string? initials, string? colour, string? picture = null) => (await TryMarkAsync(row, initials, colour, picture))?.Invoke();

    /// These say what is wrong in words that are asked for when they are shown, as names can be hidden by then.
    private async Task<Func<string>?> TryMarkAsync(AccountRow row, string? initials, string? colour, string? picture = null)
    {
        if (initials is null && colour is null && picture is null) return null;
        try { row.Account = await Task.Run(() => backend.Mark(row.Account, initials, colour, picture)); }
        catch (Exception e) { return () => Problem.Describe(e, Phrase.Of("The initials, the colour and the picture couldn’t be saved.")); }
        edits++;
        // The small window and the icons by the clock have it too.
        ShowUsage();
        return null;
    }

    /// <param name="told">Gets the account whose note the answer tells of, when someone else changed it meanwhile.</param>
    public async Task<string?> DescribeAsync(AccountRow row, string? group, string note, bool paused, string? readFrom, IReadOnlyList<string>? more = null, Account? shown = null, Action<Account>? told = null) =>
        (await TryDescribeAsync(row, group, note, paused, readFrom, more, shown, told))?.Invoke();

    private async Task<Func<string>?> TryDescribeAsync(AccountRow row, string? group, string note, bool paused, string? readFrom, IReadOnlyList<string>? more = null, Account? shown = null, Action<Account>? told = null)
    {
        var (wasPaused, wasFrom) = (row.Account.Paused, row.Account.ReadFrom);
        try { row.Account = await Task.Run(() => backend.Describe(shown is null ? row.Account : shown with { Name = row.Account.Name }, group, note, paused, readFrom, more)); }
        catch (ChangedMeanwhileException e) { row.Account = e.Now; edits++; told?.Invoke(e.Now); return () => e.Message; }
        catch (Exception e) { return () => Problem.Describe(e, Phrase.Of("The details couldn’t be saved.")); }
        edits++;
        Arrange();
        var choseAnother = LimitSource.Known(row.Account.ReadFrom) != LimitSource.Known(wasFrom);
        if (paused == wasPaused && !choseAnother) return null;
        if (choseAnother)
        {
            // The two sign-ins can be different people. When it may be read again stays as it was.
            Forget(row);
            row.LastSuccess = null;
            // The others go back to their own.
            Arrange();
            SaveFigures();
        }
        // It says that checks are off, which is over, or is about the other sign-in.
        if (!paused) row.UsageNote = "";
        _ = ReadUsageAsync(row);
        return null;
    }

    /// <param name="says">False when whoever removes several says it for all of them.</param>
    public async Task<string?> RemoveAsync(AccountRow row, bool deleteFiles, bool says = true, bool forGood = false) => (await TryRemoveAsync(row, deleteFiles, says, forGood))?.Invoke();

    private async Task<Func<string>?> TryRemoveAsync(AccountRow row, bool deleteFiles, bool says, bool forGood = false)
    {
        if (row.Busy) return () => Phrase.Of($"“{row.Name}” is being opened or closed. Try again in a moment.");
        // Until it is gone from the list, or an account that comes back after an update could open while its files are deleted.
        row.Busy = true;
        try { return await RemoveNowAsync(row, deleteFiles, says, forGood); }
        finally { row.Busy = false; }
    }

    private async Task<Func<string>?> RemoveNowAsync(AccountRow row, bool deleteFiles, bool says, bool forGood)
    {
        row.IsBinRefused = false;
        try { await Task.Run(() => backend.Remove(row.Account, deleteFiles, forGood)); }
        catch (Exception e) { row.IsBinRefused = e is BinRefusedException; return () => Problem.Describe(e, Phrase.Of("The account couldn’t be removed.")); }
        Log(new(LogEvent.Removed, row.Account));
        // The plan may still be paid, so what the person typed stays. A link left behind fits no account, so nothing is said when this fails.
        if (Subscriptions.All.Any(s => s.Account == LinkTo(row)))
            await Subscriptions.UntieAsync(LinkTo(row));
        await LoadAsync();
        SaveFigures();
        if (says) Say(() => row.Account.LimitsOnly || row.Account.IsPersonsFolder ? Phrase.Of($"Removed “{row.Name}” from the list. Its folder stays as it is.") : deleteFiles && !forGood ? Phrase.Of($"Removed “{row.Name}”. Its files are in the Recycle Bin. To bring it back, open Settings > Storage.") : deleteFiles && row.Account.Imported ? Phrase.Of($"Removed “{row.Name}” and deleted what OmniGraft made for it. The files of Claude Graft are still there.") : deleteFiles ? Phrase.Of($"Removed “{row.Name}” and deleted its files.") : Phrase.Of($"Removed “{row.Name}” from the list. Its files are still there."));
        return null;
    }

    /// Accounts to import whose saved login can come along.
    public IReadOnlyList<string> SavedLogins => imports.Where(i => i.Login is not null).Select(i => i.Name).ToList();

    public async Task ImportAsync(bool withLogins = false)
    {
        var added = new List<string>();
        var folders = new List<string?>();
        try
        {
            var (shown, signIn, problems) = (new List<Account>(), new List<Account>(), new List<Func<string>>());
            foreach (var offer in imports)
            {
                var name = ClaudeGraft.AccountName(offer.Name,
                    AllRows.Where(r => r.Account.Provider == offer.Provider).Select(r => r.Account.Name).Concat(added));
                var account = await Task.Run(() => backend.Import(name, offer));
                folders.Add(account.DataDir);
                HiddenNames.Learn(this, [account]);
                added.Add(name);
                shown.Add(account);
                if (offer.DataDir is not null) continue;
                if (withLogins && offer.Login is not null)
                {
                    try { await Task.Run(() => backend.BringLogin(account, offer)); continue; }
                    catch (Exception e) { problems.Add(() => Problem.Describe(e, Phrase.Of($"The login for “{HiddenNames.Name(account)}” couldn’t be brought."))); }
                }
                signIn.Add(account);
            }
            Say(() => Phrase.Of($"Imported {string.Join(Phrase.Comma, shown.Select(HiddenNames.Name))}. The other tools keep their own accounts.")
                + (signIn.Count == 0 ? "" : " " + Phrase.Of($"Open {Wording.And(signIn.Select(HiddenNames.Name))} and sign in once."))
                + string.Concat(problems.Select(p => p()).Distinct().Select(p => " " + p)), problems.Count > 0);
        }
        catch (Exception e) { Say(Problem.Describe(e, Phrase.Of("The accounts couldn’t be imported.")), true); }
        await LoadAsync();
        // Not a refresh, which does nothing while another is running.
        await Task.WhenAll([PollAsync(), .. Rows.Where(r => folders.Contains(r.Account.DataDir)).ToList().Select(r => ReadUsageAsync(r))]);
    }

    public bool HasBrowser(AccountRow row) => backend.HasBrowser(row.Account);

    public (string Folder, bool IsNew) OnlineFolder(Account account)
    {
        RefuseWhileErasing(account);
        return backend.OnlineFolder(account);
    }

    public bool HasWebSignIn(AccountRow row) => backend.HasWebSignIn(row.Account);

    /// Returns what is wrong, or nothing. What was opened is said beside the account.
    public async Task<string?> OpenBrowserAsync(AccountRow row, string? page = null)
    {
        try
        {
            RefuseWhileErasing(row.Account);
            var browser = await Task.Run(() => backend.OpenBrowser(row.Account, page));
            if (row.Asked != Asking)
            {
                row.SayOpened(() => Phrase.Of($"Opened {OwnBrowser.Site(row.Account.Provider).Name} in {browser}."));
                row.OpenedAt = now();
            }
            return null;
        }
        catch (Exception e) { return Problem.Describe(e, Phrase.Of("The browser couldn’t be opened.")); }
    }

    public async Task DoAsync(Action<IBackend> action, Func<string>? done, string fallback)
    {
        try
        {
            await Task.Run(() => action(backend));
            if (done is not null) Say(done);
        }
        catch (Exception e) { Say(Problem.Describe(e, fallback), true); }
    }
}
