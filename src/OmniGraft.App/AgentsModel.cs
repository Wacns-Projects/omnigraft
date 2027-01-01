using System.Collections.ObjectModel;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A session that is open now.</summary>
internal sealed class AgentRow(Agent agent) : TalkRow
{
    private string shown = "";

    public Agent Agent { get; private set; } = agent;
    public string Title { get; private set; } = "";
    /// How long it has been so, such as "12 min".
    public string Time { get; private set; } = "";
    public string Detail { get; private set; } = "";
    /// Over the first one of a state, otherwise "".
    public override string Heading => heading;
    private string heading = "";
    private bool isLast;
    public override bool IsFirst => Heading.Length > 0;
    public override bool IsLast => isLast;
    public override string Tone => $"{Agent.State}";
    public Provider Provider => Agent.Home.Provider;
    public string Letter { get; private set; } = "";
    public string? Colour => Agent.Home.Colour;
    public string? Picture { get; private set; }
    /// Its account and project, without what it waits for.
    public string Place { get; private set; } = "";
    /// Only while it waits, because that is what the person came for.
    public string WaitText => Agent.State != AgentState.Waiting ? "" : Agent.WaitingFor.Length > 0 ? Phrase.Of($"Waiting for: {Agent.WaitingFor}") : StateText;
    /// The state in words, beside the actions.
    public string StateLine => WaitText.Length > 0 ? WaitText : StateText;
    /// How long its cached text is still kept, or "" when that isn't known.
    public string CacheText { get; private set; } = "";
    /// What it needs of this PC, or "" when that isn't known.
    public string NeedsText { get; private set { if (field != value) { field = value; Changed(nameof(NeedsText)); } } } = "";
    /// All of its account, when that has more than this one.
    public string AccountNeeds { get; private set { if (field != value) { field = value; Changed(nameof(AccountNeeds)); } } } = "";
    public string TimeText => Time.Length == 0 || isJustNow ? Time : Phrase.Of($"for {Time}");
    private bool isJustNow;
    /// Its last steps, the newest last.
    public IReadOnlyList<string> Steps { get; private set; } = [];
    public string Last => Steps.Count > 0 ? Steps[^1] : "";
    public string Spoken => string.Join(Phrase.Comma, new[] { Title, StateText, Time, Detail.Replace(" · ", Phrase.Comma).Replace(":", ""), WarningText, Last }.Where(p => p.Length > 0));
    public override string ToString() => Spoken;

    /// It isn't listed any more: closed, or long finished.
    public bool IsGone { get; private set; }
    /// Messages could be written to it since this window was opened.
    public bool HadBox { get; private set; }
    private string StateText => IsGone ? Phrase.Of("Not open any more, or long finished") : AgentsModel.NameOf(Agent.State);

    /// What it did that the person wanted to be warned of.
    public string Warning { get; private set; } = "";
    public string WarningText => Warning.Length > 0 ? Phrase.Of($"Have a look: {Warning}.") : "";

