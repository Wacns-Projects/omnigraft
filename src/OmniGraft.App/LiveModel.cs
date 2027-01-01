using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A message that is sent once the agent is done with what it does now.</summary>
internal sealed class WaitingMessage(string text, IReadOnlyList<string> pictures)
{
    public string Text => text;
    public IReadOnlyList<string> Pictures => pictures;
    public string Shown => ChatModel.OneLine(text, 200);
    public string EditName => Phrase.Of($"Edit the waiting message: {ChatModel.OneLine(text, 60)}");
    public string RemoveName => Phrase.Of($"Remove the waiting message: {ChatModel.OneLine(text, 60)}");
    public string EarlierName => Phrase.Of($"Send it earlier: {ChatModel.OneLine(text, 60)}");
}

internal sealed record SentPicture(string File)
{
    public string Name => Path.GetFileName(File);
    public string RemoveName => Phrase.Of($"Remove {Name}");
}

/// <summary>A conversation that is held here: how it begins, what was said, what waits for the person, and the message box. Used from the UI thread only, while the agent tells
/// what it does from a thread of its own.</summary>
internal sealed class LiveModel : Observable
{
    internal const int MostWaiting = 50, MostPictures = 10, MostPast = 300;
    /// Parts of a reply come far faster than anybody reads.
    internal TimeSpan Together { get; init; } = TimeSpan.FromMilliseconds(80);
    private readonly IBackend backend;
    private readonly Func<IEnumerable<AccountRow>> accounts;
    private readonly Func<DateTimeOffset> now;
    private readonly CancellationToken quitting;
    private readonly SynchronizationContext? context = SynchronizationContext.Current;
    private readonly ConcurrentQueue<(int Round, LiveEvent Its)> heard = new();
    private readonly Dictionary<(string, StepKind), (StepRow Row, StringBuilder Text)> said = [];
    private readonly Dictionary<string, StepRow> calls = [];
    private readonly List<string> sent = [];
    private ILiveChat? chat;
    private CancellationTokenSource? opening;
    /// Of this start of the command. What an earlier one still says doesn't count.
    private int round, over, isAwaited;
    private bool isGone, isOffering, isSending, asCopy;
    private string title = "";

    public LiveModel(IBackend backend, Func<IEnumerable<AccountRow>> accounts, Func<DateTimeOffset> now, CancellationToken quitting)
    {
        (this.backend, this.accounts, this.now, this.quitting) = (backend, accounts, now, quitting);
        Account = Accounts.FirstOrDefault();
        // With none left there is nothing to hold back, and the next one waits for its turn again.
        Waiting.CollectionChanged += (_, _) => { if (Waiting.Count == 0) IsPaused = false; Told(); };
        Pictures.CollectionChanged += (_, _) => Changed(nameof(HasPictures));
    }

    // How it begins.

    public IReadOnlyList<AccountRow> Accounts => accounts().Where(r => LiveChats.WhyNot(r.Account) is null).ToList();
    public AccountRow? Account { get; set { if (value is null) return; Set(ref field, value); Changed(nameof(AsksAboutFolder)); Changed(nameof(About)); } }
    public string Folder { get; set { Set(ref field, value); Changed(nameof(About)); } } = "";
    public IReadOnlyList<Choice<LiveMode>> Modes { get; } = [new(LiveMode.Ask, Phrase.Of("Ask before it changes or runs something")), new(LiveMode.Edits, Phrase.Of("Change files in the folder, and ask for the rest")), new(LiveMode.ReadOnly, Phrase.Of("Only read and plan"))];
    public LiveMode Mode { get; set => Set(ref field, value); } = LiveMode.Ask;
    /// Claude Code takes hooks, servers and instructions of a folder along, and here it can't ask about that itself.
    public bool AsksAboutFolder => Account?.Account.Provider == Provider.Claude;
    public bool TrustsFolder { get; set => Set(ref field, value); }
    public string Instructions { get; set; } = "";
    /// One of the person's own agents, whose role it has.
    public Guid? Agent { get; set; }
    public string AgentName { get; set { Set(ref field, value); Changed(nameof(AgentText)); } } = "";
    public string AgentText => AgentName.Length > 0 ? Phrase.Of($"With the role of your agent {HiddenNames.Own(AgentName)}") : "";
    /// It hasn't begun, so the questions above are shown.
    public bool IsNew { get; private set { Set(ref field, value); Told(); } } = true;
    public bool IsHeld => !IsNew;

