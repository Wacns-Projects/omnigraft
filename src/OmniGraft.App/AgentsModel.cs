using System.Collections.ObjectModel;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A session that is open now.</summary>
internal sealed class AgentRow(Agent agent) : Observable
{
    private string shown = "";

    public Agent Agent { get; private set; } = agent;
    public string Title { get; private set; } = "";
    /// How long it has been so, such as "12 min".
    public string Time { get; private set; } = "";
    public string Detail { get; private set; } = "";
    /// Over the first one of a state, otherwise "".
    public string Heading { get; private set; } = "";
    /// Its last steps, the newest last.
    public IReadOnlyList<string> Steps { get; private set; } = [];
    public string Last => Steps.Count > 0 ? Steps[^1] : "";
    public string Spoken => string.Join(", ", new[] { Title, AgentsModel.NameOf(Agent.State), Time, Detail.Replace(" · ", ", ").Replace(":", ""), WarningText, Last }.Where(p => p.Length > 0));
    public override string ToString() => Spoken;

    /// What it did that the person wanted to be warned of.
    public string Warning { get; private set; } = "";
    public string WarningText => Warning.Length > 0 ? $"Have a look: {Warning}." : "";

    public void Show(Agent agent, bool isFirst, DateTimeOffset now, string warning)
    {
        (Agent, Warning) = (agent, warning);
        Title = agent.Chat?.Title is { Length: > 0 } title ? title : "Without a title";
        Time = agent.Since is { } since ? AgentsModel.LongOf(now - since) : "";
        Detail = string.Join(" · ", new[] { ChatsModel.TitleOf(agent.Home), ChatsModel.NameOf(agent.Chat?.Project ?? agent.Folder), agent.WaitingFor.Length > 0 ? $"waiting for: {agent.WaitingFor}" : agent.IsBackground ? "only a command in the background" : "" }.Where(p => p.Length > 0));
        Heading = isFirst ? AgentsModel.NameOf(agent.State) : "";
        Steps = agent.Steps;
        var next = string.Join("\n", [Title, $"{agent.State}", Time, Detail, Heading, Warning, .. Steps]);
        if (next == shown) return;
        shown = next;
        Changed("");
    }
}

/// <summary>The sessions that are open now. It looks again every moment while its window is open, and saves nothing. Used from the UI thread only.</summary>
internal sealed class AgentsModel(IBackend backend, Func<IReadOnlyList<Account>> accounts, Func<DateTimeOffset> now, CancellationToken quit) : Observable
{
    private readonly CancellationTokenSource closed = CancellationTokenSource.CreateLinkedTokenSource(quit);
    private bool looking, looked;
    private string counts = "";

    public Func<string, string> WarningOf { get; init; } = _ => "";
    /// Belongs to the app, because it goes on when this window is closed.
    public Awake? Awake { get; init; }
    public ObservableCollection<AgentRow> Rows { get; } = [];
    public AgentRow? Selected { get; set { Set(ref field, value); Changed(nameof(CanOpen)); Changed(nameof(CanStop)); Changed(nameof(HasSelected)); } }
    public bool HasSelected => Selected is not null;
    /// A program of Codex can have several sessions, so ending it could end more than the chosen one.
    public bool CanStop => Selected?.Agent is { Process: > 0, Started: not null };
    public bool CanOpen => Selected?.Agent.Chat is not null;
    /// How many are in each state. What went wrong stays until the next thing is tried.
    public string Status { get; private set => Set(ref field, value); } = "Looking…";
    public string Problem { get; private set => Set(ref field, value); } = "";
    public string EmptyText => looked && Rows.Count == 0 ? "No session of Claude Code or Codex is open. Those you start show here by themselves." : "";
    /// Raised when the number in a state changed, but not for the first look.
    public event Action? Told;
    /// Before and after the rows change, which takes the keyboard away from one that moves.
    public event Action? Changing, HasChanged;

    public async Task LookAsync()
    {
        if (looking || closed.IsCancellationRequested) return;
        looking = true;
        try
        {
            var all = accounts();
            var found = await Task.Run(() => backend.Agents(all, closed.Token), closed.Token);
            if (!closed.IsCancellationRequested) Show(found);
        }
        catch (OperationCanceledException) { }
        // The next look can go well.
        catch (Exception e) { Status = App.Problem.Describe(e, "The sessions couldn’t be read."); }
        finally { looking = false; }
    }