    public void Show(Agent agent, int first, bool isLast, DateTimeOffset now, string warning, bool isGone = false, bool takesMessages = false, ProgramUse? ofAccount = null)
    {
        // It can name a file or what is asked.
        agent = agent with { WaitingFor = HiddenNames.Own(agent.WaitingFor) };
        (Agent, Warning, IsGone) = (agent, HiddenNames.Own(warning), isGone);
        this.isLast = isLast;
        HadBox |= takesMessages;
        Title = agent.Chat?.Title is { Length: > 0 } title ? HiddenNames.Own(title) : Phrase.Of("Without a title");
        (Time, isJustNow) = agent.Since is { } since ? (AgentsModel.LongOf(now - since), AgentsModel.IsJustNow(now - since)) : ("", false);
        Detail = string.Join(" · ", new[] { ChatsModel.TitleOf(agent.Home), ChatsModel.NameOf(agent.Chat?.Project ?? agent.Folder), agent.WaitingFor.Length > 0 ? Phrase.Of($"waiting for: {agent.WaitingFor}") : agent.IsBackground ? Phrase.Of("only a command in the background") : "" }.Where(p => p.Length > 0));
        Place = string.Join(" · ", new[] { ChatsModel.TitleOf(agent.Home), ChatsModel.NameOf(agent.Chat?.Project ?? agent.Folder), agent is { WaitingFor.Length: 0, IsBackground: true } ? Phrase.Of("only a command in the background") : "" }.Where(p => p.Length > 0));
        heading = first > 0 ? $"{StateText} ({Numbers.Count(first)})" : "";
        Steps = agent.Steps.Select(HiddenNames.Own).ToList();
        Letter = LetterOf(agent.Home);
        Picture = HiddenNames.Picture(agent.Home);
        CacheText = AgentsModel.CacheOf(agent.Cache, now);
        // These change at nearly every look, which must not write the whole row anew.
        NeedsText = agent.Use is not { } use ? "" : use.Sessions == 1 ? Phrase.Of($"Needs {Wording.Needs(use)}")
            : Phrase.Count(use.Sessions, $"Its program needs {Wording.Needs(use)}", $"Its program needs {Wording.Needs(use)}, for {Numbers.Count(use.Sessions):count} sessions together");
        AccountNeeds = ofAccount is null ? "" : Phrase.Of($"All open sessions of this account need {Wording.Needs(ofAccount)}");
        var next = string.Join("\n", [CacheText, Letter, Colour ?? "", Picture ?? "", Title, $"{agent.State}", Time, Detail, Heading, $"{isLast}", Warning, .. Steps]);
        if (next == shown) return;
        shown = next;
        Changed("");
    }
}

/// <summary>The sessions that are open now. It looks again every moment while its window is open, and keeps no list of them. Used from the UI thread only.</summary>
internal sealed partial class AgentsModel(IBackend backend, Func<IReadOnlyList<Account>> accounts, Func<DateTimeOffset> now, CancellationToken quit) : Observable
{
    private readonly CancellationTokenSource closed = CancellationTokenSource.CreateLinkedTokenSource(quit);
    private bool looked;
    private string counts = "";

    public Func<string, string> WarningOf { get; init; } = _ => "";
    /// The sessions with what is asked in a window of ours. Called on another thread.
    public Func<IReadOnlyList<Agent>, IReadOnlyList<Agent>> WithAsked { get; init; } = agents => agents;
    /// Belongs to the app, because it goes on when this window is closed.
    public Awake? Awake { get; init; }
    /// What still runs of sessions that have ended.
    public LeftModel Left { get; } = new(backend, accounts, now);
    /// Those that stopped in the middle of their work and are open nowhere.
    public StoppedModel Stopped { get; init; } = new(backend, accounts, now);
    public ObservableCollection<AgentRow> Rows { get; } = [];
    public AgentRow? Selected { get; set { Set(ref field, value); ShowChosen(); } }
    public bool CanGo => Selected is { IsGone: false };
    /// A program of Codex, Antigravity or Grok can have several sessions, so ending it could end more than the chosen one.
    public bool CanStop => Selected?.Agent is { Process: > 0, Started: not null };
    public bool CanOpen => Selected?.Agent.Chat is not null;
    /// How many are in each state. What went wrong stays until the next thing is tried.
    public string Status { get; private set => Set(ref field, value); } = Phrase.Of("Looking…");
    public string Problem { get; private set => Set(ref field, value); } = "";
    public string EmptyText => looked && Rows.Count == 0 ? Phrase.Of("No session of Claude Code, Codex, Antigravity, Kimi or Grok is open. Those you start show here by themselves.") : "";
    /// Raised when the number in a state changed, but not for the first look.
    public event Action? Told;
    /// Before and after the rows change, which takes the keyboard away from one that moves.
    public event Action? Changing, HasChanged;

    /// When it is over, the list shows what was open when it was asked for. One under way can have read that before, so another one follows it.
    public Task LookAsync() => IsLooking ? (next ??= LookAfterAsync()) : (look = LookOnceAsync());

    public bool IsLooking => !look.IsCompleted;
    private Task look = Task.CompletedTask;
    private Task? next;

    private async Task LookAfterAsync()
    {
        while (IsLooking) await look;
        next = null;
        await (look = LookOnceAsync());
    }