    public string? Session { get; private set; }
    private Chat? past;
    /// Asks before it goes on in a conversation that seems to be open elsewhere.
    public Func<string, bool> Confirm { get; set; } = _ => true;
    /// What is saved of it has changed.
    public event Action? Moved;
    /// It waits for the person, or is done.
    public event Action<LiveModel>? Calls;

    /// The role of an own agent is taken off one that hasn't begun.
    public void TakeOffRole()
    {
        if (Agent is null) return;
        (Agent, AgentName, Instructions, Mode) = (null, "", "", LiveMode.Ask);
        isOffering = true;
        (Model, Thinking) = (null, null);
        isOffering = false;
    }

    private LiveStart Start(AccountRow row) => new(row.Account, Folder.Trim(), Mode, Session) { AsCopy = asCopy, Model = Model ?? "", Thinking = Thinking ?? "", Instructions = Instructions, TrustsFolder = TrustsFolder && AsksAboutFolder };

    /// With what was chosen. Nothing is sent before the first message.
    public async Task<bool> BeginAsync()
    {
        if (!IsNew || IsOpening) return false;
        if (Account is not { } row) { Problem = Phrase.Of("Choose an account."); return false; }
        if (Folder.Trim().Length == 0) { Problem = Phrase.Of("Choose the folder that the agent works in."); return false; }
        if (LiveChats.WhyNot(Start(row)) is { } why) { Problem = why; return false; }
        if (!await OpenAsync()) return false;
        IsNew = false;
        Moved?.Invoke();
        return true;
    }

    /// A conversation from the list. Its command starts with the first new message.
    public async Task TakeUpAsync(Chat its, bool copy = false, LiveMode mode = LiveMode.Ask, bool trusts = false)
    {
        (past, asCopy, title, Session, Folder, Mode, TrustsFolder) = (its, copy, its.Title, its.Id, its.Folder, mode, trusts);
        var home = ChatResume.Current(its, accounts().Select(r => r.Account));
        Account = accounts().FirstOrDefault(r => r.Account == home) ?? Account;
        IsNew = false;
        State = Phrase.Of("Reading the conversation…");
        try
        {
            var read = await Task.Run(() => backend.ReadChat(its, new Progress<double>(), quitting), quitting);
            var steps = read.Steps.Where(s => s.Kind != StepKind.Picture).ToList();
            foreach (var step in steps.Skip(steps.Count - MostPast)) Put(step);
            sent.AddRange(steps.Where(s => s.Kind == StepKind.Prompt && s.Text.Length is > 0 and < 20_000).Select(s => s.Text));
            Note = steps.Count > MostPast ? Phrase.Count(MostPast, $"Only the last step is shown here. Conversations has all of them.", $"Only the last {Numbers.Count(MostPast):count} steps are shown here. Conversations has all of them.") : "";
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is not OutOfMemoryException) { Problem = App.Problem.Describe(e, Phrase.Of("This conversation couldn’t be read.")); }
        State = "";
        Told();
    }

    private async Task<bool> OpenAsync()
    {
        if (chat is not null) return true;
        if (isGone || Account is not { } row) return false;
        if (past is not null && !asCopy && round == 0 && await Task.Run(() => Cautioned(past)) is { } caution && !Confirm(caution)) return false;
        (IsOpening, Problem) = (true, "");
        var mine = ++round;
        using var stop = opening = CancellationTokenSource.CreateLinkedTokenSource(quitting);
        try
        {
            var opened = await backend.OpenLiveAsync(Start(row), its => Hear(mine, its), stop.Token);
            if (isGone || over == mine) { await opened.DisposeAsync(); return false; }
            chat = opened;
            return true;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception e) when (e is not OutOfMemoryException) { Problem = App.Problem.Describe(e, Phrase.Of("The agent couldn’t be started.")); return false; }
        finally { (opening, IsOpening) = (null, false); }
    }

