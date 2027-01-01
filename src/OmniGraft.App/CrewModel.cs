using System.Collections.ObjectModel;
using OmniGraft.Core;

namespace OmniGraft.App;

/// What an assistant would like to remember or do next.
internal sealed class IdeaRow(OwnAgent whose, AgentIdea its)
{
    public OwnAgent Whose => whose;
    public AgentIdea Its => its;
    public string Text => its.IsToRemember ? Phrase.Of($"Would like to remember: {its.Text}") : Phrase.Of($"Suggests: {its.Text}");
    public string YesText => its.IsToRemember ? Phrase.Of("Remember it") : Phrase.Of("Put it on the board");
    public string YesName => $"{YesText}: {its.Text}";
    public string NoName => Phrase.Of($"Dismiss: {its.Text}");
}

/// One of the person's own agents, as the list shows it.
internal sealed class OwnRow(OwnAgent its, AccountRow? home, int working, DateTimeOffset now)
{
    public OwnAgent Its => its;
    public string Name => HiddenNames.Own(its.Name);
    public string About => string.Join(Phrase.Comma, new[] { its.IsAssistant ? Phrase.Of("Personal assistant") : "", home?.FullName ?? Phrase.Of("a removed account"), HiddenNames.Folder(its.Folder), its.MayChange ? Phrase.Of("may change files") : Phrase.Of("only reads") }.Where(t => t.Length > 0));
    public string Role => PlannedText.Short(HiddenNames.Own(its.Instructions));
    public string State => home is null ? Phrase.Of("Its account is gone. Choose another one under Edit.") : working > 0 ? Phrase.Of("Works now…") : its.Runs is [var last, ..] ? Phrase.Of($"Last asked {PlannedText.At(last.At, now)}: {PlannedText.Short(HiddenNames.Own(last.Asked))}") : Phrase.Of("Not asked yet");
    public IReadOnlyList<IdeaRow> Ideas { get; } = [.. its.Ideas.Select(i => new IdeaRow(its, i))];
    public bool IsFree => working == 0;
    public bool CanWork => home is not null;
    public bool CanChat => home is not null && LiveChats.WhyNot(home.Account) is null;
    public bool IsAssistant => its.IsAssistant;
    public string TaskName => Phrase.Of($"Give {Name} a task");
    public string ChatName => Phrase.Of($"Chat with {Name}");
    public string MemoryName => Phrase.Of($"What {Name} remembers");
    public string EditName => Phrase.Of($"Edit {Name}");
    public string RemoveName => Phrase.Of($"Remove {Name}");
}

/// One task on the board.
internal sealed class CardRow(BoardCard its, string who, bool isGone, DateTimeOffset now)
{
    public BoardCard Its => its;
    public string Title => HiddenNames.Own(its.Title.Length > 0 ? its.Title : PlannedText.Short(its.Text));
    public string About => $"{who}{Phrase.Comma}{HiddenNames.Folder(its.Folder)}";
    public string Where => its.Branch is { } branch && its.Copy is not null ? Phrase.Of($"In a copy, on the branch {HiddenNames.Own(branch)}") : its.WantsCopy ? Phrase.Of("Works in a copy of its own") : "";
    public string State => isGone ? Phrase.Of("Its account or agent is gone. Choose another one under Edit.") : its switch
    {
        { State: CardState.Working, Begun: { } begun } => Phrase.Of($"Works since {PlannedText.At(begun, now)}"),
        { State: CardState.ToReview or CardState.Done, Ended: PlannedEnd.Failed } => Phrase.Of("Didn’t work"),
        { State: CardState.ToReview or CardState.Done, Begun: { } begun, Ended: PlannedEnd.None } => Phrase.Of($"Cut off, begun {PlannedText.At(begun, now)}"),
        _ => "",
    };
    public string Said => HiddenNames.Own(its.Said);
    public bool CanStart => its.State == CardState.ToDo && !isGone;
    public bool CanStop => its.State == CardState.Working;
    public bool CanFinish => its.State == CardState.ToReview;
    public bool CanRepeat => its.State is CardState.ToReview or CardState.Done;
    public bool CanGoOn => its.State is CardState.ToReview or CardState.Done && its.Session is not null;
    public bool HasCopy => its.Copy is not null && its.State != CardState.Working;
    public bool IsFree => its.State != CardState.Working;
    public string StartName => Phrase.Of($"Start {Title}");
    public string StopName => Phrase.Of($"Stop {Title}");
    public string DoneName => Phrase.Of($"Mark {Title} as done");
    public string AgainName => Phrase.Of($"Put {Title} back to do");
    public string GoOnName => Phrase.Of($"Go on with {Title} in a chat");
    public string CopyName => Phrase.Of($"Remove the copy of {Title}");
    public string EditName => Phrase.Of($"Edit {Title}");
    public string RemoveName => Phrase.Of($"Remove {Title}");
}