    private void Show(IReadOnlyList<Agent> agents)
    {
        Changing?.Invoke();
        var chosen = Selected;
        for (var i = Rows.Count - 1; i >= 0; i--) if (agents.All(a => a.Key != Rows[i].Agent.Key)) Rows.RemoveAt(i);
        for (var i = 0; i < agents.Count; i++)
        {
            var at = i;
            while (at < Rows.Count && Rows[at].Agent.Key != agents[i].Key) at++;
            if (at == Rows.Count) Rows.Insert(i, new(agents[i]));
            else if (at != i) Rows.Move(at, i);
            Rows[i].Show(agents[i], i == 0 || agents[i - 1].State != agents[i].State, now(), WarningOf(agents[i].Key));
        }
        Selected = chosen is not null && Rows.Contains(chosen) ? chosen : Rows.FirstOrDefault();
        Changed(nameof(CanOpen));
        HasChanged?.Invoke();

        var before = counts;
        counts = string.Join(", ", agents.GroupBy(a => a.State).Select(g => (g.Key, g.Count()) switch
        {
            (AgentState.Waiting, 1) => "1 waits for you", (AgentState.Waiting, var many) => $"{many} wait for you",
            (AgentState.Working, 1) => "1 is working", (AgentState.Working, var many) => $"{many} are working",
            (AgentState.Idle, 1) => "1 has finished", (AgentState.Idle, var many) => $"{many} have finished",
            (_, var many) => $"{many} unknown",
        }));
        Status = counts.Length > 0 ? counts + "." : "";
        var first = !looked;
        looked = true;
        Changed(nameof(EmptyText));
        if (!first && counts != before) Told?.Invoke();
    }

    public async Task GoAsync()
    {
        if (Selected?.Agent is not { } agent) return;
        Problem = "";
        var shown = false;
        try { shown = await Task.Run(() => backend.ShowSession(agent)); }
        catch (Exception e) when (e is not OutOfMemoryException) { }
        if (!shown) Problem = agent.Process == 0 ? "It isn’t known which window this session of Codex is in, and more than one is open or none was found." : "Its window wasn’t found. It may run without one.";
    }

    public Func<string, bool> Confirm { get; set; } = _ => false;
    public async Task StopAsync()
    {
        if (Selected is not { Agent: { Process: > 0, Started: not null } agent } row) return;
        Problem = "";
        if (!Confirm($"Stop “{ChatModel.OneLine(row.Title, 60)}”?\n\nIt ends at once, with the commands it runs. What it was doing can be left half done. The conversation is kept, and you can resume it.")) return;
        var stopped = StopResult.Failed;
        try { stopped = await Task.Run(() => backend.StopSession(agent)); }
        catch (Exception e) when (e is not OutOfMemoryException) { }
        Problem = stopped switch
        {
            StopResult.Stopped => "It was stopped.", StopResult.Gone => "It had ended already.",
            StopResult.Around => "OmniGraft was started from this session, so stopping it would end OmniGraft too. Close it in its own window.",
            _ => "It couldn’t be stopped. Close it in its own window.",
        };
        await LookAsync();
    }

    /// The conversation of the chosen one, with the account whose app lists it.
    public async Task<Chat?> ChatAsync()
    {
        if (Selected?.Agent.Chat is not { } chat) return null;
        var all = accounts();
        try { return await Task.Run(() => chat with { ListedBy = backend.WhoLists(all)(chat) ?? chat.ListedBy }); }
        catch (Exception e) when (e is not OutOfMemoryException) { return chat; }
    }

    public void Close() => closed.Cancel();

    internal static string NameOf(AgentState state) => state switch { AgentState.Waiting => "Waiting for you", AgentState.Working => "Working", AgentState.Idle => "Finished", _ => "State unknown" };
    internal static string LongOf(TimeSpan time) => time.TotalMinutes < 1 ? "just now" : time.TotalHours < 1 ? $"{time.Minutes} min" : time.TotalDays < 1 ? $"{time.Hours} h {time.Minutes} min" : $"{time.Days} d {time.Hours} h";
}
