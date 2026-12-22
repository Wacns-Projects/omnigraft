using System.Collections.ObjectModel;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>What the window and the tray menu show. Used from the UI thread only;
/// everything slow runs elsewhere and comes back through await.</summary>
internal sealed class MainModel : Observable
{
    private static readonly TimeSpan ReadAtMostEvery = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan ReadGivesUpAfter = TimeSpan.FromSeconds(90);

    private readonly IBackend backend;
    private readonly Func<DateTimeOffset> now;
    private readonly CancellationTokenSource quitting = new();
    private readonly SemaphoreSlim readers = new(3);
    private readonly HashSet<AccountRow> warned = [];
    private bool polling, loaded, refreshing;
    private string loadError = "", message = "", updated = "";
    private bool messageIsError;
    private IReadOnlyList<Offer> imports = [];
    private string? newVersion;
    private string updateOffer = "";
    private string updateMessage = "";
    private bool checking, updating, checkAsked;
    private DateTimeOffset? lastChecked;
    private static readonly TimeSpan ChecksEvery = TimeSpan.FromHours(12);

    public MainModel(IBackend backend, Func<DateTimeOffset>? now = null)
    {
        this.backend = backend;
        this.now = now ?? (() => DateTimeOffset.Now);
        Settings = backend.LoadSettings();
    }

    /// Raised with a title and text when a limit runs low.
    public event Action<string, string>? Alert;
    /// Raised after looking at which accounts are open.
    public event Action? Polled;
    /// Raised when there is something new to tell the person.
    public event Action? MessageShown;

    public Settings Settings { get; }
    public ObservableCollection<AppGroup> Groups { get; } = new(Enum.GetValues<Provider>().Select(p => new AppGroup(p)));
    public IEnumerable<AccountRow> Rows => Groups.SelectMany(g => g.Rows);

    public bool Loaded { get => loaded; private set { loaded = value; Changed(""); } }
    public string LoadError { get => loadError; private set { loadError = value; Changed(""); } }
    public bool ShowsLoading => !loaded && loadError.Length == 0;
    public bool ShowsList => loaded && loadError.Length == 0;
    public bool ShowsWelcome => ShowsList && Rows.All(r => r.Account.IsDefault);

    public string Message { get => message; private set => Set(ref message, value); }
    public bool MessageIsError { get => messageIsError; private set => Set(ref messageIsError, value); }
    public bool Refreshing { get => refreshing; private set { Set(ref refreshing, value); Changed(nameof(RefreshState)); } }
    public string Updated { get => updated; private set { Set(ref updated, value); Changed(nameof(RefreshState)); } }
    public string RefreshState => refreshing ? "Refreshing…" : updated;

    public string ImportOffer => string.Join("\n", imports.GroupBy(i => i.Tool).Select(g =>
        $"{g.Key} has {(g.Count() == 1 ? "an account that isn’t" : $"{g.Count()} accounts that aren’t")} listed here: {string.Join(", ", g.Select(i => i.Name))}."));

    public int AlertBelow
    {
        get => Settings.AlertBelow;
        set
        {
            if (value == Settings.AlertBelow) return;
            Settings.AlertBelow = value;
            Changed();
            foreach (var row in Rows) ShowLimits(row);
            SaveSettings();
        }
    }

    public bool StartsWithWindows
    {
        get { try { return backend.StartsWithWindows; } catch (Exception) { return false; } }
        set
        {
            try { backend.StartsWithWindows = value; }
            catch (Exception e) { Say(Problem.Describe(e, "Couldn’t change whether OmniGraft starts with Windows."), true); }
            Changed();
        }
    }

    public static string Version => "OmniGraft " + (typeof(MainModel).Assembly.GetName().Version?.ToString(3) ?? "");

    public bool ChecksForUpdates
    {
        get => Settings.CheckForUpdates;
        set
        {
            Settings.CheckForUpdates = value;
            Changed();
            SaveSettings();
        }
    }