    private async Task LookOnceAsync()
    {
        if (closed.IsCancellationRequested) return;
        try
        {
            var all = accounts();
            var found = await Task.Run(() => WithAsked(backend.Agents(all, closed.Token)), closed.Token);
            if (closed.IsCancellationRequested) return;
            var why = await Task.Run(() => WhyNotSay(found), closed.Token);
            if (closed.IsCancellationRequested) return;
            reach = why;
            Show(found);
            var left = await Task.Run(() => Left.Read(all), closed.Token);
            if (closed.IsCancellationRequested) return;
            Left.Show(left);
            // It reads many records the first time, and the list needn't wait for that.
            _ = Stopped.FollowAsync(found, closed.Token);
            await FollowAsync();
        }
        catch (OperationCanceledException) { }
        // The next look can go well.
        catch (Exception e) { Status = App.Problem.Describe(e, Phrase.Of("The sessions couldn’t be read.")); }
    }

    private IReadOnlyList<Agent> last = [];

    /// Another clock was chosen.
    public void TimesChanged() { if (looked) Show(last); Left.Rewrite(); Stopped.Rewrite(); }

    /// The names were hidden, or can be seen again.
    public void NamesChanged()
    {
        Problem = HiddenNames.Said(Problem, "");
        if (looked) Show(last);
        Left.Rewrite();
        Stopped.Rewrite();
    }

    private void Show(IReadOnlyList<Agent> open)
    {
        last = open;
        Changing?.Invoke();
        var chosen = Selected;
        Messages.Listed(open);
        // One that is gone stays as long as something of the person's is with it. Another one must not come under what they are typing.
        var gone = Messages.All.Where(t => (t.IsInUse || chosen is { IsGone: true } && chosen.Agent.Key == t.Agent.Key) && open.All(a => a.Key != t.Agent.Key))
            .Select(t => t.Agent with { State = AgentState.Unknown, Since = null, WaitingFor = "", Process = 0, Terminal = 0, Server = 0, IsOnScreen = false, HasPlan = false, Steps = [], Use = null }).ToList();
        IReadOnlyList<Agent> agents = [.. open, .. gone];
        Messages.Shown(agents);
        // Of one program there is nothing to add up.
        var needs = open.GroupBy(a => a.Home).Where(g => g.Where(a => a.Use is not null).Select(UseWatch.RootOf).Distinct().Count() > 1).ToDictionary(g => g.Key, ProgramUse.Sum);
        for (var i = Rows.Count - 1; i >= 0; i--) if (agents.All(a => a.Key != Rows[i].Agent.Key)) Rows.RemoveAt(i);
        for (var i = 0; i < agents.Count; i++)
        {
            var at = i;
            while (at < Rows.Count && Rows[at].Agent.Key != agents[i].Key) at++;
            if (at == Rows.Count) Rows.Insert(i, new(agents[i]));
            else if (at != i) Rows.Move(at, i);
            bool Together(int one, int other) => one >= 0 && other < agents.Count && agents[one].State == agents[other].State && one >= open.Count == other >= open.Count;
            var many = Together(i - 1, i) ? 0 : Enumerable.Range(i, agents.Count - i).TakeWhile(n => Together(i, n)).Count();
            Rows[i].Show(agents[i], many, !Together(i, i + 1), now(), WarningOf(agents[i].Key), i >= open.Count, TakesMessages(agents[i]), i < open.Count ? needs.GetValueOrDefault(agents[i].Home) : null);
        }
        Selected = chosen is not null && Rows.Contains(chosen) ? chosen : Rows.FirstOrDefault();
        ShowChosen();
        HasChanged?.Invoke();

        var before = counts;
        counts = string.Join(Phrase.Comma, open.GroupBy(a => a.State).Select(g => (g.Key, g.Count()) switch
        {
            (AgentState.Waiting, var many) => Phrase.Count(many, $"1 waits for you", $"{Numbers.Count(many):count} wait for you"),
            (AgentState.Working, var many) => Phrase.Count(many, $"1 is working", $"{Numbers.Count(many):count} are working"),
            (AgentState.Idle, var many) => Phrase.Count(many, $"1 has finished", $"{Numbers.Count(many):count} have finished"),
            (_, var many) => Phrase.Count(many, $"1 unknown", $"{Numbers.Count(many):count} unknown", "sessions whose state isn’t known"),
        }));
        Status = counts.Length > 0 ? counts + "." : "";
        var first = !looked;
        looked = true;
        Changed(nameof(EmptyText));
        if (!first && counts != before) Told?.Invoke();
    }