    private string? Cautioned(Chat its) { try { return backend.ResumeCaution(its); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or GraftException) { return null; } }

    // What is said.

    public ObservableCollection<StepRow> Rows { get; } = [];
    public string Title => title.Length > 0 ? ChatModel.OneLine(HiddenNames.Own(title), 80) : Phrase.Of("New chat");
    public string About => IsNew ? "" : string.Join(Phrase.Comma, new[] { Account?.FullName ?? "", HiddenNames.Folder(Folder) }.Where(t => t.Length > 0));
    public string Problem { get; private set => Set(ref field, value); } = "";
    public string State { get; private set { Set(ref field, value); Changed(nameof(Status)); } } = "";
    public string Note { get; private set => Set(ref field, value); } = "";
    public bool IsOpening { get; private set { Set(ref field, value); Told(); } }
    public bool IsWorking { get; private set { Set(ref field, value); Told(); } }
    public string Filled { get; private set => Set(ref field, value); } = "";
    public string Status => State.Length > 0 ? State : IsOpening ? Phrase.Of("Starting…") : Ask is not null ? Phrase.Of("Waits for your answer") : IsWorking ? Phrase.Of("Working…") : "";
    public string Spoken => Status.Length > 0 ? $"{Title}{Phrase.Comma}{Status}" : Title;
    public string CloseName => Phrase.Of($"Close {Title}");
    /// Closing it would cut something off, or lose what was typed.
    public bool IsAtWork => IsOpening || IsWorking || isSending || Waiting.Count > 0 || Draft.Trim().Length > 0 || Pictures.Count > 0;
    public bool CanStop => IsWorking;
    private void Told() { foreach (var name in new[] { nameof(Title), nameof(Status), nameof(Spoken), nameof(About), nameof(IsHeld), nameof(CanSend), nameof(SendText), nameof(CanStop), nameof(HasWaiting), nameof(WaitingText), nameof(HasHeldBack), nameof(CanBranch) }) Changed(name); }
    public void NamesChanged() => Changed("");

    private StepRow Put(ChatStep step)
    {
        if (step.Call.Length > 0 && calls.TryGetValue(step.Call, out var its) && (step.Kind == StepKind.Result || its.Step.Kind != StepKind.Result)) { its.Renew(step); return its; }
        var at = step.At ?? now();
        Rows.Add(its = new(step, Rows.Count, Account?.Account.Provider ?? Provider.Claude, () => ClockTime.Text(at.ToLocalTime())));
        if (step.Call.Length > 0) calls[step.Call] = its;
        return its;
    }

    private void Hear(int mine, LiveEvent its)
    {
        heard.Enqueue((mine, its));
        if (Interlocked.Exchange(ref isAwaited, 1) != 0) return;
        var isPart = its is LiveSaid { IsWhole: false } && Together > TimeSpan.Zero;
        if (!isPart) { Later(); return; }
        _ = Task.Delay(Together, CancellationToken.None).ContinueWith(_ => Later(), TaskScheduler.Default);
        void Later() { if (context is null) Listen(); else context.Post(_ => Listen(), null); }
    }

    private void Listen()
    {
        // Before the queue is read, so that nothing that comes now is left lying.
        Interlocked.Exchange(ref isAwaited, 0);
        var grown = new HashSet<(string, StepKind)>();
        while (heard.TryDequeue(out var next)) if (next.Round == round && !isGone) Take(next.Its, grown);
        Write(grown);
    }

    private void Write(HashSet<(string, StepKind)> grown)
    {
        foreach (var key in grown) if (said.TryGetValue(key, out var its)) its.Row.Renew(its.Row.Step with { Text = its.Text.ToString() });
        grown.Clear();
    }

