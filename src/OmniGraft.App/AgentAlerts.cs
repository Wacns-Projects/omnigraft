using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>What the person wants to know of the sessions while the Agents page is not open.</summary>
internal readonly record struct AgentWishes(bool Waits, bool Done, bool Badges, bool Name, GuardRules? Guard = null);

/// <summary>Watches the open sessions: tells when one begins to wait or finishes, marks its taskbar button, and knows which conversation is on
/// screen. It says nothing about a state that changes in a window that is being used, when that window has no other session. While none of it is wanted, it only counts those that wait for the menu, as long as that is on screen. Used from the UI thread only.</summary>
internal sealed class AgentAlerts(IBackend backend, Func<IReadOnlyList<Account>> accounts, Func<AgentWishes> wanted, CancellationToken quit)
{
    /// The states at the last look. Null before the first one, which only says how things are.
    private Dictionary<string, Agent>? known;
    /// Those that finished and weren't looked at since.
    private readonly HashSet<string> unseen = [];
    /// Their keys, which name no conversation.
    public IReadOnlyList<string> Unseen => [.. unseen];
    /// Those of before a restart, until the first look that knows the accounts.
    public IReadOnlyList<string> UnseenBefore { get; init => field = unseenBefore = value; } = [];
    private IReadOnlyList<string> unseenBefore = [];
    /// Finding a window takes a moment, and a session stays in its own. 0 when none was found. One of Codex is told only from all the processes of Codex, so those are in the key.
    private readonly Dictionary<(string Key, string Processes), (nint Window, DateTimeOffset Found)> windows = [];
    private readonly Dictionary<nint, AgentState> marked = [];
    /// One whose question is shown in a window of ours needs no notification about it.
    public Func<Agent, bool> IsAsking { get; init; } = _ => false;
    /// It can still be on the way, because the command that brings it needs a moment.
    public Func<Agent, bool> MayAsk { get; init; } = _ => false;
    /// Those of a muted app are told apart from the others.
    public Func<Agent, bool> IsMuted { get; init; } = _ => false;
    /// What is held back now is told apart for each app, as one of them can be muted before it is shown.
    public Func<bool> IsQuiet { get; init; } = () => false;
    /// The sessions as the person sees them, with what is asked in a window of ours. Called on another thread.
    public Func<IReadOnlyList<Agent>, IReadOnlyList<Agent>> WithAsked { get; init; } = agents => agents;
    public TimeSpan Moment { get; init; } = TimeSpan.FromSeconds(2.5);
    /// Some looks come right after another, so their number says nothing about the time.
    private static readonly TimeSpan UntilFoundAgain = TimeSpan.FromMinutes(5);
    public Func<DateTimeOffset> Now { get; init; } = () => DateTimeOffset.UtcNow;
    private bool looking, again;
    /// Those that wait and may be seen to in a window of ours, with when to tell of them otherwise.
    private readonly Dictionary<string, (Agent Agent, long Due)> held = [];

    /// The last warning about each session, by its key. It stays until the session ends.
    private readonly Dictionary<string, string> warnings = [];
    public string WarningOf(string key) => warnings.GetValueOrDefault(key) ?? "";

    /// A title, a text and the sessions it is about.
    public event Action<string, string, IReadOnlyList<Agent>>? Told;
    /// Writes the text of the last one, with the names of accounts as they are by then.
    public Func<string>? Words { get; private set; }
    private void Tell(string title, Func<string> text, IReadOnlyList<Agent> agents) { Words = text; Told?.Invoke(title, text(), agents); }
    /// The title of the conversation in the window in front, or "". When a window has several, it is the one used last.
    public string OnScreen { get; private set; } = "";
    public event Action? OnScreenChanged;
    /// The window in front and the account of the session in it, by the last look that was to name the conversation.
    public (nint Window, Account Home)? InFront { get; private set; }
    /// How many wait for the person, by the last look.
    public int Waiting { get; private set; }
    public event Action? WaitingChanged;
    /// The menu that shows their number can be seen, and may show it.
    public Func<bool> IsShown { get; set; } = () => false;
    /// Only a number needs no hurry.
    internal TimeSpan CountsEvery { get; init; } = TimeSpan.FromSeconds(10);
    private long nextCount;
    private bool isOnPage;
    /// The page of the sessions looks for itself, and more often. Null when it was left.
    public void SeenOnPage(int? count)
    {
        isOnPage = count is not null;
        if (count is { } its && wanted() == default) Waits(its);
    }
    /// The menu came on screen or went away.
    public Task ShownChanged()
    {
        nextCount = 0;
        return wanted() == default ? LookAsync() : Task.CompletedTask;
    }
    private void Waits(int count) { if (count != Waiting) { Waiting = count; WaitingChanged?.Invoke(); } }