    /// Shows it when it runs in a terminal of OmniGraft.
    public Func<Agent, bool> InTerminal { get; init; } = _ => false;

    public async Task GoAsync()
    {
        if (Selected?.Agent is not { } agent) return;
        // Otherwise the window of another one could come forward.
        if (!CanGo) { Problem = Phrase.Of("This session isn’t open any more, or has finished long ago."); return; }
        Problem = "";
        var shown = false;
        try { shown = InTerminal(agent) || await Task.Run(() => backend.ShowSession(agent)); }
        catch (Exception e) when (e is not OutOfMemoryException) { }
        if (!shown) Problem = agent is { Process: 0, Home.Provider: Provider.ChatGpt } ? Phrase.Of("It isn’t known which window this session of Codex is in, and more than one is open or none was found.") : Phrase.Of("Its window wasn’t found. It may run without one.");
    }

    public Func<string, bool> Confirm { get; set; } = _ => false;
    public async Task StopAsync()
    {
        if (Selected is not { Agent: { Process: > 0, Started: not null } agent } row) return;
        Problem = "";
        if (!Confirm($"{Phrase.Of($"Stop “{ChatModel.OneLine(row.Title, 60)}”?")}\n\n{Phrase.Of("It ends at once, with the commands it runs. What it was doing can be left half done. The conversation is kept, and you can resume it.")}")) return;
        var stopped = StopResult.Failed;
        try { stopped = await Task.Run(() => backend.StopSession(agent)); }
        catch (Exception e) when (e is not OutOfMemoryException) { }
        Problem = stopped switch
        {
            StopResult.Stopped => Phrase.Of("It was stopped."), StopResult.Gone => Phrase.Of("It had ended already."),
            StopResult.Around => Phrase.Of("OmniGraft was started from this session, so stopping it would end OmniGraft too. Close it in its own window."),
            _ => Phrase.Of("It couldn’t be stopped. Close it in its own window."),
        };
        await LookAsync();
    }

    /// Belongs to the app, so that nothing is forgotten when this window is closed.
    public AgentMessages Messages { get; init; } = new();
    private AgentTalk? Talk => Selected is { } row ? Messages.Find(row.Agent.Key) : null;

    /// Why each session of Claude Code can be sent nothing now, or "", by its key, for the accounts that have it turned on. Asked on another thread.
    public Func<IReadOnlyList<Agent>, IReadOnlyDictionary<string, string>> WhyNotSay { get; init; } = _ => new Dictionary<string, string>();
    public Func<Agent, string, Task<AgentMessage>> Say { get; init; } = (_, _) => throw new GraftException(Phrase.Of("Messages to Claude Code are turned off."));
    private IReadOnlyDictionary<string, string> reach = new Dictionary<string, string>();