internal sealed class BoardColumn(CardState state) : Observable
{
    public CardState State => state;
    public ObservableCollection<CardRow> Cards { get; } = [];
    public string Name => state switch { CardState.ToDo => Phrase.Of("To do"), CardState.Working => Phrase.Of("At work"), CardState.ToReview => Phrase.Of("To look at"), _ => Phrase.Of("Done", "a column of tasks") };
    public string Heading => $"{Name} ({Numbers.Count(Cards.Count)})";
    public bool IsEmpty => Cards.Count == 0;
    public void Told() => Changed("");
}

/// What a connected assistant gave to an agent.
internal sealed class AskedRow(AskedWork its, string account, DateTimeOffset now)
{
    public string Title => HiddenNames.Own(PlannedText.Short(its.Asked));
    public string About => string.Join(Phrase.Comma, new[] { its.Agent.Length > 0 ? HiddenNames.Own(its.Agent) : "", account, HiddenNames.Folder(its.Folder), its.MayChange ? Phrase.Of("could change files") : Phrase.Of("only read") }.Where(t => t.Length > 0));
    public string State => its.Ended switch
    {
        PlannedEnd.Done => Phrase.Of($"Done, begun {PlannedText.At(its.At, now)}"),
        PlannedEnd.Failed => Phrase.Of($"Didn’t work, begun {PlannedText.At(its.At, now)}"),
        _ => Phrase.Of($"Begun {PlannedText.At(its.At, now)}, no end known yet"),
    };
    public string Said => HiddenNames.Own(its.Said);
}

/// <summary>The person's own agents and the board with tasks for them or for an account. A task is always a card on the board, whoever gave it. Used from the UI thread only.</summary>
internal sealed class CrewModel : Observable
{
    private readonly IBackend backend;
    private readonly Func<DateTimeOffset> now;
    private readonly Func<IEnumerable<AccountRow>> rows;
    private readonly CancellationToken quitting;
    private readonly Dictionary<Guid, CancellationTokenSource> running = [];
    private readonly SavedList<OwnAgent> agents;
    private readonly SavedList<BoardCard> cards;
    private bool isLoaded;

    public CrewModel(IBackend backend, Func<DateTimeOffset> now, Func<IEnumerable<AccountRow>> rows, CancellationToken quitting)
    {
        (this.backend, this.now, this.rows, this.quitting) = (backend, now, rows, quitting);
        agents = new(backend.LoadOwnAgents, backend.SaveOwnAgents, () => Phrase.Of("Your agents couldn’t be read."), () => Phrase.Of("Your agents couldn’t be saved."), Show);
        cards = new(backend.LoadBoard, backend.SaveBoard, () => Phrase.Of("The board couldn’t be read."), () => Phrase.Of("The board couldn’t be saved."), Show);
    }

    public ObservableCollection<OwnRow> Agents { get; } = [];
    public IReadOnlyList<BoardColumn> Columns { get; } = [new(CardState.ToDo), new(CardState.Working), new(CardState.ToReview), new(CardState.Done)];
    public ObservableCollection<AskedRow> Asked { get; } = [];
    public string AskedProblem { get; private set; } = "";
    public string AgentsProblem => agents.Problem;
    public string BoardProblem => cards.Problem;
    public bool HasAgents => Agents.Count > 0;
    public bool HasCards => cards.All.Count > 0;
    public bool HasAsked => Asked.Count > 0;
    public bool IsAtWork => running.Count > 0;
    public IReadOnlyList<OwnAgent> AllAgents => agents.All;
    /// In the list of sessions.
    public string Line
    {
        get
        {
            var (toSee, ideas) = (cards.All.Count(c => c.State == CardState.ToReview), agents.All.Sum(a => a.Ideas.Count));
            return agents.Problem.Length > 0 ? agents.Problem : cards.Problem.Length > 0 ? cards.Problem
                : running.Count > 0 ? Phrase.Count(running.Count, $"1 task on the board is at work", $"{Numbers.Count(running.Count):count} tasks on the board are at work")
                : toSee > 0 ? Phrase.Count(toSee, $"1 task on the board waits for you to look at it", $"{Numbers.Count(toSee):count} tasks on the board wait for you to look at them")
                : ideas > 0 ? Phrase.Count(ideas, $"An assistant has 1 idea for you", $"Your assistants have {Numbers.Count(ideas):count} ideas for you")
                : Phrase.Of("Your own agents, and a board with tasks for them");
        }
    }
    /// The same, and nothing when nothing there wants a look.
    public string News => agents.Problem.Length > 0 || cards.Problem.Length > 0 || running.Count > 0 || cards.All.Any(c => c.State == CardState.ToReview) || agents.All.Any(a => a.Ideas.Count > 0) ? Line : "";
    /// Those that were begun here.
    public bool IsOurs(string session) => cards.All.Any(c => c.Session == session);
    /// Folders in which a task is at work now.
    public IEnumerable<string> Busy => cards.All.Where(c => running.ContainsKey(c.Id)).Select(c => c.WorksIn);

