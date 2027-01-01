using System.IO;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>What goes through the entries a person turned on for an account of Claude Code or Codex: its questions, which are shown one after the
/// other, and the person's messages to sessions of Claude Code. Used from the UI thread, and asked from others.</summary>
internal sealed class Asks(IBackend backend, Func<IReadOnlyList<Account>> accounts, Func<bool> readsSessions, Func<DateTimeOffset> now, CancellationToken quit) : IDisposable
{
    private sealed record Open(AskModel Model, string Key, HookRequest Request, DateTimeOffset? Until);

    /// Nobody can read and decide in less.
    internal static readonly TimeSpan Least = TimeSpan.FromSeconds(10);
    /// How long after ours the own question of Codex can take to be seen.
    private static readonly TimeSpan UntilCodexAsks = TimeSpan.FromSeconds(10), UntilListed = TimeSpan.FromSeconds(6), Between = TimeSpan.FromMilliseconds(500);
    /// Known only when listening begins, because this is made before the app has one.
    private SynchronizationContext? ui;
    private volatile bool isStopped;
    private readonly List<Open> open = [];
    private AskModel? shown;
    /// The sessions of Codex that are asked about, and since when. Never changed, only replaced, because other threads read it.
    private volatile IReadOnlyDictionary<string, DateTimeOffset> waiting = new Dictionary<string, DateTimeOffset>();
    private readonly Dictionary<string, (DateTimeOffset At, string Problem)> last = new(StringComparer.OrdinalIgnoreCase);
    /// The accounts that have it turned on, and when the person last dealt with a question of each session.
    private HashSet<string> on = [];
    private readonly Dictionary<string, DateTimeOffset> before = [];
    private AskPipe? pipe;
    private SayPipe? says;
    private string? name, sayName;

    /// The one to answer now, or null.
    public AskModel? Current => open.Count > 0 ? open[0].Model : null;
    public IEnumerable<AskModel> All => open.Select(o => o.Model);
    public int Others => Math.Max(open.Count - 1, 0);
    public event Action? Changed;
    /// Another one came for an account, or it couldn't be shown.
    public event Action? Came;

    /// A session whose question is on screen here needs no notification too.
    public bool IsAsking(Agent agent) => open.Any(o => o.Key == agent.Key && !o.Request.Holds) || before.TryGetValue(agent.Key, out var ended) && (agent.Since is { } since ? since <= ended : (now() - ended).Duration() < TimeSpan.FromSeconds(5));
    /// Its question can still be on the way, because the command needs a moment.
    public bool MayAsk(Agent agent) => pipe is not null && KeyOf(agent.Home) is { } key && on.Contains(key);
    public bool IsBlocked => pipe is { IsTaken: true };
    public (DateTimeOffset At, string Problem)? LastOf(Account account) => KeyOf(account) is { } key && last.TryGetValue(key, out var its) ? its : null;

    /// Claude Code and Codex can use the same folder.
    private static string KeyOf(Provider app, string id) => $"{app}/{id}";
    private static string? KeyOf(Account account) => HookFile.IdOf(account) is { } id ? KeyOf(account.Provider, id) : null;

    /// Codex itself says that it works while it waits for an answer from here. In the order of the list. On any thread.
    public IReadOnlyList<Agent> WithAsked(IReadOnlyList<Agent> agents) => waiting is not { Count: > 0 } its ? agents
        : agents.Select(a => a.State != AgentState.Waiting && its.TryGetValue(a.Key, out var since) ? a with { State = AgentState.Waiting, Since = since, WaitingFor = Phrase.Of("a permission, in OmniGraft’s window"), Otherwise = a.State == AgentState.Idle ? AgentState.Idle : AgentState.Working } : a)
            .OrderBy(a => a.State).ThenByDescending(a => a.Since ?? DateTimeOffset.MinValue).ToList();

    /// Listens from now on if any account has it turned on. Reads the settings of each, so it is done on another thread.
    public async Task StartAsync(string? pipeName = null, string? sayPipeName = null)
    {
        ui ??= SynchronizationContext.Current;
        (name, sayName) = (pipeName ?? name, sayPipeName ?? sayName);
        if (name is null && sayName is null || isStopped || quit.IsCancellationRequested) return;
        var all = accounts();
        (on, var saysAnywhere, var holdsAnywhere) = await Task.Run(() => (all.Where(a => IsOn(a, HookKind.Ask)).Select(a => KeyOf(a)!).ToHashSet(StringComparer.OrdinalIgnoreCase), all.Any(a => IsOn(a, HookKind.Say)), all.Any(a => IsOn(a, HookKind.Hold))), quit);
        if (isStopped) return;
        if (sayName is not null && saysAnywhere) says ??= new(sayName, backend.HookProgram, SaysOfAsync);
        if (name is null || on.Count == 0 && !holdsAnywhere || pipe is not null) return;
        pipe = new(name, backend.HookProgram, HomeOfAsync, AskAsync);
        pipe.Arrived += (request, why) => OnUi(() => Note(request, why));
    }