    /// For Codex only the one on screen, because of others it isn't known where messages show.
    private bool TakesMessages(Agent agent) => agent.Home.Provider == Provider.Claude ? reach.ContainsKey(agent.Key) : agent is { Home.Provider: Provider.ChatGpt, IsOnScreen: true };
    private string? WhyNot(Agent agent) => agent.Home.Provider != Provider.Claude ? CodexMessage.WhyNot(agent)
        : reach.TryGetValue(agent.Key, out var why) ? why.Length > 0 ? why : null : Phrase.Of("OmniGraft can’t send anything to this session now.");
    private static bool IsClaude(Agent? agent) => agent?.Home.Provider == Provider.Claude;
    /// Said under the box.
    public string MessageNote => IsClaude(Selected?.Agent)
        ? Phrase.Of("Claude reads it as a message from another session, at the next step or when its turn is over, and may act on it with the rights this session has. It can’t answer a question or a permission. It uses this account.")
        : Phrase.Of("Codex starts on it when its turn is over, with the rights this session has. It uses this account.");
    /// Said in place of the box, where the app has no official way in.
    public string NoMessages => Selected?.Agent.Home.Provider switch
    {
        Provider.Antigravity => Phrase.Of("Antigravity has no official way to send a message to an open session or to answer its questions from outside. Write or answer in its own window."),
        Provider.Kimi => Phrase.Of("Kimi has no official way to send a message to an open session or to answer its questions from outside. Write or answer in its own window."),
        Provider.Grok => Phrase.Of("Grok has no official way to send a message to an open session or to answer its questions from outside. Write or answer in its own window."),
        _ => "",
    };
    public bool CanWrite => Selected?.Agent is { } agent && TakesMessages(agent);
    /// It stays for one that can take none just now, so that it doesn't go away under what is being typed or known.
    public bool HasMessages => Selected is { HadBox: true } or { IsGone: true } || Talk is not null;
    public string Message
    {
        get => Talk?.Draft ?? "";
        set
        {
            if (Selected is not { } row || value == Message) return;
            Messages.Of(row.Agent).Draft = value;
            ShowMessage();
        }
    }
    public const int LongestMessage = 8000;

    public bool CanTakeFiles(AgentRow? row) => row is { IsGone: false } && TakesMessages(row.Agent);

    /// Puts the places of files into the message for that session, as words of their own. Nothing is read or sent. Hands back where they end.
    public int AddFiles(AgentRow row, IReadOnlyList<string> files, int? at = null)
    {
        if (files.Count == 0 || !CanTakeFiles(row)) return at ?? 0;
        if (Selected != row) (Selected, at) = (row, null);
        var text = Message;
        var place = Math.Clamp(at ?? text.Length, 0, text.Length);
        var words = string.Join(" ", files.Select(f => f.Any(char.IsWhiteSpace) ? $"\"{f}\"" : f));
        if (place > 0 && !char.IsWhiteSpace(text[place - 1])) words = " " + words;
        if (place == text.Length || !char.IsWhiteSpace(text[place])) words += " ";
        var talk = Messages.Of(row.Agent);
        var fits = text.Length + words.Length <= LongestMessage;
        if (fits) (talk.Problem, talk.Draft) = ("", text.Insert(place, words));
        else talk.Problem = Phrase.Of("That is too much for one message, so nothing was added.");
        ShowMessage();
        return fits ? place + words.Length : place;
    }

    /// One at a time, because only when one was taken it is known what became of it. One of which nothing is known doesn't stand in the way for ever.
    public bool CanSend => !Messages.IsBusy && Talk is { Waiting: null } && !(Talk.Unsure is { Message: ClaudeMessage unsure } && !unsure.IsSilent(now())) && CanWrite && WhyNot(Selected!.Agent) is null && Message.Trim().Length > 0;
    public bool CanTakeBack => !Messages.IsBusy && Talk?.Waiting is { IsTaken: false, Message: CodexMessage };
    /// Said of the chosen session only.
    internal bool HasNews => Messages.All.Any(t => t.HasNews);
    /// What became of the last one, and why none can be sent.
    public string MessageStatus
    {
        get
        {
            if (Selected?.Agent is not { } agent || !HasMessages) return "";
            var talk = Talk;
            if (talk?.Doing is { Length: > 0 } doing) return doing;
            if (talk?.Problem is { Length: > 0 } problem) return HiddenNames.Said(problem, Phrase.Of("That didn’t work."));
            if (talk?.Waiting is { } waiting) return SaidOf(waiting, agent);
            var why = CanWrite ? WhyNot(agent) ?? "" : Message.Trim().Length > 0 ? Phrase.Of($"{Apps.ProgramName(agent.Home.Provider)} can take no message for this session now. What you wrote is kept until OmniGraft closes.") : "";
            return string.Join(" ", new[] { talk?.Sent is [.., var last] ? SaidOf(last, agent) : "", why }.Where(t => t.Length > 0));
        }
    }