    public async Task LookAsync()
    {
        if (quit.IsCancellationRequested) return;
        // What changed after that look began may not be in it.
        if (looking) { again = true; return; }
        do { again = false; await LookOnceAsync(); } while (again && !quit.IsCancellationRequested);
    }

    private async Task LookOnceAsync()
    {
        if (wanted() == default) { known = null; held.Clear(); unseen.Clear(); windows.Clear(); warnings.Clear(); backend.Check([], null, quit); Mark([]); InFront = null; Name(""); await CountAsync(); return; }
        looking = true;
        try
        {
            var (all, wishes) = (accounts(), wanted());
            var look = await Task.Run(() => Look(all, wishes), quit);
            // Turned off meanwhile.
            wishes = wanted();
            if (quit.IsCancellationRequested) return;
            // Here and not in the look itself, which is on another thread than the menu.
            Waits(known is null || wishes == default && !IsShown() ? 0 : known.Values.Count(a => a.State == AgentState.Waiting));
            if (wishes.Badges) Mark(look.Marks); else Mark([]);
            if (!wishes.Name) Name(""); else if (look.Name is { } name) { InFront = look.InFront; Name(name); }
            if (!wishes.Name) InFront = null;
            foreach (var gone in warnings.Keys.Where(k => known?.ContainsKey(k) != true).ToList()) warnings.Remove(gone);
            var warned = new List<Agent>();
            foreach (var its in look.Warnings.GroupBy(w => w.Agent.Key))
            {
                var agent = its.First().Agent;
                warnings[its.Key] = string.Join("; ", its.Select(w => w.Text));
                warned.Add(agent);
            }
            var news = look.News.Where(a => a.State == AgentState.Waiting ? wishes.Waits : wishes.Done).ToList();
            var later = news.Where(a => a.State == AgentState.Waiting && (MayAsk(a) || IsAsking(a))).ToList();
            foreach (var agent in later) held[agent.Key] = (agent, Environment.TickCount64 + (long)Moment.TotalMilliseconds);
            Tell([.. news.Except(later), .. Due()], warned);
            if (later.Count > 0) _ = TellLaterAsync();
        }
        catch (OperationCanceledException) { }
        // The next look can go well, and finds what this one missed.
        catch (Exception e) when (e is not OutOfMemoryException) { }
        finally { looking = false; }
    }

    private async Task CountAsync()
    {
        if (!IsShown()) { Waits(0); return; }
        if (isOnPage || Environment.TickCount64 < nextCount) return;
        looking = true;
        try
        {
            var all = accounts();
            // They are still being looked up while the app starts.
            if (all.Count > 0) nextCount = Environment.TickCount64 + (long)CountsEvery.TotalMilliseconds;
            var count = await Task.Run(() => WithAsked(backend.Agents(all, quit)).Count(a => a is { State: AgentState.Waiting, IsBackground: false }), quit);
            if (!quit.IsCancellationRequested && wanted() == default && !isOnPage) Waits(IsShown() ? count : 0);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is not OutOfMemoryException) { }
        finally { looking = false; }
    }

    private async Task TellLaterAsync()
    {
        try { await Task.Delay(Moment + TimeSpan.FromMilliseconds(50), quit); }
        catch (OperationCanceledException) { return; }
        Tell(Due(), []);
    }