    /// Raised when a downloaded update is waiting for the app to quit.
    public event Action? ReadyToUpdate;
    public string UpdateOffer { get => updateOffer; private set => Set(ref updateOffer, value); }
    public bool CanUpdate => !updating && !checking;
    public bool CanCheck => CanUpdate;

    public async Task CheckForUpdateAsync(bool asked = false)
    {
        // A check that is already running answers the person too.
        checkAsked |= asked && !updating;
        if (checking || updating) return;
        // Counted from the last answer, so that a check without a connection is tried again soon.
        if (!asked && (!Settings.CheckForUpdates || now() - lastChecked < ChecksEvery)) return;
        checking = true;
        UpdateStateChanged();
        ClearUpdateMessage();
        try
        {
            var found = await Task.Run(backend.FindUpdate);
            lastChecked = now();
            if (found is null)
            {
                UpdateOffer = "";
                if (checkAsked) SayUpdate($"{Version} is the newest version.");
            }
            else if (found != newVersion)
            {
                UpdateOffer = $"OmniGraft {found} is available.";
                if (!checkAsked) Alert?.Invoke($"OmniGraft {found} is available", "Open OmniGraft to install it.");
            }
            newVersion = found;
        }
        // Nobody asked, and the next check is hours away.
        catch (Exception e) { if (checkAsked) SayUpdate(Problem.Describe(e, "Couldn’t check for updates."), true); }
        finally
        {
            checking = checkAsked = false;
            UpdateStateChanged();
        }
    }

    private void UpdateStateChanged()
    {
        Changed(nameof(CanUpdate));
        Changed(nameof(CanCheck));
    }

    private void SayUpdate(string text, bool isError = false) => Say(updateMessage = text, isError);

    /// An old answer must not stay beside a new one.
    private void ClearUpdateMessage()
    {
        if (updateMessage.Length > 0 && Message == updateMessage) Say("");
        updateMessage = "";
    }

    public async Task UpdateAsync()
    {
        if (updating || checking || newVersion is not { } version) return;
        updating = true;
        UpdateStateChanged();
        ClearUpdateMessage();
        try
        {
            UpdateOffer = $"Downloading OmniGraft {version}…";
            var progress = new Progress<int>(done => { if (updating) UpdateOffer = $"Downloading OmniGraft {version}… {done}%"; });
            await Task.Run(() => backend.DownloadUpdate(((IProgress<int>)progress).Report, quitting.Token));
            await Task.Run(backend.InstallUpdateAfterExit);
            ReadyToUpdate?.Invoke();
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            UpdateOffer = $"OmniGraft {version} is available.";
            SayUpdate(Problem.Describe(e, "The update couldn’t be installed."), true);
        }
        finally
        {
            updating = false;
            UpdateStateChanged();
        }
    }

    public void Say(string text, bool isError = false)
    {
        MessageIsError = isError;
        Message = text;
        if (text.Length > 0) MessageShown?.Invoke();
    }

    public void SaveSettings()
    {
        try { backend.SaveSettings(Settings); }
        catch (Exception e) { Say(Problem.Describe(e, "Couldn’t save the settings."), true); }
    }

    public void Quit() => quitting.Cancel();

    /// Reads the list of accounts again and fits the rows to it.
    public async Task LoadAsync()
    {
        try
        {
            var (accounts, installed) = await Task.Run(() =>
                (backend.Accounts(), Enum.GetValues<Provider>().ToDictionary(p => p, backend.Installed)));
            Merge(accounts, installed);
            loadError = "";
            Loaded = true;
        }
        catch (Exception e)
        {
            LoadError = Problem.Describe(e, "The account list can’t be read.");
            return;
        }
        // An unreadable Claude Graft folder only means there is nothing to offer.
        try { imports = await Task.Run(backend.ToImport); }
        catch (Exception) { imports = []; }
        Changed(nameof(ImportOffer));
    }