    private void Take(LiveEvent its, HashSet<(string, StepKind)> grown)
    {
        switch (its)
        {
            case LiveNamed named: (Session, asCopy) = (named.Session, false); Moved?.Invoke(); Told(); break;
            case LiveOffer offer: Offer(offer); break;
            case LiveBegan: (IsWorking, Ending) = (true, ""); break;
            case LiveSaid part:
                var key = (part.Id, part.Kind);
                if (!said.TryGetValue(key, out var row)) said[key] = row = (Put(new(part.Kind, now(), "", "", default)), new());
                if (part.IsWhole) row.Text.Clear();
                row.Text.Append(part.Text);
                grown.Add(key);
                break;
            case LiveStep step: Put(step.Step); break;
            case LiveAsked asked: asks.Add(new(asked.Question, Account is { } who ? Providers.Label(who.Provider) : "", chat?.HearsWhy == true)); Asked(); Calls?.Invoke(this); break;
            case LiveUnasked gone: asks.RemoveAll(a => a.Id == gone.Id); Asked(); break;
            case LiveFilled filled: Filled = filled.Room > 0 ? Phrase.Of($"{filled.Tokens * 100 / filled.Room:0}% full") : Phrase.Of($"{Numbers.Count(filled.Tokens)} tokens"); break;
            // The last words can come along with it, and the end forgets where they go.
            case LiveEnded ended: Write(grown); End(ended); break;
            case LiveClosed closed:
                (chat, over) = (null, round);
                IsWorking = false;
                asks.Clear(); Asked();
                if (closed.Say.Length > 0) Problem = closed.Say;
                break;
        }
    }

    /// How the last turn ended, when not well.
    public string Ending { get; private set => Set(ref field, value); } = "";

    private void End(LiveEnded its)
    {
        IsWorking = false;
        said.Clear();
        Ending = its.How switch { LiveEnd.Stopped => Phrase.Of("Stopped."), LiveEnd.Failed => its.Say.Length > 0 ? its.Say : Phrase.Of("The agent couldn’t finish this."), _ => "" };
        if (its.How != LiveEnd.Done) IsPaused = Waiting.Count > 0;
        if (Waiting.Count > 0 && !IsPaused) _ = SendNextAsync(); else Calls?.Invoke(this);
    }

    // What can be chosen, as the agent offers it.

    public IReadOnlyList<LiveOption> Models { get; private set; } = [];
    public IReadOnlyList<LiveOption> Levels { get; private set; } = [];
    public bool HasModels => Models.Count > 0;
    public bool HasLevels => Levels.Count > 0;
    public string? Model { get; set => Choose(ref field, value, LiveChoiceKind.Model); }
    public string? Thinking { get; set => Choose(ref field, value, LiveChoiceKind.Thinking); }

    private void Offer(LiveOffer offer)
    {
        isOffering = true;
        LiveChoice? Of(LiveChoiceKind kind) => offer.Choices.FirstOrDefault(c => c.Kind == kind);
        (Models, Levels) = (Of(LiveChoiceKind.Model)?.Options ?? [], Of(LiveChoiceKind.Thinking)?.Options ?? []);
        foreach (var name in new[] { nameof(Models), nameof(Levels), nameof(HasModels), nameof(HasLevels) }) Changed(name);
        (Model, Thinking) = (Of(LiveChoiceKind.Model)?.Now, Of(LiveChoiceKind.Thinking)?.Now);
        Changed(nameof(Model)); Changed(nameof(Thinking));
        isOffering = false;
        Moved?.Invoke();
    }

    private void Choose(ref string? field, string? value, LiveChoiceKind kind)
    {
        // The box forgets its choice while its list is filled anew.
        if (value == field || value is null && !isOffering) return;
        field = value;
        if (!isOffering && chat is { } its) _ = ChooseAsync(its, kind, value!);
    }