    /// What is low in an account, in words, or null while there is enough or nobody knows. Asked on the UI thread.
    public Func<Account, string?> LowOf { get; init; } = _ => null;
    /// The last answer about helper agents in each session. Several often start at once, and nobody wants to be asked for each.
    private readonly Dictionary<string, (DateTimeOffset At, AskModel Model)> held = [];
    internal static readonly TimeSpan Counts = TimeSpan.FromMinutes(10);

    /// Whether a helper agent may start. Only a clear no holds it back.
    private async Task<HookAnswer> HoldAsync(Asked asked, Account account, CancellationToken gone)
    {
        var (request, key) = (asked.Request, new Agent(account, asked.Request.Session, default, null).Key);
        var found = new TaskCompletionSource<(AskModel? Model, Open? Its)>(TaskCreationOptions.RunContinuationsAsynchronously);
        OnUi(() =>
        {
            try
            {
                if (gone.IsCancellationRequested || LowOf(account) is not { } low) { found.SetResult((null, null)); return; }
                foreach (var old in held.Where(h => now() - h.Value.At >= Counts).Select(h => h.Key).ToList()) held.Remove(old);
                if (held.TryGetValue(key, out var last)) { found.SetResult((last.Model, null)); return; }
                // It would wait behind a question that can stay open for long, unseen until its time is over.
                if (open.Any(o => !o.Request.Holds)) { found.SetResult((null, null)); return; }
                var model = AskModel.OfHelper(request, () => HiddenNames.Name(account), low, asked.Until, now);
                var its = new Open(model, key, request, asked.Until);
                held[key] = (now(), model);
                open.Add(its);
                found.SetResult((model, its));
                Next();
            }
            // Whatever an agent thinks of, it isn't held up by that.
            catch (Exception e) when (e is not OutOfMemoryException) { found.TrySetResult((null, null)); }
        });
        var (shownTo, mine) = await found.Task;
        if (shownTo is null) return HookAnswer.None;
        // Of several, only the first has the window, and the others take its answer.
        if (mine is null) return await shownTo.Answered.WaitAsync(gone);
        using var end = gone.Register(shownTo.HandBack);
        var answer = await shownTo.Answered;
        OnUi(() =>
        {
            // Nobody decided anything, so the next helper is asked about again.
            if (answer.Do == HookDecision.None && held.TryGetValue(key, out var its) && its.Model == shownTo) held.Remove(key);
            if (open.Remove(mine)) Next();
        });
        return answer;
    }

    /// Our programs in its sessions have nothing to do any more.
    public Task EndSaysAsync(Account account) => says is { } its && HookFile.IdOf(account) is { } id ? Task.Run(() => its.EndAsync(id)) : Task.CompletedTask;

    /// Why each session of Claude Code can't be sent a message, "" for one that can, by its key. Those of accounts that don't have it turned on aren't in it.
    /// Reads settings, so it is done on another thread.
    public IReadOnlyDictionary<string, string> WhyNotSay(IReadOnlyList<Agent> agents) => says is not { } its ? new Dictionary<string, string>()
        : agents.Where(a => a.Home.Provider == Provider.Claude).GroupBy(a => a.Home).Where(g => IsOn(g.Key, HookKind.Say)).SelectMany(g => g)
            // In the Claude app and in scripts nothing of ours stays.
            .Where(a => !ClaudeMessage.IsElsewhere(a)).DistinctBy(a => a.Key)
            .ToDictionary(a => a.Key, a => ClaudeMessage.WhyNot(a, its.BypassOf(a), agents) ?? "");

    /// On another thread too.
    public Task<ClaudeMessage> SayAsync(Agent agent, string text) => says is not { } its || !IsOn(agent.Home, HookKind.Say) ? throw new GraftException(Phrase.Of("Messages to Claude Code are turned off for this account."))
        : ClaudeMessage.WhyNot(agent, its.BypassOf(agent), [agent]) is { } why ? throw new GraftException(why) : ClaudeMessage.SendAsync(agent, text, now(), its.SayAsync);

    /// Hands back what is open, so that the commands end and an update can replace them.
    public void Stop()
    {
        isStopped = true;
        pipe?.Dispose();
        says?.Dispose();
        (pipe, says) = (null, null);
    }