    private void Merge(IReadOnlyList<Account> accounts, Dictionary<Provider, bool> installed)
    {
        foreach (var group in Groups)
        {
            group.Installed = installed[group.Provider];
            // With the app missing, its own account has nothing to open.
            var wanted = accounts.Where(a => a.Provider == group.Provider && (group.Installed || !a.IsDefault)).ToList();
            foreach (var gone in group.Rows.Where(r => !wanted.Any(a => a.DataDir == r.Account.DataDir)).ToList()) group.Rows.Remove(gone);
            for (var i = 0; i < wanted.Count; i++)
            {
                var at = group.Rows.ToList().FindIndex(r => r.Account.DataDir == wanted[i].DataDir);
                if (at < 0) group.Rows.Insert(i, new AccountRow(wanted[i], group.Installed));
                else
                {
                    if (at != i) group.Rows.Move(at, i);
                    group.Rows[i].Account = wanted[i];
                    group.Rows[i].Installed = group.Installed;
                }
            }
            group.RowsChanged();
        }
    }

    /// Checks which accounts are open, and whether anyone has signed in since.
    public async Task PollAsync()
    {
        if (polling || !ShowsList) return;
        polling = true;
        try
        {
            var rows = Rows.ToList();
            var accounts = rows.Select(r => r.Account).ToList();
            var open = await Task.Run(() => backend.OpenAccounts(accounts));
            foreach (var row in rows.Where(r => !r.Busy))
            {
                var found = open.FirstOrDefault(o => o.Account.Provider == row.Account.Provider && o.Account.DataDir == row.Account.DataDir);
                row.IsHidden = found?.Hidden == true;
                row.IsOpen = found is not null;
            }
            Polled?.Invoke();
            // Not awaited: a slow answer would hold up the next check of what is open.
            foreach (var row in rows.Where(r => r.IsOpen == true && (r.SignIn is { SignedIn: false } || AwaitsSignIn(r)))) _ = ReadUsageAsync(row);
        }
        // The next check is seconds away, and the last known state is better than none.
        catch (Exception) { }
        finally { polling = false; }
    }

    public async Task RefreshAsync(bool asked = false)
    {
        if (Refreshing) return;
        Refreshing = true;
        try
        {
            // The omnigraft command, or Setup of one of the apps, may have changed the list.
            await LoadAsync();
            if (!ShowsList) return;
            var read = await Task.WhenAll(Rows.ToList().Select(r => ReadUsageAsync(r, asked)));
            if (read.Any(r => r == true)) Updated = $"Updated {now():t}";
            else if (asked && read.All(r => r is null) && Rows.Any(r => r.LastRead is not null))
                Say("Usage was checked less than a minute ago. Try again shortly.");
        }
        finally { Refreshing = false; }
    }

    /// An extra Antigravity account that may never have been signed in. Asking agy about one
    /// could start a sign-in nobody expects, so that is left until the person asks.
    private static bool AwaitsSignIn(AccountRow row) =>
        row.Account is { Provider: Provider.Antigravity, IsDefault: false } && row.SignIn is { SignedIn: null } && row.LastSuccess is null;