    /// Those that still wait although no window of ours shows them, or does so no more. One that the person dealt with there stays held until its wait is over.
    private List<Agent> Due()
    {
        foreach (var (key, its) in held.ToList()) if (!wanted().Waits || known?.GetValueOrDefault(key) is not { State: AgentState.Waiting } now || now.Since != its.Agent.Since) held.Remove(key);
        var due = held.Values.Where(h => h.Due <= Environment.TickCount64 && !IsAsking(h.Agent)).Select(h => h.Agent).ToList();
        foreach (var agent in due) held.Remove(agent.Key);
        return due;
    }

    /// Name is null when nothing can be said, such as while OmniGraft itself is in front.
    private (List<Agent> News, Dictionary<nint, AgentState> Marks, string? Name, (nint Window, Account Home)? InFront, IReadOnlyList<AgentWarning> Warnings) Look(IReadOnlyList<Account> all, AgentWishes wishes)
    {
        // Its turn is over when only a command in the background still runs.
        var agents = WithAsked(backend.Agents(all, quit)).Select(a => a.IsBackground ? a with { State = AgentState.Idle } : a).ToList();
        var (front, isUsed) = backend.Front();
        var now = Now();
        string? codex = null;
        nint WindowOf(Agent agent)
        {
            var key = (agent.Key, agent.Process > 0 ? $"{agent.Process}" : agent.Terminal > 0 ? $"in:{agent.Terminal}" : agent.Home.Provider != Provider.ChatGpt ? "" : codex ??= string.Join(' ', backend.CodexProcesses()));
            if (windows.TryGetValue(key, out var its) && (now - its.Found).Duration() < UntilFoundAgain) return its.Window;
            var window = backend.WindowOf(agent) ?? 0;
            windows[key] = (window, now);
            return window;
        }
        bool IsInUse(Agent agent) => isUsed && front != 0 && WindowOf(agent) == front;
        // Nothing says which of several is on screen, and missing one matters more than hearing of the one that is.
        bool IsWatched(Agent agent) => IsInUse(agent) && !agents.Any(a => a.Key != agent.Key && WindowOf(a) == front);

        var news = known is null ? [] : agents.Where(a => IsNews(a, known.TryGetValue(a.Key, out var was) ? was : null)).ToList();
        var states = agents.ToDictionary(a => a.Key);
        news.RemoveAll(IsWatched);
        foreach (var gone in windows.Where(w => !states.ContainsKey(w.Key.Key) || (now - w.Value.Found).Duration() >= UntilFoundAgain).Select(w => w.Key).ToList()) windows.Remove(gone);

        unseen.UnionWith(news.Where(a => a.State == AgentState.Idle).Select(a => a.Key));
        if (all.Count > 0) { unseen.UnionWith(unseenBefore); unseenBefore = []; }
        unseen.RemoveWhere(k => !states.TryGetValue(k, out var its) || its.State != AgentState.Idle);
        var marks = new Dictionary<nint, AgentState>();
        if (wishes.Badges)
            foreach (var agent in agents.Where(a => a.State == AgentState.Waiting || unseen.Contains(a.Key)))
                if (IsInUse(agent)) unseen.Remove(agent.Key);
                // Those that wait come first, and matter more.
                else if (WindowOf(agent) is not 0 and var window) marks.TryAdd(window, agent.State);

        var shown = !wishes.Name || front == 0 ? null : agents.Where(a => WindowOf(a) == front).MaxBy(a => a.Written ?? a.Since);
        var name = !wishes.Name || front == 0 ? null : shown is null ? "" : NameOf(shown);
        IReadOnlyList<AgentWarning> found = [];
        try { found = backend.Check(agents, wishes.Guard, quit); }
        // The states are still good.
        catch (Exception e) when (e is not (OperationCanceledException or OutOfMemoryException)) { }
        // Only now, so that a look that fails leaves its news to the next one.
        known = states;
        return (news, marks, name, shown is null ? null : (front, shown.Home), found);
    }