    /// When one is over: what it is, what came of it and whose it is.
    public event Action<string, string, Account>? Ended;

    private AccountRow? HomeOf(AccountLink link) => rows().FirstOrDefault(r => MainModel.LinkTo(r) == link);
    public OwnAgent? AgentOf(Guid? id) => id is null ? null : agents.All.FirstOrDefault(a => a.Id == id);
    private AccountRow? HomeOf(BoardCard its) => its.Agent is null ? HomeOf(its.Account) : AgentOf(its.Agent) is { } agent ? HomeOf(agent.Account) : null;

    private void Show()
    {
        Agents.Clear();
        foreach (var its in agents.All.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)) Agents.Add(new(its, HomeOf(its.Account), cards.All.Count(c => c.Agent == its.Id && running.ContainsKey(c.Id)), now()));
        foreach (var column in Columns)
        {
            column.Cards.Clear();
            foreach (var its in cards.All.Where(c => c.State == column.State).OrderByDescending(c => column.State == CardState.ToDo ? null : c.Begun))
                column.Cards.Add(new(its, AgentOf(its.Agent) is { } agent ? HiddenNames.Own(agent.Name) : HomeOf(its)?.FullName ?? Phrase.Of("a removed account"), HomeOf(its) is null, now()));
            column.Told();
        }
        foreach (var name in new[] { nameof(Line), nameof(News), nameof(HasAgents), nameof(HasCards), nameof(AgentsProblem), nameof(BoardProblem), nameof(IsAtWork) }) Changed(name);
    }
    public void NamesChanged() { Show(); ShowAsked(); }

    public async Task LoadAsync()
    {
        if (isLoaded) { Show(); return; }
        isLoaded = true;
        await agents.LoadAsync();
        await cards.LoadAsync();
        // At work when OmniGraft ended.
        if (cards.All.Any(c => c.State == CardState.Working && !running.ContainsKey(c.Id))) await cards.ChangeAsync(l => [.. l.Select(c => running.ContainsKey(c.Id) ? c : c.CutOff())]);
    }

    private IReadOnlyList<AskedWork> asked = [];
    public async Task LoadAskedAsync()
    {
        try { (asked, AskedProblem) = (await Task.Run(backend.LoadAsked), ""); }
        catch (Exception e) when (e is not OutOfMemoryException) { (asked, AskedProblem) = ([], Problem.Describe(e, Phrase.Of("What was asked couldn’t be read."))); }
        ShowAsked();
    }
    private void ShowAsked()
    {
        Asked.Clear();
        foreach (var its in asked.OrderByDescending(a => a.At)) Asked.Add(new(its, HomeOf(its.Account)?.FullName ?? Phrase.Of("a removed account"), now()));
        Changed(nameof(HasAsked)); Changed(nameof(AskedProblem));
    }
    public async Task<string?> ClearAskedAsync()
    {
        try { await Task.Run(backend.ClearAsked); }
        catch (Exception e) when (e is not OutOfMemoryException) { return Problem.Describe(e, Phrase.Of("The list couldn’t be cleared.")); }
        await LoadAskedAsync();
        return null;
    }

    // The agents.

    public Task<string?> SaveAgentAsync(OwnAgent its) => agents.ChangeAsync(l => l.Any(a => a.Id == its.Id) ? [.. l.Select(a => a.Id == its.Id ? its with { Runs = a.Runs, Ideas = a.Ideas } : a)] : [.. l, its]);

    /// What it remembers goes with it. Its tasks stay on the board, and ask for another one.
    public async Task<string?> RemoveAgentAsync(OwnAgent its)
    {
        if (await agents.ChangeAsync(l => [.. l.Where(a => a.Id != its.Id)]) is { } problem) return problem;
        await Task.Run(() => backend.RemoveMemory(its.Id));
        return null;
    }

    public async Task<(string Text, string? Problem)> MemoryAsync(OwnAgent its)
    {
        try { return (await Task.Run(() => backend.ReadMemory(its.Id)), null); }
        catch (Exception e) when (e is not OutOfMemoryException) { return ("", Problem.Describe(e, Phrase.Of("What the assistant remembers couldn’t be read."))); }
    }
    public async Task<string?> SaveMemoryAsync(OwnAgent its, string text)
    {
        try { await Task.Run(() => backend.SaveMemory(its.Id, text)); return null; }
        catch (Exception e) when (e is not OutOfMemoryException) { return Problem.Describe(e, Phrase.Of("What the assistant remembers couldn’t be saved.")); }
    }

    /// The person said yes or no to what an assistant would like.
    public async Task<string?> DecideAsync(IdeaRow row, bool yes)
    {
        var (whose, idea) = (row.Whose, row.Its);
        if (yes && idea.IsToRemember)
        {
            try { await Task.Run(() => backend.AddMemory(whose.Id, idea.Text)); }
            catch (Exception e) when (e is not OutOfMemoryException) { return Problem.Describe(e, Phrase.Of("What the assistant remembers couldn’t be saved.")); }
        }
        else if (yes && await SaveCardAsync(new(Guid.NewGuid(), "", idea.Text, whose.Account, whose.Folder) { Agent = whose.Id, MayChange = whose.MayChange, Minutes = whose.Minutes }) is { } problem) return problem;
        return await agents.ChangeAsync(l => [.. l.Select(a => a.Id == whose.Id ? a.Without(idea) : a)]);
    }

    /// For a chat with it: its role, with what it remembers.
    public async Task<string> RoleAsync(OwnAgent its) => OwnAgentText.Role(its, its.IsAssistant ? (await MemoryAsync(its)).Text : "");

    // The board.

    public async Task<string?> SaveCardAsync(BoardCard its)
    {
        if (!cards.All.Any(c => c.Id == its.Id) && cards.All.Count >= BoardCard.MostCards) return Phrase.Of("The board is full. Remove tasks that are done first.");
        return await cards.ChangeAsync(l => l.Any(c => c.Id == its.Id) ? [.. l.Select(c => c.Id == its.Id ? its : c)] : [.. l, its]);
    }
    private Task<string?> PutAsync(Guid id, Func<BoardCard, BoardCard> change) => cards.ChangeAsync(l => [.. l.Select(c => c.Id == id ? change(c) : c)]);
    public Task<string?> RemoveCardAsync(BoardCard its) { Stop(its); return cards.ChangeAsync(l => [.. l.Where(c => c.Id != its.Id)]); }
    public Task<string?> MoveAsync(BoardCard its, CardState to) => running.ContainsKey(its.Id) || to == CardState.Working ? Task.FromResult<string?>(null) : PutAsync(its.Id, c => c with { State = to });
    public void Stop(BoardCard its) { if (running.TryGetValue(its.Id, out var stop)) stop.Cancel(); }

    /// A copy belongs to the project it was made from.
    public static string? WrongFolder(BoardCard its, string folder) => its.Copy is null || Files.Same(its.Folder, folder) ? null : Phrase.Of("This task has a copy of another project. Remove that copy first, or make a new task.");

    /// What is asked before the copy goes, or why it can't be looked at.
    public async Task<(string Question, string? Problem)> AboutCopyAsync(BoardCard its)
    {
        IReadOnlyList<string> left;
        try { left = its.Copy is { } copy ? await Task.Run(() => backend.LeftOutOfCopyAsync(copy, quitting)) : []; }
        catch (OperationCanceledException) { return ("", ""); }
        catch (Exception e) when (e is not OutOfMemoryException) { return ("", Problem.Describe(e, Phrase.Of("The copy couldn’t be looked at."))); }
        var question = Phrase.Of($"Remove the folder {HiddenNames.Folder(its.Copy ?? "")}? What was committed in it stays on the branch {HiddenNames.Own(its.Branch ?? "")}. Git keeps the folder if something in it isn’t committed.");
        if (left.Count == 0) return (question, null);
        var names = string.Join("\n", left.Take(8).Select(n => HiddenNames.Own(ChatModel.OneLine(n, 80))));
        var more = left.Count > 8 ? "\n" + Phrase.Count(left.Count - 8, $"and 1 more", $"and {Numbers.Count(left.Count - 8):count} more") : "";
        return ($"{question}\n\n{Phrase.Of("Git leaves these out, so they are deleted with the folder:")}\n{names}{more}", null);
    }

    public async Task<string?> RemoveCopyAsync(BoardCard its)
    {
        if (its.Copy is not { } copy) return null;
        try { await Task.Run(() => backend.RemoveCopyAsync(its.Folder, copy, quitting)); }
        catch (OperationCanceledException) { return null; }
        catch (Exception e) when (e is not OutOfMemoryException) { return Problem.Describe(e, Phrase.Of("The copy couldn’t be removed.")); }
        return await PutAsync(its.Id, c => c with { Copy = null });
    }

    private bool Changes(BoardCard its) => AgentOf(its.Agent)?.MayChange ?? its.MayChange;

    public async Task<string?> StartAsync(BoardCard its)
    {
        if (running.ContainsKey(its.Id) || cards.All.FirstOrDefault(c => c.Id == its.Id) is not { } card) return null;
        var agent = AgentOf(card.Agent);
        if (HomeOf(card)?.Account is not { } account) return Phrase.Of("Its account or agent is gone. Choose another one under Edit.");
        var folder = agent?.Folder ?? card.Folder;
        if (WrongFolder(card, folder) is { } wrong) return wrong;
        // Two at once would change the same files. One in a copy of its own is apart.
        if (!card.WantsCopy && cards.All.Any(c => running.ContainsKey(c.Id) && (Changes(c) || Changes(card)) && (PlannedModel.Within(c.WorksIn, folder) || PlannedModel.Within(folder, c.WorksIn))))
            return Phrase.Of("Another task works in this folder now. Start this one when it is over, or give it a copy of its own.");
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(quitting);
        running[its.Id] = stop;
        Func<BoardCard, BoardCard> end;
        AgentAnswer? answer = null;
        try
        {
            // What can't be saved doesn't run, or nobody would know of it after a restart.
            if (await PutAsync(its.Id, c => c.Begin(now()) with { Folder = folder }) is { } unsaved) return unsaved;
            try
            {
                if (card.WantsCopy && card.Copy is null)
                {
                    var made = await Task.Run(() => backend.MakeCopyAsync(folder, card.Title.Length > 0 ? card.Title : card.Text, stop.Token), stop.Token);
                    // At once, so that the folder is known whatever happens next.
                    if (await PutAsync(its.Id, c => c with { Copy = made.Folder, Branch = made.Branch }) is { } lost) return lost;
                    card = card with { Copy = made.Folder };
                }
                var prompt = agent is null ? card.Text : OwnAgentText.For(agent, agent.IsAssistant ? await Task.Run(() => backend.ReadMemory(agent.Id)) : "", card.Text);
                answer = await Task.Run(() => backend.RunWorkAsync(account, prompt, card.Copy ?? folder, Changes(card), TimeSpan.FromMinutes(agent?.Minutes ?? card.Minutes), new(agent?.Model ?? "", agent?.Thinking ?? ""), stop.Token));
                var (said, ideas) = agent is null ? (answer.Text, []) : OwnAgentText.Read(agent, answer.Text);
                answer = answer with { Text = said };
                if (agent is not null) await agents.ChangeAsync(l => [.. l.Select(a => a.Id == agent.Id ? a.With(OwnAgent.Run(now() - answer.Took, card.Text, answer), ideas) : a)]);
                end = c => c.Done(answer);
            }
            catch (OperationCanceledException) { end = c => c.Failed(Phrase.Of("It was stopped.")); }
            catch (Exception e) when (e is not OutOfMemoryException) { var why = Problem.Describe(e, Phrase.Of("It couldn’t be started.")); end = c => c.Failed(why); }
            running.Remove(its.Id);
            var failed = await PutAsync(its.Id, end);
            if (!stop.IsCancellationRequested && cards.All.FirstOrDefault(c => c.Id == its.Id) is { } over)
                Ended?.Invoke(over.Ended == PlannedEnd.Done ? Phrase.Of("A task on your board is done") : Phrase.Of("A task on your board didn’t work"), $"{new CardRow(over, "", false, now()).Title}: {PlannedText.Short(over.Said)}", account);
            return failed;
        }
        finally { if (running.Remove(its.Id)) { await PutAsync(its.Id, c => c.CutOff()); } }
    }
}
