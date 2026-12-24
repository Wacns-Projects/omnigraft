using System.IO;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>What goes through the entries a person turned on for an account of Claude Code: its questions, which are shown one after the other, and
/// the person's messages to its sessions. Used from the UI thread, and asked from others.</summary>
internal sealed class Asks(IBackend backend, Func<IReadOnlyList<Account>> accounts, Func<bool> readsSessions, Func<DateTimeOffset> now, CancellationToken quit) : IDisposable
{
    /// Known only when listening begins, because this is made before the app has one.
    private SynchronizationContext? ui;
    private volatile bool isStopped;
    private readonly List<(AskModel Model, string Key)> open = [];
    private readonly Dictionary<string, (DateTimeOffset At, string Problem)> last = new(StringComparer.OrdinalIgnoreCase);
    /// The accounts that have it turned on, and when the person last dealt with a question of each session.
    private HashSet<string> on = [];
    private readonly Dictionary<string, DateTimeOffset> before = [];
    private AskPipe? pipe;
    private SayPipe? says;
    private string? name, sayName;

    /// The one to answer now, or null.
    public AskModel? Current => open.Count > 0 ? open[0].Model : null;
    public int Others => Math.Max(open.Count - 1, 0);
    public event Action? Changed;
    /// Another one came for an account, or it couldn't be shown.
    public event Action? Came;

    /// A session whose question is on screen here needs no notification too.
    public bool IsAsking(Agent agent) => open.Any(o => o.Key == agent.Key) || before.TryGetValue(agent.Key, out var ended) && (agent.Since is { } since ? since <= ended : (now() - ended).Duration() < TimeSpan.FromSeconds(5));
    /// Its question can still be on the way, because the command needs a moment.
    public bool MayAsk(Agent agent) => pipe is not null && HookFile.IdOf(agent.Home) is { } id && on.Contains(id);
    public bool IsBlocked => pipe is { IsTaken: true };
    public (DateTimeOffset At, string Problem)? LastOf(Account account) => HookFile.IdOf(account) is { } id && last.TryGetValue(id, out var its) ? its : null;

    /// Listens from now on if any account has it turned on. Reads the settings of each, so it is done on another thread.
    public async Task StartAsync(string? pipeName = null, string? sayPipeName = null)
    {
        ui ??= SynchronizationContext.Current;
        (name, sayName) = (pipeName ?? name, sayPipeName ?? sayName);
        if (name is null && sayName is null || isStopped || quit.IsCancellationRequested) return;
        var all = accounts();
        (on, var saysAnywhere) = await Task.Run(() => (all.Where(a => IsOn(a, HookKind.Ask)).Select(a => HookFile.IdOf(a)!).ToHashSet(StringComparer.OrdinalIgnoreCase), all.Any(a => IsOn(a, HookKind.Say))), quit);
        if (isStopped) return;
        if (sayName is not null && saysAnywhere) says ??= new(sayName, backend.HookProgram, SaysOfAsync);
        if (name is null || on.Count == 0 || pipe is not null) return;
        pipe = new(name, backend.HookProgram, id => HomeOfAsync(id, HookKind.Ask), AskAsync);
        pipe.Arrived += (home, why) => OnUi(() => Note(home, why));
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
    public Task<ClaudeMessage> SayAsync(Agent agent, string text) => says is not { } its || !IsOn(agent.Home, HookKind.Say) ? throw new GraftException("Messages to Claude Code are turned off for this account.")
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

    private static Account? Find(IEnumerable<Account> all, string id) =>
        all.FirstOrDefault(a => id.Equals(HookFile.IdOf(a), StringComparison.OrdinalIgnoreCase));

    private async Task<string?> HomeOfAsync(string id, HookKind kind) => Find(await AllAsync(), id) is { } account && IsOn(account, kind) ? Path.GetDirectoryName(HookFile.FileOf(account)) : null;

    /// Settings that can't be read or were changed aren't turned off.
    private async Task<(string? Home, bool IsOff)> SaysOfAsync(string id)
    {
        if (Find(await AllAsync(), id) is not { } account) return (null, true);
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

    private void Note(string home, string problem)
    {
        last[home] = (now(), problem);
        Came?.Invoke();
    }

    private void OnUi(Action action) { if (ui is null) action(); else ui.Post(_ => action(), null); }

    internal async Task<HookAnswer> AskAsync(Asked asked, CancellationToken gone)
    {
        var request = asked.Request;
        var all = await AllAsync();
        if (Find(all, request.Home) is not { } account) return HookAnswer.None;
        // In the usual folder, the Claude app keeps the sessions of all its accounts together.
        var who = asked.IsOfApp && account.IsDefault && all.Count(a => a is { Provider: Provider.Claude, LimitsOnly: false }) > 1 ? "of the Claude app, which doesn’t say which" : account.IsDefault ? "Default" : account.Name;
        AskModel? model = null;
        var problem = "";
        try { model = AskModel.Of(request, who); }
        // Whatever an agent thinks of, Claude Code can still ask by itself.
        catch (Exception e) when (e is not OutOfMemoryException) { }
        var agent = new Agent(account, request.Session, AgentState.Waiting, now()) { Process = asked.Process, Folder = request.Folder };
        if (model is null) problem = "It couldn’t be shown here in full.";
        else if (IsWatched(agent, all, gone)) problem = "You were using its window.";
        if (model is null || problem.Length > 0) { OnUi(() => Note(request.Home, problem)); return HookAnswer.None; }

        var its = (model, agent.Key);
        OnUi(() =>
        {
            Note(request.Home, "");
            if (gone.IsCancellationRequested) return;
            open.Add(its);
            if (open.Where(o => o.Key == its.Key).ToList() is { Count: > 1 } several) foreach (var one in several) one.Model.IsOneOfSeveral();
            Changed?.Invoke();
        });
        using var end = gone.Register(model.HandBack);
        var answer = await model.Answered;
        var isOver = gone.IsCancellationRequested;
        OnUi(() =>
        {
            if (!open.Remove(its)) return;
            // One whose time ran out still waits, and nobody has seen to it.
            if (isOver || model.CouldNotApprove) before.Remove(its.Key); else before[its.Key] = now();
            Changed?.Invoke();
        });
        return answer;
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
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception) { return false; }
    }
}