    private async Task ChooseAsync(ILiveChat its, LiveChoiceKind kind, string id)
    {
        try { await its.ChooseAsync(kind, id); }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is not OutOfMemoryException) { Problem = App.Problem.Describe(e, Phrase.Of("This couldn’t be chosen.")); }
    }

    // What it asks.

    private readonly List<LiveAsk> asks = [];
    public LiveAsk? Ask { get; private set; }
    public bool HasAsk => Ask is not null;
    public string MoreAsks => asks.Count > 1 ? Phrase.Count(asks.Count - 1, $"1 more question after this one", $"{Numbers.Count(asks.Count - 1):count} more questions after this one") : "";
    private void Asked()
    {
        if (Ask != asks.FirstOrDefault()) { Ask = asks.FirstOrDefault(); Changed(nameof(Ask)); Changed(nameof(HasAsk)); }
        Changed(nameof(MoreAsks));
        Told();
    }

    public async Task AnswerAsync(LiveAskButton button)
    {
        if (Ask is not { } ask || !ask.Buttons.Contains(button) || !button.CanPress || chat is not { } its) return;
        ask.Sent(true);
        var isNo = button.Its.Kind == LiveAnswerKind.Deny;
        var done = false;
        try { done = await its.AnswerAsync(ask.Id, button.Its.Id, isNo ? ask.Why.Trim() : "", isNo ? null : ask.Answers); }
        catch (Exception e) when (e is not OutOfMemoryException) { Problem = App.Problem.Describe(e, Phrase.Of("The answer couldn’t be sent.")); ask.Sent(false); return; }
        if (!done) Problem = Phrase.Of("It didn’t need this answer any more.");
        asks.Remove(ask);
        Asked();
    }

    // The message box.

    public string Draft { get; set { Set(ref field, value); Changed(nameof(CanSend)); } } = "";
    public ObservableCollection<SentPicture> Pictures { get; } = [];
    public bool HasPictures => Pictures.Count > 0;
    public ObservableCollection<WaitingMessage> Waiting { get; } = [];
    public bool HasWaiting => Waiting.Count > 0;
    public string WaitingText => IsPaused ? Phrase.Of("Held back, as the last turn wasn’t finished:") : Phrase.Of("Sent once it is done:");
    public bool IsPaused { get; private set { Set(ref field, value); Told(); } }
    public bool HasHeldBack => IsPaused && Waiting.Count > 0 && !IsWorking;
    private bool HasToWait => IsWorking || IsOpening || isSending || Waiting.Count > 0;
    public bool CanSend => !IsNew && Draft.Trim().Length > 0 && Waiting.Count < MostWaiting;
    public string SendText => HasToWait ? Phrase.Of("Send after this") : Phrase.Of("Send");

    public void AddPictures(IEnumerable<string> files)
    {
        foreach (var file in files)
            if (Pictures.Count >= MostPictures) { Problem = Phrase.Count(MostPictures, $"At most 1 picture fits in a message.", $"At most {Numbers.Count(MostPictures):count} pictures fit in a message."); break; }
            else if (Pictures.All(p => !Files.Same(p.File, file))) Pictures.Add(new(file));
    }

    public async Task SendAsync()
    {
        if (!CanSend) return;
        var its = new WaitingMessage(Draft.Trim(), Pictures.Select(p => p.File).ToList());
        var waits = HasToWait;
        Draft = "";
        Pictures.Clear();
        if (waits) Waiting.Add(its); else await GiveAsync(its);
    }

    /// The first of those that wait, also after a turn that wasn't finished.
    public async Task SendNextAsync()
    {
        if (Waiting.Count == 0 || IsWorking || IsOpening || isSending) return;
        IsPaused = false;
        var its = Waiting[0];
        // Before it leaves the list, or it would be nowhere for a moment and an update could come.
        isSending = true;
        Waiting.RemoveAt(0);
        await GiveAsync(its);
    }

    private async Task GiveAsync(WaitingMessage its)
    {
        (isSending, Problem, Ending) = (true, "", "");
        Told();
        var isSent = false;
        StepRow? row = null;
        try
        {
            if (!await OpenAsync() || chat is not { } to) return;
            // What the agent says to it can come before this goes on.
            row = Put(new(StepKind.Prompt, now(), "", its.Text, default));
            await to.SendAsync(its.Text, its.Pictures);
            isSent = true;
            // Not every app says that it begins. Its end is told later than it is known there, so this can't come after it.
            if (chat == to && to.IsWorking) IsWorking = true;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { Problem = App.Problem.Describe(e, Phrase.Of("The message couldn’t be sent.")); }
        finally
        {
            isSending = false;
            if (isSent)
            {
                sent.Add(its.Text);
                if (title.Length == 0) title = its.Text;
                Moved?.Invoke();
            }
            else
            {
                if (row is not null) Rows.Remove(row);
                if (!isGone) GiveBack(its);
            }
            Told();
        }
    }

    /// Nothing that was typed is lost.
    private void GiveBack(WaitingMessage its)
    {
        if (Draft.Length > 0) { Waiting.Insert(0, its); IsPaused = true; return; }
        Draft = its.Text;
        foreach (var file in its.Pictures) Pictures.Add(new(file));
        if (Waiting.Count > 0) IsPaused = true;
    }

    public void Edit(WaitingMessage its)
    {
        if (Draft.Trim().Length > 0) { Problem = Phrase.Of("Send or clear what is in the message box first."); return; }
        if (!Waiting.Remove(its)) return;
        Draft = its.Text;
        Pictures.Clear();
        foreach (var file in its.Pictures) Pictures.Add(new(file));
    }
    public void Remove(WaitingMessage its) => Waiting.Remove(its);
    public void Earlier(WaitingMessage its) { if (Waiting.IndexOf(its) is > 0 and var at) Waiting.Move(at, at - 1); }

    /// The prompts of this conversation, the last one first, as in a terminal. Null when there is none that way.
    public string? Recall(ref int at, int by)
    {
        var next = Math.Clamp(at + by, 0, sent.Count);
        if (next == at) return null;
        at = next;
        return at == 0 ? "" : sent[^at];
    }

    /// Put before what is typed, as a quote.
    public void Quote(string text)
    {
        var quote = string.Join("\n", ChatModel.Start(text.Trim(), 4000).ReplaceLineEndings("\n").Split('\n').Select(l => $"> {l}"));
        Draft = Draft.Length == 0 ? $"{quote}\n\n" : $"{Draft.TrimEnd()}\n\n{quote}\n\n";
    }

    public async Task StopAsync()
    {
        opening?.Cancel();
        if (chat is not { } its) return;
        try { await its.StopAsync(); }
        catch (Exception e) when (e is not OutOfMemoryException) { Problem = App.Problem.Describe(e, Phrase.Of("The agent couldn’t be stopped.")); }
    }

    // What is done with the whole.

    /// The same as “Resume as a copy” does.
    public bool CanBranch => !IsNew && Session is not null && !IsWorking && Rows.Count > 0 && Account is { } its && ChatResume.CanCopy(its.Provider) && its.Provider != Provider.Kimi;
    public LiveModel Branch()
    {
        var other = new LiveModel(backend, accounts, now, quitting) { Account = Account, Folder = Folder, Mode = Mode, TrustsFolder = TrustsFolder, Instructions = Instructions, Agent = Agent, AgentName = AgentName, Together = Together };
        (other.Session, other.asCopy, other.title) = (Session, true, Phrase.Of($"Copy of {(title.Length > 0 ? ChatModel.OneLine(title, 60) : Title)}"));
        foreach (var row in Rows) { other.Put(row.Step); if (row.Result is { } result) other.Put(result); }
        other.sent.AddRange(sent);
        other.IsNew = false;
        return other;
    }

    /// As it is saved. One that wasn't begun isn't, and a copy has no ID of its own yet.
    public OpenTalk? Saved => IsNew || asCopy || Session is not { } id || Account is not { } row ? null : new(MainModel.LinkTo(row), id, Folder, Mode, TrustsFolder) { Agent = Agent, Model = Model ?? "", Thinking = Thinking ?? "" };

    public async Task CloseAsync()
    {
        isGone = true;
        opening?.Cancel();
        if (chat is not { } its) return;
        chat = null;
        try { await its.DisposeAsync(); } catch (Exception e) when (e is not OutOfMemoryException) { }
    }
}