    private string SaidOf(SentMessage sent, Agent agent)
    {
        var since = now() - (agent.State == AgentState.Idle && agent.Since > sent.At ? agent.Since.Value : sent.At);
        var problem = sent.Message.Problem;
        if (sent.Message is ClaudeMessage claude) return claude.State switch
        {
            MessageState.Waiting => agent.State == AgentState.Waiting ? Phrase.Of("Claude Code has it. Claude reads it after you have answered in its window.") : Phrase.Of("Claude Code has it, and Claude reads it at the next step or when this turn is over."),
            MessageState.Started => Phrase.Of("Claude has read your message."),
            MessageState.Held => Phrase.Of("Claude Code holds your message back, because of crossSessionInbound in its settings. Claude hasn’t seen it."),
            MessageState.Lost when claude.IsUnsure => Phrase.Of("It isn’t known whether Claude read your message, because its record is gone, the terminal shows another conversation now, or a hook dropped a message. Look there before you send it again."),
            MessageState.Lost when claude.IsDropped => Phrase.Of("Claude Code dropped your message before Claude read it. It is in the box again."),
            MessageState.Lost => Phrase.Of("The session ended before Claude read your message. It is in the box again."),
            _ => claude.IsSilent(now()) ? Phrase.Of("It was handed over, but Claude Code’s record doesn’t show it. Look in its window before you send it again.") : Phrase.Of("Handed over to Claude Code…"),
        };
        return sent.Message.State switch
        {
            MessageState.Waiting when sent.IsTaken => Phrase.Of("Codex doesn’t have it waiting any more."),
            MessageState.Waiting when !CanWrite => agent.Server > 0 && agent.State != AgentState.Idle
                ? Phrase.Of("It still waits. It isn’t known that a terminal shows this session, but Codex’s background server starts on it all the same when this turn is over.")
                : Phrase.Of("It still waits. Codex takes it when this conversation goes on."),
            // After a turn that was stopped, it takes none by itself.
            MessageState.Waiting => agent.State != AgentState.Idle ? Phrase.Of("Left for Codex, which takes it when this turn is over.") : since > TimeSpan.FromSeconds(30) ? Phrase.Of("It still waits. Codex takes it after the next thing you write there.") : Phrase.Of("Left for Codex."),
            MessageState.Started => Phrase.Of("Codex has started on your message."), MessageState.Answered => Phrase.Of("Codex has answered your message."),
            MessageState.Failed => Phrase.Of("Codex couldn’t answer, and didn’t keep your message.") + (problem.Length > 0 ? " " + Phrase.Of($"It says: {ChatModel.OneLine(problem, 160)}") : ""),
            MessageState.Stopped => Phrase.Of("Codex was stopped while it worked on your message."), MessageState.TakenBack => Phrase.Of("Taken back. Codex won’t get it."),
            MessageState.Lost => Phrase.Of("Your message can’t be found in Codex any more. Look in its terminal whether it came before you send it again."),
            _ => Phrase.Of("Left for Codex."),
        };
    }

    private void ShowChosen()
    {
        foreach (var name in new[] { nameof(CanGo), nameof(CanOpen), nameof(CanStop), nameof(NoMessages) }) Changed(name);
        LookAtClaims();
        ShowMessage();
    }
    private void ShowMessage() { foreach (var name in new[] { nameof(CanWrite), nameof(HasMessages), nameof(Message), nameof(CanSend), nameof(MessageStatus), nameof(MessageNote), nameof(CanTakeBack) }) Changed(name); }

    private async Task FollowAsync()
    {
        // Also those of sessions that aren't listed any more, because Codex can still take them.
        foreach (var talk in Messages.All.ToList())
            foreach (var its in talk.Sent.Where(m => !m.Message.IsOver).ToList())
            {
                var before = its.Message;
                var looked = await Task.Run(() => backend.LookAt(before));
                // It can have been taken back meanwhile.
                if (its.Message != before) continue;
                if (before is CodexMessage && before.State == MessageState.Waiting && (looked.State == MessageState.Unknown || its.IsTaken && looked.State == MessageState.Waiting))
                {
                    // Codex takes it out of its list a moment before it is in the record.
                    if (now() - (its.Missing ??= now()) < TimeSpan.FromSeconds(30)) continue;
                    looked = looked with { State = MessageState.Lost };
                }
                else its.Missing = null;
                if (looked == before) continue;
                its.Message = looked;
                if (looked.State == before.State) continue;
                talk.Problem = "";
                if (looked.State is MessageState.Failed or MessageState.Lost) talk.GiveBack(looked.Text);
            }
        ShowMessage();
    }