    private void Tell(List<Agent> news, List<Agent> warned)
    {
        var isQuiet = IsQuiet();
        foreach (var its in warned.Concat(news).ToLookup(a => (IsMuted(a), isQuiet ? a.Home.Provider : (Provider?)null)).OrderByDescending(g => g.Key.Item1))
            TellTogether(news.Where(its.Contains).ToList(), warned.Where(its.Contains).ToList());
    }

    /// All of one look together, because a click on a notification can only mean the last one. The title is saved in the list of past notifications, so it never has anything of a conversation in it.
    private void TellTogether(List<Agent> news, List<Agent> warned)
    {
        if (warned.Count > 0)
        {
            var others = news.Where(n => warned.All(w => w.Key != n.Key)).ToList();
            var why = warned.ToDictionary(a => a.Key, a => warnings[a.Key]);
            Tell(warned.Count + others.Count == 1 ? Phrase.Of($"Have a look at {Providers.Label(warned[0].Home.Provider)}") : Phrase.Count(warned.Count + others.Count, $"Have a look at 1 agent", $"Have a look at {Numbers.Count(warned.Count + others.Count):count} agents"),
                () => string.Join("\n", warned.Select(a => $"{NameOf(a)}: {why[a.Key]}").Concat(others.Select(a => a.State == AgentState.Waiting ? Phrase.Of($"{NameOf(a)}: waits for you") : Phrase.Of($"{NameOf(a)}: has finished"))).Take(3)), [.. warned, .. others]);
        }
        else if (news.Count == 1) Tell(news[0].State == AgentState.Waiting ? Phrase.Of($"{Providers.Label(news[0].Home.Provider)} waits for you") : Phrase.Of($"{Providers.Label(news[0].Home.Provider)} has finished"), () => NameOf(news[0]) + (news[0].WaitingFor.Length > 0 ? $": {news[0].WaitingFor}" : ""), news);
        else if (news.Count > 1) Tell(Phrase.Count(news.Count, $"1 agent waits for you or has finished", $"{Numbers.Count(news.Count):count} agents wait for you or have finished"), () => string.Join("\n", news.Take(3).Select(NameOf)), news);
    }

    private void Mark(Dictionary<nint, AgentState> wished)
    {
        foreach (var window in marked.Keys.Where(w => !wished.ContainsKey(w)).ToList()) { backend.Mark(window, null); marked.Remove(window); }
        foreach (var (window, state) in wished.Where(w => !marked.TryGetValue(w.Key, out var was) || was != w.Value)) if (backend.Mark(window, state)) marked[window] = state; else marked.Remove(window);
    }

    private void Name(string name)
    {
        if (name == OnScreen) return;
        OnScreen = name;
        OnScreenChanged?.Invoke();
    }

    /// Explorer began again, and its buttons have no marks any more.
    public void MarkAgain() => marked.Clear();

    /// Takes the marks away, because nobody would after OmniGraft ends.
    public void Close() => Mark([]);

    /// One that was asked something and answered between two looks was idle before and after, and is too short to tell about.
    private static bool IsNews(Agent agent, Agent? was) => agent.State switch
    {
        // It can be answered and ask the next thing between two looks.
        // For Codex the words only say how sure that is.
        AgentState.Waiting => was?.State != AgentState.Waiting || agent.Home.Provider != Provider.ChatGpt && was.WaitingFor != agent.WaitingFor || was.Since < agent.Since,
        // A turn that was silent for long counts as unknown, and can still end.
        // One of Codex can have ended before, and waited only for a helper.
        AgentState.Idle => was is { State: not AgentState.Idle, Otherwise: not AgentState.Idle }, _ => false,
    };

    private static string NameOf(Agent agent) => agent.Chat?.Title is { Length: > 0 } title ? ChatModel.OneLine(HiddenNames.Own(title), 80) : ChatsModel.NameOf(agent.Folder) is { Length: > 0 } folder ? folder : Phrase.Of("A session without a title");
}