    /// The update didn't come.
    public Task StartAgainAsync() { isStopped = false; return StartAsync(); }

    public void Dispose() => Stop();

    private bool IsOn(Account account, HookKind kind) => HookFile.IdOf(account) is not null && backend.HookOf(account, kind) is { State: HookState.On };

    private static Account? Find(IEnumerable<Account> all, Provider app, string id) =>
        all.FirstOrDefault(a => a.Provider == app && id.Equals(HookFile.IdOf(a), StringComparison.OrdinalIgnoreCase));

    /// Codex goes on calling in sessions that were open when it was turned off.
    private async Task<string?> HomeOfAsync(HookRequest request) => Find(await AllAsync(), request.App, request.Home) is { } account && IsOn(account, request.Holds ? HookKind.Hold : HookKind.Ask) ? Path.GetDirectoryName(HookFile.FileOf(account)) : null;

    /// Settings that can't be read or were changed aren't turned off.
    private async Task<(string? Home, bool IsOff)> SaysOfAsync(string id)
    {
        if (Find(await AllAsync(), Provider.Claude, id) is not { } account) return (null, true);
        var state = backend.HookOf(account, HookKind.Say).State;
        return (state == HookState.On ? Path.GetDirectoryName(HookFile.FileOf(account)) : null, state == HookState.Off);
    }

    /// The list belongs to the UI thread.
    private Task<IReadOnlyList<Account>> AllAsync()
    {
        var all = new TaskCompletionSource<IReadOnlyList<Account>>(TaskCreationOptions.RunContinuationsAsynchronously);
        OnUi(() => { try { all.SetResult([.. accounts()]); } catch (Exception e) { all.SetException(e); } });
        return all.Task.WaitAsync(TimeSpan.FromSeconds(5), quit);
    }

    private void Note(HookRequest request, string problem)
    {
        if (request.Holds) return;
        last[KeyOf(request.App, request.Home)] = (now(), problem);
        Came?.Invoke();
    }

    private void OnUi(Action action) { if (ui is null) action(); else ui.Post(_ => action(), null); }

    internal async Task<HookAnswer> AskAsync(Asked asked, CancellationToken gone)
    {
        var request = asked.Request;
        var all = await AllAsync();
        if (Find(all, request.App, request.Home) is not { } account) return HookAnswer.None;
        if (request.Holds) return asked.IsOfApp && SharesFolder(account, all) ? HookAnswer.None : await HoldAsync(asked, account, gone);
        var isCodex = request.App == Provider.ChatGpt;
        // In the usual folder, the Claude app keeps the sessions of all its accounts together.
        var unclear = asked.IsOfApp && SharesFolder(account, all) ? Phrase.Of("of the Claude app, which doesn’t say which", "an account") : null;
        AskModel? model = null;
        var (agent, problem) = isCodex ? await OnScreenAsync(account, request, all, gone)
            : (new Agent(account, request.Session, AgentState.Waiting, now()) { Process = asked.Process, Folder = request.Folder }, "");
        try { model = AskModel.Of(request, () => unclear ?? HiddenNames.Name(account), agent?.Chat?.Title ?? "", asked.Until, now); }
        // Whatever an agent thinks of, Claude Code can still ask by itself.
        catch (Exception e) when (e is not OutOfMemoryException) { }
        if (problem.Length > 0) { }
        else if (model is null) problem = Phrase.Of("It couldn’t be shown here in full.");
        else if (IsWatched(agent!, all, gone)) problem = Phrase.Of("You were using its window.");
        if (model is null || agent is null || problem.Length > 0) { OnUi(() => Note(request, problem)); return HookAnswer.None; }

        var its = new Open(model, agent.Key, request, asked.Until);
        OnUi(() =>
        {
            Note(request, "");
            if (gone.IsCancellationRequested) return;
            open.Add(its);
            // Each of Codex waits by itself, and none can be answered there meanwhile.
            if (!isCodex && open.Where(o => o.Key == its.Key && !o.Request.Holds).ToList() is { Count: > 1 } several) foreach (var one in several) one.Model.IsOneOfSeveral();
            Next();
        });
        using var end = gone.Register(model.HandBack);
        using var done = CancellationTokenSource.CreateLinkedTokenSource(gone);
        if (asked.Until is { } last) _ = TooLateAsync(last - Least, done.Token);
        var closed = isCodex ? ClosedAsync(agent.Terminal, model, done.Token) : Task.FromResult(false);
        var answer = await model.Answered;
        done.Cancel();
        var isClosed = await closed;
        if (isClosed && answer.Do != HookDecision.None)
        {
            answer = HookAnswer.None;
            OnUi(() => model.Tell(Phrase.Of("The terminal of this session was closed, so this answer wasn’t used.")));
        }
        var isOver = gone.IsCancellationRequested || isClosed;
        OnUi(() =>
        {
            if (open.RemoveAll(o => o.Model == model) == 0) return;
            if (isOver && !isClosed && isCodex && model != shown) Note(request, TooLate);
            // One whose time ran out still waits, and nobody has seen to it. After an answer, what Codex asks is something else.
            if (isOver || model.CouldNotApprove) before.Remove(its.Key); else before[its.Key] = now() + (isCodex && answer.Do == HookDecision.None ? UntilCodexAsks : default);
            Next();
        });
        if (isCodex && answer.Do != HookDecision.None) _ = TellAsync();
        return answer;

        // One that waits behind another is let go in time, so that Codex can ask by itself.
        async Task TooLateAsync(DateTimeOffset at, CancellationToken done)
        {
            while (at - now() is var left && left >= TimeSpan.Zero && !done.IsCancellationRequested) await Task.Delay(left + TimeSpan.FromMilliseconds(100), done).ContinueWith(_ => { }, TaskScheduler.Default);
            if (!done.IsCancellationRequested) OnUi(() => { if (model != shown && open.Contains(its)) Next(); });
        }
        async Task TellAsync() { var outcome = await asked.Outcome; OnUi(() => model.Tell(outcome)); }
    }