    public async Task SendAsync()
    {
        if (!CanSend || Selected?.Agent is not { } agent) return;
        var talk = Messages.Of(agent);
        var text = talk.Draft;
        // Out of the box at once, so that what is typed meanwhile stays apart and nothing is sent twice.
        (talk.Doing, talk.Problem, talk.Draft, Problem) = (Phrase.Of("Sending…"), "", "", "");
        ShowMessage();
        try
        {
            if (!IsClaude(agent) && await Task.Run(() => backend.MayBeUnseen(agent)))
            {
                if (closed.IsCancellationRequested || !Confirm($"{Phrase.Of("Codex has other conversations open here too, such as after /new, with helper agents or in its background server. If the terminal shows another one now, Codex starts on your message without you seeing it.")}\n\n{Phrase.Of("Send it all the same?")}")) { talk.GiveBack(text); return; }
                // It can have ended with a plan, or be closed, while that was asked. The reason shows by itself then.
                agent = Rows.FirstOrDefault(r => r.Agent.Key == agent.Key)?.Agent ?? talk.Agent;
                if (CodexMessage.WhyNot(agent) is not null) { talk.GiveBack(text); return; }
            }
            talk.Add(await Task.Run(() => IsClaude(agent) ? Say(agent, text) : backend.SendMessageAsync(agent, text)), now());
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            talk.GiveBack(text);
            talk.Problem = App.Problem.Describe(e, Phrase.Of($"{Apps.ProgramName(agent.Home.Provider)} didn’t take the message."));
        }
        finally
        {
            talk.Doing = "";
            ShowMessage();
        }
    }

    public async Task TakeBackAsync()
    {
        if (!CanTakeBack || Talk is not { Waiting: { Message: CodexMessage sent } its } talk) return;
        (talk.Doing, talk.Problem, Problem) = (Phrase.Of("Taking it back…"), "", "");
        ShowMessage();
        try
        {
            // When Codex has begun already, the next look tells. When none does for a while, it is lost.
            if (!await Task.Run(() => backend.TakeBackAsync(sent))) { its.IsTaken = true; return; }
            its.Message = sent with { State = MessageState.TakenBack };
            talk.GiveBack(sent.Text);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { talk.Problem = App.Problem.Describe(e, Phrase.Of("Codex didn’t give the message back.")); }
        finally
        {
            talk.Doing = "";
            ShowMessage();
        }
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

    internal static string NameOf(AgentState state) => state switch { AgentState.Waiting => Phrase.Of("Waiting for you"), AgentState.Working => Phrase.Of("Working", "a state"), AgentState.Idle => Phrase.Of("Finished", "a state"), _ => Phrase.Of("State unknown") };
    internal static string CacheOf(PromptCache? cache, DateTimeOffset now) => cache is null ? "" : !cache.IsKept(now) ? Phrase.Of("Its cached text has run out, so the next message costs more.")
        : cache.EndsSoon(now) ? Phrase.Of($"Its cached text runs out {Wording.In(cache.Until, now)}. After that, the next message costs more.") : Phrase.Of($"Its cached text runs out {Wording.In(cache.Until, now)}, if you write nothing.");

    internal static bool IsJustNow(TimeSpan time) => time.TotalMinutes < 1;
    internal static string LongOf(TimeSpan time) => IsJustNow(time) ? Phrase.Of("just now") : time.TotalHours < 1 ? Phrase.Of($"{time.Minutes} min") : time.TotalDays < 1 ? Phrase.Of($"{time.Hours} h {time.Minutes} min") : Phrase.Of($"{time.Days} d {time.Hours} h");
}