    /// Reads one account's usage. True when it was read, false when that failed, null when it was left out.
    private async Task<bool?> ReadUsageAsync(AccountRow row, bool asked = false)
    {
        if (row.Reading || now() - row.LastRead < ReadAtMostEvery) return null;
        row.Reading = true;
        var cancel = quitting.Token;
        var held = false;
        try
        {
            await readers.WaitAsync(cancel);
            held = true;
            var account = row.Account;
            row.SignIn = await Task.Run(() => backend.ReadSignIn(account), cancel);
            if (row.SignIn.SignedIn == false)
            {
                row.RawLimits = [];
                row.Limits = [];
                row.UsageFailed = false;
                row.UsageNote = $"Usage shows here once you open this account and sign in. {(account.IsDefault ? null : SignIn.Caution(account.Provider))}".TrimEnd();
                return null;
            }
            if (!asked && AwaitsSignIn(row))
            {
                // Keeps the reason from the last time the person asked.
                if (!row.UsageFailed) row.UsageNote = "Once you have signed in to this account, choose Refresh to see its usage.";
                return null;
            }
            row.LastRead = now();
            if (row.Limits.Count == 0) row.UsageNote = "Reading usage…";
            using var giveUp = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            giveUp.CancelAfter(ReadGivesUpAfter);
            row.RawLimits = await Task.Run(() => backend.ReadUsage(account, giveUp.Token), giveUp.Token);
            row.LastSuccess = now();
            row.UsageFailed = false;
            row.UsageNote = row.RawLimits.Count == 0 ? $"{Providers.Label(account.Provider)} reports no usage limits for this account." : "";
            ShowLimits(row);
            Warn(row);
            return true;
        }
        catch (Exception) when (cancel.IsCancellationRequested) { return null; }
        catch (Exception e)
        {
            var problem = e is OperationCanceledException
                ? $"{Providers.Label(row.Account.Provider)} took too long to answer."
                : Problem.Describe(e, "Usage couldn’t be read.");
            row.UsageFailed = true;
            // A limit that has reset since says nothing about now.
            row.RawLimits = row.RawLimits.Where(l => !(l.Resets <= now())).ToList();
            ShowLimits(row);
            row.UsageNote = row.Limits.Count > 0 && row.LastSuccess is { } last ? $"Shown as of {Wording.At(last, now())}. {problem}" : problem;
            return false;
        }
        finally
        {
            row.Reading = false;
            if (held) readers.Release();
        }
    }

    private void ShowLimits(AccountRow row) =>
        row.Limits = row.RawLimits.Select(l => LimitRow.From(l, Settings.AlertBelow == 0 ? 10 : Settings.AlertBelow, now())).ToList();

    private void Warn(AccountRow row)
    {
        var id = row.Account.DataDir ?? Providers.Key(row.Account.Provider) + " default";
        var due = row.RawLimits.Where(l => LowUsage.Due(Settings, id, l, now())).Select(l => LimitRow.From(l, 100, now())).ToList();
        if (due.Count == 0) return;
        SaveSettings();
        foreach (var limit in due)
            Alert?.Invoke($"{Providers.Label(row.Account.Provider)} usage is low",
                $"{row.Name}: {limit.Name} limit, {limit.Left.ToLowerInvariant()}. {limit.Resets}".TrimEnd());
    }

    public Task OpenAsync(AccountRow row) => OpenAsync(row, "");

    private async Task OpenAsync(AccountRow row, string said)
    {
        if (row.Busy) return;
        row.Busy = true;
        try
        {
            if (await Task.Run(() => backend.Warning(row.Account)) is { } warning && (said.Length > 0 || warned.Add(row)))
                Say($"{said} {warning}".TrimStart());
            await Task.Run(() => backend.Open(row.Account));
        }
        catch (Exception e) { Say(Problem.Describe(e, $"{row.FullName} couldn’t be opened."), true); }
        finally { row.Busy = false; }
        await PollAsync();
    }

    /// Closes the account for good. An app that only hides its window is stopped, so ask the person first.
    public async Task CloseAsync(AccountRow row)
    {
        if (row.Busy) return;
        row.Busy = true;
        try
        {
            switch (await Task.Run(() => backend.Close(row.Account)))
            {
                case CloseResult.Hidden:
                // A ChatGPT that is signed out does not answer at all. It has no unsaved files to ask about.
                case CloseResult.StillOpen when row.Account.Provider == Provider.ChatGpt:
                    await Task.Run(() => backend.Quit(row.Account));
                    break;
                case CloseResult.StillOpen:
                    Say($"“{row.Name}” is still open. It may be asking you something: check its window. To stop it anyway, choose Quit in its … menu.", true);
                    break;
            }
        }
        catch (Exception e) { Say(Problem.Describe(e, $"{row.FullName} couldn’t be closed."), true); }
        finally { row.Busy = false; }
        await PollAsync();
    }