    private static bool SharesFolder(Account account, IReadOnlyList<Account> all) => account.IsDefault && all.Count(a => a is { Provider: Provider.Claude, LimitsOnly: false }) > 1;

    /// The server of Codex goes on without the terminal, and an answer would do something in a session that nobody sees any more.
    private async Task<bool> ClosedAsync(int terminal, AskModel model, CancellationToken done)
    {
        bool IsOpen()
        {
            try { return backend.CodexProcesses().Contains(terminal); }
            // What can't be told for a moment closes no window.
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { return true; }
        }
        while (IsOpen())
        {
            // Looked at once more after the answer.
            if (done.IsCancellationRequested) return false;
            await Task.Delay(Between, done).ContinueWith(_ => { }, TaskScheduler.Default);
        }
        model.HandBack();
        return true;
    }

    private static string TooLate => Phrase.Of("There was too little time left when its turn came.");

    /// Goes on to the first one, and lets go of those that nobody could answer in time any more.
    private void Next()
    {
        foreach (var late in open.Where(o => o.Until is { } until && o.Model != shown && until - now() < Least).ToList())
        {
            open.Remove(late);
            Note(late.Request, TooLate);
            late.Model.HandBack();
        }
        shown = Current;
        waiting = open.Where(o => o.Request is { App: Provider.ChatGpt, Holds: false }).GroupBy(o => o.Key).ToDictionary(g => g.Key, g => g.Min(o => o.Model.Began));
        Changed?.Invoke();
    }

    /// Only a session that a terminal shows. In the ChatGPT app or in a server without a window, nobody would know what it is about.
    private async Task<(Agent? Agent, string Problem)> OnScreenAsync(Account account, HookRequest request, IReadOnlyList<Account> all, CancellationToken gone)
    {
        if (!readsSessions()) return (null, Phrase.Of("“Show conversations” is turned off in Settings."));
        var key = new Agent(account, request.Session, default, null).Key;
        try
        {
            // One that has just begun is listed only after a moment, and a new name in a title is known only at the second look.
            var seen = 0;
            for (var until = DateTime.UtcNow + UntilListed; ; await Task.Delay(Between, gone))
            {
                var found = backend.Agents(all, gone).FirstOrDefault(a => a.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
                if (found is { IsOnScreen: true, IsSure: true }) return (found with { Process = 0 }, "");
                if (found is not null && ++seen > 1 || DateTime.UtcNow >= until) return (null, Phrase.Of("It isn’t known that a terminal shows this session."));
            }
        }
        // No session is read while OmniGraft erases its data.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception || e is OperationCanceledException && !gone.IsCancellationRequested) { return (null, Phrase.Of("The open sessions couldn’t be read.")); }
    }

    /// The person is there and can answer. Not when the window has several sessions, because nothing says which of them is on screen.
    private bool IsWatched(Agent agent, IReadOnlyList<Account> all, CancellationToken cancel)
    {
        try
        {
            var (front, isUsed) = backend.Front();
            return isUsed && front != 0 && backend.WindowOf(agent) == front
                && (!readsSessions() || !backend.Agents(all, cancel).Any(a => a.Key != agent.Key && backend.WindowOf(a) == front));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception || e is OperationCanceledException && !cancel.IsCancellationRequested) { return false; }
    }
}
