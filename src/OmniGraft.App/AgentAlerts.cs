using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>What the person wants to know of the sessions while the Agents window is closed.</summary>
internal readonly record struct AgentWishes(bool Waits, bool Done, bool Badges, bool Name);

/// <summary>Watches the open sessions: tells when one begins to wait or finishes, marks its taskbar button, and knows which conversation is on
/// screen. It says nothing about one whose window is being looked at. Nothing is read while none of it is wanted. Used from the UI thread only.</summary>
internal sealed class AgentAlerts(IBackend backend, Func<IReadOnlyList<Account>> accounts, Func<AgentWishes> wanted, CancellationToken quit)
{
    /// The states at the last look. Null before the first one, which only says how things are.
    private Dictionary<string, AgentState>? known;
    /// Those that finished and weren't looked at since.
    private readonly HashSet<string> unseen = [];
    /// Finding a window takes a moment, and a session stays in its own. 0 when none was found. One of Codex is told only from all the processes of Codex, so those are in the key.
    private readonly Dictionary<(string Key, string Processes), (nint Window, int Look)> windows = [];
    private readonly Dictionary<nint, AgentState> marked = [];
    private const int LooksUntilFoundAgain = 75;
    private int looks;
    private bool looking;

    /// A title, a text and the sessions it is about.
    public event Action<string, string, IReadOnlyList<Agent>>? Told;
    /// The title of the conversation in the window in front, or "". When a window has several, it is the one used last.
    public string OnScreen { get; private set; } = "";
    public event Action? OnScreenChanged;

    public async Task LookAsync()
    {
        if (looking || quit.IsCancellationRequested) return;
        if (wanted() == default) { known = null; unseen.Clear(); windows.Clear(); Mark([]); Name(""); return; }
        looking = true;
        try
        {
            var (all, wishes) = (accounts(), wanted());
            var look = await Task.Run(() => Look(all, wishes), quit);
            // Turned off meanwhile.
            wishes = wanted();
            if (quit.IsCancellationRequested) return;
            if (wishes.Badges) Mark(look.Marks); else Mark([]);
            if (!wishes.Name) Name(""); else if (look.Name is { } name) Name(name);
            Tell(look.News.Where(a => a.State == AgentState.Waiting ? wishes.Waits : wishes.Done).ToList());
        }
        catch (OperationCanceledException) { }
        // The next look can go well, and finds what this one missed.
        catch (Exception e) when (e is not OutOfMemoryException) { }
        finally { looking = false; }
    }

    /// Name is null when nothing can be said, such as while OmniGraft itself is in front.
    private (List<Agent> News, Dictionary<nint, AgentState> Marks, string? Name) Look(IReadOnlyList<Account> all, AgentWishes wishes)
    {
        // Its turn is over when only a command in the background still runs.
        var agents = backend.Agents(all, quit).Select(a => a.IsBackground ? a with { State = AgentState.Idle } : a).ToList();
        var (front, isUsed) = backend.Front();
        looks++;
        string? codex = null;
        nint WindowOf(Agent agent)
        {
            var key = (agent.Key, agent.Process > 0 ? $"{agent.Process}" : codex ??= string.Join(' ', backend.CodexProcesses()));
            if (windows.TryGetValue(key, out var its) && looks - its.Look < LooksUntilFoundAgain) return its.Window;
            var window = backend.WindowOf(agent) ?? 0;
            windows[key] = (window, looks);
            return window;
        }
        bool IsWatched(Agent agent) => isUsed && front != 0 && WindowOf(agent) == front;

        var news = known is null ? [] : agents.Where(a => IsNews(a, known.TryGetValue(a.Key, out var was) ? was : null)).ToList();
        known = agents.ToDictionary(a => a.Key, a => a.State);
        news.RemoveAll(IsWatched);
        foreach (var gone in windows.Where(w => !known.ContainsKey(w.Key.Key) || looks - w.Value.Look >= LooksUntilFoundAgain).Select(w => w.Key).ToList()) windows.Remove(gone);

        unseen.UnionWith(news.Where(a => a.State == AgentState.Idle).Select(a => a.Key));
        unseen.RemoveWhere(k => !known.TryGetValue(k, out var state) || state != AgentState.Idle);
        var marks = new Dictionary<nint, AgentState>();
        if (wishes.Badges)
            foreach (var agent in agents.Where(a => a.State == AgentState.Waiting || unseen.Contains(a.Key)))
                if (IsWatched(agent)) unseen.Remove(agent.Key);
                // Those that wait come first, and matter more.
                else if (WindowOf(agent) is not 0 and var window) marks.TryAdd(window, agent.State);

        var name = !wishes.Name || front == 0 ? null : agents.Where(a => WindowOf(a) == front).MaxBy(a => a.Written ?? a.Since) is { } shown ? NameOf(shown) : "";
        return (news, marks, name);
    }

    private void Tell(List<Agent> news)
    {
        if (news.Count == 1) Told?.Invoke($"{Providers.Label(news[0].Home.Provider)} {(news[0].State == AgentState.Waiting ? "waits for you" : "has finished")}", NameOf(news[0]) + (news[0].WaitingFor.Length > 0 ? $": {news[0].WaitingFor}" : ""), news);
        else if (news.Count > 1) Told?.Invoke($"{news.Count} agents wait for you or have finished", string.Join("\n", news.Take(3).Select(NameOf)), news);
    }

    private void Mark(Dictionary<nint, AgentState> wished)
    {
        foreach (var window in marked.Keys.Where(w => !wished.ContainsKey(w)).ToList()) { backend.Mark(window, null); marked.Remove(window); }
        foreach (var (window, state) in wished.Where(w => !marked.TryGetValue(w.Key, out var was) || was != w.Value)) { backend.Mark(window, state); marked[window] = state; }
    }

    private void Name(string name)
    {
        if (name == OnScreen) return;
        OnScreen = name;
        OnScreenChanged?.Invoke();
    }

    /// Takes the marks away, because nobody would after OmniGraft ends.
    public void Close() => Mark([]);

    /// One that was asked something and answered between two looks was idle before and after, and is too short to tell about.
    private static bool IsNews(Agent agent, AgentState? was) => agent.State switch
    {
        AgentState.Waiting => was != AgentState.Waiting, AgentState.Idle => was is AgentState.Working or AgentState.Waiting, _ => false,
    };

    private static string NameOf(Agent agent) => agent.Chat?.Title is { Length: > 0 } title ? ChatModel.OneLine(title, 80) : ChatsModel.NameOf(agent.Folder) is { Length: > 0 } folder ? folder : "A session without a title";
}