    public async Task QuitAsync(AccountRow row)
    {
        if (row.Busy) return;
        row.Busy = true;
        try
        {
            await Task.Run(() => backend.Quit(row.Account));
            Say("");
        }
        catch (Exception e) { Say(Problem.Describe(e, $"{row.FullName} couldn’t be stopped."), true); }
        finally { row.Busy = false; }
        await PollAsync();
    }

    /// Adds an account and opens it for signing in. Returns what is wrong, or null.
    public async Task<string?> AddAsync(Provider provider, string name)
    {
        Account account;
        try { account = await Task.Run(() => backend.Add(provider, name)); }
        catch (Exception e) { return Problem.Describe(e, "The account couldn’t be added."); }
        await LoadAsync();
        if (Rows.FirstOrDefault(r => r.Account.DataDir == account.DataDir) is not { } row) return null;
        _ = ReadUsageAsync(row);
        if (row.Installed)
        {
            var added = $"Added “{account.Name}”. Sign in once in the {Providers.Label(provider)} window that opens. {SignIn.Caution(provider)}".TrimEnd();
            Say(added);
            _ = OpenAsync(row, added);
        }
        else Say($"Added “{account.Name}”. {Providers.Label(provider)} for Windows isn’t installed, so for now only a terminal can use it.");
        return null;
    }

    public async Task<string?> RenameAsync(AccountRow row, string name)
    {
        try { row.Account = await Task.Run(() => backend.Rename(row.Account, name)); }
        catch (Exception e) { return Problem.Describe(e, "The account couldn’t be renamed."); }
        Say($"Renamed to “{row.Name}”. Desktop shortcuts made before this still use the old name.");
        return null;
    }

    public async Task<string?> RemoveAsync(AccountRow row, bool deleteFiles)
    {
        try { await Task.Run(() => backend.Remove(row.Account, deleteFiles)); }
        catch (Exception e) { return Problem.Describe(e, "The account couldn’t be removed."); }
        await LoadAsync();
        Say(deleteFiles && !row.Account.Imported ? $"Removed “{row.Name}” and deleted its files." : $"Removed “{row.Name}” from the list. Its files are still there.");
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
            var signIn = new List<string>();
            var problems = new List<string>();
            foreach (var offer in imports)
            {
                var name = ClaudeGraft.AccountName(offer.Name,
                    Rows.Where(r => r.Account.Provider == offer.Provider).Select(r => r.Account.Name).Concat(added));
                var account = await Task.Run(() => backend.Import(name, offer));
                folders.Add(account.DataDir);
                added.Add(name);
                if (offer.DataDir is not null) continue;
                if (withLogins && offer.Login is not null)
                {
                    try { await Task.Run(() => backend.BringLogin(account, offer)); continue; }
                    catch (Exception e) { problems.Add(Problem.Describe(e, $"The login for “{name}” couldn’t be brought.")); }
                }
                signIn.Add(name);
            }
            Say($"Imported {string.Join(", ", added)}. The other tools keep their own accounts."
                + (signIn.Count == 0 ? "" : $" Open {string.Join(" and ", signIn)} and sign in once.")
                + string.Concat(problems.Distinct().Select(p => " " + p)), problems.Count > 0);
        }
        catch (Exception e) { Say(Problem.Describe(e, "The accounts couldn’t be imported."), true); }
        await LoadAsync();
        // Not a refresh, which does nothing while another is running.
        await Task.WhenAll([PollAsync(), .. Rows.Where(r => folders.Contains(r.Account.DataDir)).ToList().Select(r => ReadUsageAsync(r))]);
    }

    public async Task DoAsync(Action<IBackend> action, string done, string fallback)
    {
        try
        {
            await Task.Run(() => action(backend));
            if (done.Length > 0) Say(done);
        }
        catch (Exception e) { Say(Problem.Describe(e, fallback), true); }
    }
}
