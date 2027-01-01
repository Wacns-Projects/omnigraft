using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using OmniGraft.Core;

/// <summary>What the full-screen view reads and does, so that a test can stand in for each.</summary>
internal sealed record ScreenSources(Func<JsonObject?> Settings, Func<IReadOnlyList<ScreenAccount>> Accounts, Func<IReadOnlyList<Account>, bool, Task<IReadOnlyList<WatchedLimits>>> Limits, Func<ScreenWork, Task<Outcome>> Work);

/// <summary>Everything about the accounts on one screen in the terminal, for the keyboard. ScreenModel says what is shown, and this keeps it going.</summary>
internal static class ScreenView
{
    public const string Usage = "omnigraft screen";
    private const int ForSettings = 2_000, ForAccounts = 10_000, ForLimits = 60_000;

    /// Until the person ends it.
    public static async Task<int> RunAsync(string root, string version, string? launcher)
    {
        using var terminal = new ScreenTerminal();
        using var stop = new CancellationTokenSource();
        // Once more ends it at once, whatever it is waiting for.
        Console.CancelKeyPress += (_, e) => { if (stop.IsCancellationRequested) terminal.Dispose(); else { e.Cancel = true; stop.Cancel(); } };
        var model = new ScreenModel();
        var gate = new ReadGate(root);
        AccountStore Store() => new(root) { UserPath = WindowsPath.OfThisPerson() };
        var watch = new LimitWatch(TimeSpan.FromMinutes(5), async a =>
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            limit.CancelAfter(TimeSpan.FromSeconds(60));
            return await OmniGraft.Core.Usage.ReadAsync(a, gate, Store().All(), limit.Token);
        }, a => LastReading.Of(a, gate), () => DateTimeOffset.UtcNow, a => AccountNetwork.Allows(a, root));
        var worker = new ScreenWorker(root, version, model.Title, launcher);
        // Both are begun on the thread that shows them, so that whatever began is known at the end.
        Task? reading = null;
        Task? working = null;
        var sources = new ScreenSources(() => Look(root), () => Find(Store(), gate), (accounts, byHand) =>
        {
            var look = Task.Run(() => watch.LookAsync(accounts, byHand), CancellationToken.None);
            reading = look;
            return look;
        }, work =>
        {
            var its = Task.Run(() => worker.DoAsync(work), CancellationToken.None);
            working = its;
            return its;
        });
        async Task EndedAsync()
        {
            if (working is not null) await working.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            await worker.Dressing.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            await WatchView.EndedAsync(reading, OmniGraft.Core.Usage.FinishAsync);
        }

        // The window of the terminal was closed. Windows waits a few seconds, which is enough for a sign-in that is just being saved.
        using var closed = PosixSignalRegistration.Create(PosixSignal.SIGHUP, _ => { stop.Cancel(); terminal.Dispose(); EndedAsync().Wait(4000); });
        Shown last;
        try { last = await ShowAsync(terminal, model, sources, stop.Token); }
        finally { stop.Cancel(); terminal.Dispose(); }
        if (last.Say.Length > 0) Console.WriteLine(last.Say);
        var ending = EndedAsync();
        if (await Task.WhenAny(ending, Task.Delay(1500)) != ending) Console.Error.WriteLine("Waiting up to a minute for what is under way to end. Ctrl+C again ends it now, which can cost a sign-in that is being renewed.");
        await ending;
        if (last.Unfinished is null) return 0;
        // Nobody could see it any more.
        var done = await last.Unfinished;
        Console.WriteLine(done.Question is not null ? "It needed an answer first, so it wasn't done." : model.Safe(done.Say));
        return done.IsProblem ? 1 : 0;
    }

    private static JsonObject? Look(string root)
    {
        try { return SettingsFile.Look(root); }
        catch (GraftException) { return null; }
    }

    internal static List<ScreenAccount> Find(AccountStore store, ReadGate gate)
    {
        List<Running.Entry>? processes = null;
        try { processes = Running.Snapshot(); }
        // Whether they are open isn't known then, which the list says.
        catch (GraftException) { }
        var apps = Enum.GetValues<Provider>().ToDictionary(p => p, Apps.FindDesktop);
        // A reading that Of hands back is of whoever is signed in there now.
        var users = store.All().Where(Apps.IsListed).Select(a => (Account: a, SignIn: SignIn.Read(a) with { Claude = OmniGraft.Core.Usage.ClaudeLoginsOf(a) }, Last: LastReading.Of(a, gate)))
            .Select(a => (a.SignIn, a.Last, User: new LimitUser(a.Account, a.SignIn, null, a.Last?.Source, a.Last is not null, a.SignIn.Claude?.Of(a.Last?.Source)))).ToList();
        var all = users.Select(u => u.User).ToList();
        return [.. users.Select(u => new ScreenAccount(u.User.Account, processes is null || u.User.Account.LimitsOnly || !AppParts.HasDesktop(u.User.Account.Provider) ? null : Running.Find(u.User.Account, processes, apps[u.User.Account.Provider]) is not null, u.SignIn.Email, u.Last)
        {
            SharesWith = [.. SharedLimits.Of(u.User, all, o => o).Where(o => o != u.User).Select(o => o.Account)],
        })];
    }

    /// <summary>What to say once the terminal is as before, and what was still being done when the person ended the view.</summary>
    internal sealed record Shown(string Say = "", Task<Outcome>? Unfinished = null);

    internal static async Task<Shown> ShowAsync(ITerminal terminal, ScreenModel model, ScreenSources sources, CancellationToken stop)
    {
        var hasColour = Environment.GetEnvironmentVariable("NO_COLOR") is not { Length: > 0 };
        var (accounts, limits) = ((IReadOnlyList<ScreenAccount>)[], new Dictionary<(Provider, string), (WatchedLimits Its, string? Email, long At)>());
        var (shown, size) = ("", (0, 0));
        var (settingsAt, accountsAt, limitsAt, drawnAt) = (0L, 0L, 0L, 0L);
        DateTimeOffset? asked = null;
        Task<JsonObject?>? settings = null;
        // When the look at the accounts began that is shown now, and the one under way.
        var (foundFrom, findingFrom) = (0L, 0L);
        Task<IReadOnlyList<ScreenAccount>>? finding = null;
        Task<IReadOnlyList<WatchedLimits>>? looking = null;
        Task<Outcome>? working = null;
        // First of all, as it says whether names may be shown.
        model.Take(sources.Settings());

        while (!stop.IsCancellationRequested)
        {
            var isNew = false;
            while (terminal.HasKey)
            {
                var wasTyping = model.IsTyping;
                var work = model.Press(terminal.ReadKey());
                isNew = true;
                // What was pasted behind the first line isn't meant as keys.
                if (wasTyping && !model.IsTyping) while (terminal.HasKey) terminal.ReadKey();
                if (work is null) continue;
                if (work.Do == Do.Quit) return new(Unfinished: working);
                if (work.Do == Do.Refresh)
                {
                    if (looking is not null) { model.Say("The limits are being read already."); continue; }
                    (asked, limitsAt) = (DateTimeOffset.UtcNow, 0);
                    model.Say("Reading the limits...");
                    continue;
                }
                model.Begin(work, work.Do switch
                {
                    Do.LookForUpdate => "Looking for an update...", Do.InstallUpdate => "Asking OmniGraft to install it...", Do.Set => "Saving...",
                    Do.Close => $"Closing {model.Title(work.Account!)}...", _ => "One moment...",
                });
                working = sources.Work(work);
            }

            var now = Environment.TickCount64;
            if (working is { IsCompleted: true })
            {
                var done = await working;
                (working, settingsAt, accountsAt, isNew) = (null, 0, 0, true);
                model.End();
                if (done.Ends) return new(done.Say);
                if (done is { Question: { } question, Next: { } next }) { model.Say(""); model.Ask(question, next); }
                else model.Say(done.Say, done.IsProblem);
            }
            if (settings is { IsCompleted: true }) { model.Take(await settings); (settings, settingsAt, isNew) = (null, now + ForSettings, true); }
            if (finding is { IsCompleted: true })
            {
                // Such as a list of accounts that another program holds just now. The next look finds it.
                try { (accounts, foundFrom) = (await finding, findingFrom); Show(); }
                catch (GraftException e) { model.Say(e.Message, true); }
                (finding, accountsAt, isNew) = (null, now + ForAccounts, true);
            }
            if (looking is { IsCompleted: true })
            {
                var all = await looking;
                foreach (var its in all) limits[ScreenModel.Key(its.Account)] = (its, accounts.FirstOrDefault(a => ScreenModel.Key(a.Account) == ScreenModel.Key(its.Account))?.Email, now);
                if (asked is { } since)
                    model.Say(all.Any(a => a.Reading?.Read >= since) ? "The limits were read again." : all.Any(a => a.Problem is not null) ? "Nothing newer was read. The details of an account say why." : "These are the newest. A limit is read at most once a minute.");
                (looking, limitsAt, asked, isNew) = (null, now + ForLimits, null, true);
                Show();
            }
            if (settings is null && now >= settingsAt) settings = Task.Run(sources.Settings, CancellationToken.None);
            if (finding is null && now >= accountsAt) (finding, findingFrom) = (Task.Run(sources.Accounts, CancellationToken.None), now);
            if (looking is null && now >= limitsAt && accounts.Count > 0)
            {
                var (whom, byHand) = (accounts.Select(a => a.Account).Where(a => !a.Paused && AppParts.HasLimits(a.Provider)).ToList(), asked is not null);
                looking = sources.Limits(whom, byHand);
            }

            // Times and figures get older by themselves.
            if (isNew || size != terminal.Size || now >= drawnAt + 5_000)
            {
                var isResized = size != terminal.Size;
                size = terminal.Size;
                var frame = Frame(model.Render(size.Item1, size.Item2, DateTimeOffset.UtcNow), hasColour);
                if (frame != shown || isResized) terminal.Write((isResized ? "\e[2J" : "") + frame);
                (shown, drawnAt) = (frame, now);
            }
            try { await Task.Delay(40, stop); }
            catch (OperationCanceledException) { }
        }
        return new(Unfinished: working);

        void Show() => model.Take([.. accounts.Select(With)]);

        // What was found with the account is certainly of whoever is signed in there now. The limits that were read before that may be somebody else's by now.
        ScreenAccount With(ScreenAccount a)
        {
            var key = ScreenModel.Key(a.Account);
            if (!limits.TryGetValue(key, out var read)) return a with { WasAsked = a.Account.Paused };
            var (its, email, at) = read;
            var ofNow = a with { Reading = its.Reading, Problem = its.Problem, WasAsked = true };
            if (foundFrom <= at) return ofNow;
            // Two notes of one reading can be some seconds apart.
            var isOther = a.Email != email || its is { IsKept: true, Reading: { } before } && (a.Reading is null || before.Read - a.Reading.Read > TimeSpan.FromMinutes(2));
            if (!isOther) return ofNow;
            limits.Remove(key);
            limitsAt = 0;
            return a with { WasAsked = a.Account.Paused };
        }
    }

    /// The chosen line is turned round, and a heading is bold. Colours are only for limits that run low, which have a sign as well.
    internal static string Frame(IReadOnlyList<ScreenLine> lines, bool hasColour) => "\e[H" + string.Join("\r\n", lines.Select(l =>
        l.Shade switch { Shade.Title => "\e[1m", Shade.Chosen => "\e[7m", Shade.Low when hasColour => "\e[1;31m", Shade.Soon when hasColour => "\e[33m", _ => "" } + l.Text + "\e[0m\e[K")) + "\e[J";
}
