using System.Text.Json;
using System.Text.Json.Nodes;

namespace OmniGraft.Core;

/// <summary>What happens in a conversation that OmniGraft itself holds with an agent. They come in order, from a thread of their own.</summary>
public abstract record LiveEvent;
/// <summary>Its ID, which another look or another start finds it by.</summary>
public sealed record LiveNamed(string Session) : LiveEvent;
/// <summary>What can be chosen now, and what is.</summary>
public sealed record LiveOffer(IReadOnlyList<LiveChoice> Choices) : LiveEvent;
/// <summary>The agent works, also when nobody wrote anything, such as after a task in the background.</summary>
public sealed record LiveBegan : LiveEvent;
/// <summary>A part of a reply or a thought. IsWhole takes the place of all parts with the same Id.</summary>
public sealed record LiveSaid(string Id, StepKind Kind, string Text, bool IsWhole) : LiveEvent;
/// <summary>A command, a change or what came of one. One with the same Call and Kind takes the place of the earlier one.</summary>
public sealed record LiveStep(ChatStep Step) : LiveEvent;
public sealed record LiveAsked(LiveQuestion Question) : LiveEvent;
/// <summary>It needs no answer any more.</summary>
public sealed record LiveUnasked(string Id) : LiveEvent;
/// <summary>How full the conversation is. Room is 0 when nobody said how much fits.</summary>
public sealed record LiveFilled(long Tokens, long Room) : LiveEvent;
public sealed record LiveEnded(LiveEnd How, string Say = "") : LiveEvent;
/// <summary>The command is gone. Say is why, or "" when it was closed here.</summary>
public sealed record LiveClosed(string Say) : LiveEvent;

public enum LiveEnd { Done, Stopped, Failed }
public enum LiveChoiceKind { Model, Thinking }
/// <summary>What the agent may do without a question. None of them lets it do everything.</summary>
public enum LiveMode { Ask, Edits, ReadOnly }

public sealed record LiveOption(string Id, string Name, string About = "");
public sealed record LiveChoice(LiveChoiceKind Kind, string Now, IReadOnlyList<LiveOption> Options);

/// <summary>Allow is for this once, AllowMore for more than that, in the words of Name.</summary>
public enum LiveAnswerKind { Allow, AllowMore, Deny }
public sealed record LiveAnswer(string Id, LiveAnswerKind Kind, string Name = "");

/// <summary>What the agent wants to do. Input is exactly what it gave, by name. IsForPerson: it isn't a permission but a question, whose answers go by the words.</summary>
public sealed record LiveQuestion(string Id, string Tool, JsonElement Input, IReadOnlyList<LiveAnswer> Answers)
{
    public string Folder { get; init; } = "";
    /// In the agent's own words.
    public string Reason { get; init; } = "";
    /// A helper agent asks.
    public bool IsOfHelper { get; init; }
    public bool IsForPerson => Tool == "AskUserQuestion";
}

/// <summary>How one begins.</summary>
/// <param name="Session">The conversation that goes on, or null for a new one.</param>
public sealed record LiveStart(Account Account, string Folder, LiveMode Mode = LiveMode.Ask, string? Session = null)
{
    /// It goes on as a new conversation, and the old one stays as it is.
    public bool AsCopy { get; init; }
    public string Model { get; init; } = "";
    public string Thinking { get; init; } = "";
    /// What the agent is told before all else.
    public string Instructions { get; init; } = "";
    /// What the folder brings along, such as CLAUDE.md, hooks and MCP servers, counts for Claude Code too. It wouldn't ask about that here.
    public bool TrustsFolder { get; init; }
    public string? Service { get; init; }
}

/// <summary>A conversation that is open now. Its events come in order, from any thread.</summary>
public interface ILiveChat : IAsyncDisposable
{
    string? Session { get; }
    bool IsWorking { get; }
    /// It is told the words that go along with a no.
    bool HearsWhy { get; }
    /// Returns when it was sent, not when it is answered. Pictures are files on this PC.
    Task SendAsync(string text, IReadOnlyList<string>? pictures = null);
    /// Asks it to stop. It can still say a word.
    Task StopAsync();
    /// Only once for each question, and only with an answer it offered. False when it needs none any more.
    Task<bool> AnswerAsync(string question, string answer, string say = "", IReadOnlyDictionary<string, string>? answers = null);
    Task ChooseAsync(LiveChoiceKind kind, string id);
}

/// <summary>A conversation with an agent through the app's own command, which signs in by itself and stays as its maker ships it. Anything it asks that isn't known is refused, and nothing is ever allowed without an answer of the person.</summary>
public abstract class LiveChat : ILiveChat
{
    public const int LongestText = 200_000;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);
    private readonly ILiveWire wire;
    private readonly CancellationTokenSource over = new();
    private readonly TaskCompletionSource closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Action<LiveEvent>? told;
    private int isClosing;

    private protected LiveChat(ILiveWire wire, LiveStart start) => (this.wire, Start) = (wire, start);

    protected LiveStart Start { get; }
    protected CancellationToken Over => over.Token;
    public string? Session { get; private set; }
    public bool IsWorking { get; private set; }
    public virtual bool HearsWhy => false;
    /// The person stopped it, which the apps report in words of their own.
    protected bool IsStopping { get; set; }

    /// Returns when it can be written to. What goes wrong here is thrown and closes it.
    public async Task BeginAsync(Action<LiveEvent> tell, TimeSpan timeout, CancellationToken cancel)
    {
        told = tell;
        _ = Task.Run(ReadAsync, CancellationToken.None);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel, over.Token);
        limit.CancelAfter(timeout);
        try { await OpenAsync(limit.Token); }
        catch (Exception e) when (e is OperationCanceledException or IOException or ObjectDisposedException)
        {
            var gone = over.IsCancellationRequested;
            await DisposeAsync();
            cancel.ThrowIfCancellationRequested();
            throw new GraftException(gone || e is not OperationCanceledException ? Said(wire.LastWords) : Phrase.Of($"{Label} didn’t answer in time, and was closed."));
        }
        catch { await DisposeAsync(); throw; }
    }

    protected string Label => Providers.Label(Start.Account.Provider);
    private string Said(string last) => last.Length > 0 ? last : Phrase.Of($"{Label} ended. Check in a terminal that this account is signed in.");

    protected abstract Task OpenAsync(CancellationToken cancel);
    /// Returns when it was sent, not when it is answered.
    protected abstract Task WriteAsync(string text, IReadOnlyList<string> pictures);
    protected abstract Task InterruptAsync();
    protected abstract Task ReplyAsync(LiveQuestion question, LiveAnswer answer, string say, IReadOnlyDictionary<string, string>? answers);
    public abstract Task ChooseAsync(LiveChoiceKind kind, string id);
    private protected abstract void Take(JsonElement line);

    /// <param name="pictures">Files on this PC.</param>
    public async Task SendAsync(string text, IReadOnlyList<string>? pictures = null)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new GraftException(Phrase.Of("Write what the agent should do."));
        if (text.Length > LongestText) throw new GraftException(Phrase.Count(LongestText, $"The text is too long. At most 1 letter fits.", $"The text is too long. At most {MessageNumbers.Count(LongestText):count} letters fit."));
        if (IsWorking) throw new GraftException(Phrase.Of($"{Label} is still at work."));
        (IsWorking, IsStopping) = (true, false);
        try { await WriteAsync(text, pictures ?? []); }
        catch (Exception e) { IsWorking = false; throw e is IOException or ObjectDisposedException ? new GraftException(Said(wire.LastWords)) : e; }
    }

    /// Asks it to stop. It can still say a word.
    public async Task StopAsync()
    {
        if (!IsWorking) return;
        IsStopping = true;
        foreach (var open in open.Values.ToList()) Unask(open.Id);
        try { await InterruptAsync(); }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { }
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, LiveQuestion> open = new();
    protected void Ask(LiveQuestion question) { open[question.Id] = question; Tell(new LiveAsked(question)); }
    protected void Unask(string id) { if (open.TryRemove(id, out _)) Tell(new LiveUnasked(id)); }

    /// Only once for each question, and only with an answer it offered. False when it needs none any more.
    /// <param name="say">What the agent is told with a no.</param>
    public async Task<bool> AnswerAsync(string question, string answer, string say = "", IReadOnlyDictionary<string, string>? answers = null)
    {
        if (!open.TryGetValue(question, out var its) || its.Answers.FirstOrDefault(a => a.Id == answer) is not { } chosen || !open.TryRemove(question, out _)) return false;
        try { await ReplyAsync(its, chosen, say, answers); }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { return false; }
        return true;
    }

    private readonly Lock telling = new();

    /// What takes it must not wait for another thread.
    protected void Tell(LiveEvent its)
    {
        lock (telling)
        {
            switch (its)
            {
                case LiveNamed named when named.Session == Session: return;
                case LiveNamed named: Session = named.Session; break;
                case LiveBegan: IsWorking = true; break;
                case LiveEnded: (IsWorking, IsStopping) = (false, false); break;
            }
            told?.Invoke(its);
        }
    }

    protected Task PutAsync(JsonObject line) => wire.WriteAsync(line.ToJsonString(), over.Token);

    private async Task ReadAsync()
    {
        try
        {
            while (await wire.ReadAsync(over.Token) is { } line)
            {
                // Some print a word of their own in between.
                if (!line.StartsWith('{')) continue;
                JsonElement its;
                try { using var read = JsonDocument.Parse(line); its = read.RootElement.Clone(); }
                catch (JsonException) { continue; }
                // One odd message must not take the conversation along.
                try { Take(its); }
                catch (Exception e) when (e is InvalidOperationException or ArgumentException or FormatException or KeyNotFoundException or JsonException) { }
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException) { }
        finally
        {
            var wasHere = Volatile.Read(ref isClosing) != 0;
            over.Cancel();
            foreach (var id in open.Keys) Unask(id);
            if (IsWorking) Tell(new LiveEnded(wasHere ? LiveEnd.Stopped : LiveEnd.Failed));
            Tell(new LiveClosed(wasHere ? "" : Said(wire.LastWords)));
            wire.Dispose();
            closed.TrySetResult();
        }
    }

    /// Politely first. What still runs then ends with all it started.
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref isClosing, 1) == 0)
        {
            try { if (IsWorking) await StopAsync().WaitAsync(TimeSpan.FromSeconds(1)); } catch (Exception e) when (e is TimeoutException or OperationCanceledException) { }
            wire.End();
            try { await closed.Task.WaitAsync(Patience); }
            catch (TimeoutException) { wire.Dispose(); over.Cancel(); }
        }
        // Nobody reads it when it couldn't begin.
        if (told is not null) await closed.Task.WaitAsync(Patience).ContinueWith(_ => { }, TaskScheduler.Default);
        GC.SuppressFinalize(this);
    }

    private protected static ChatStep New(StepKind kind, string name, string text, string call = "") => new(kind, DateTimeOffset.Now, name, text, default) { Call = call };
    protected static JsonElement Element(JsonNode node) => JsonSerializer.SerializeToElement(node);
    protected static JsonNode? Node(JsonElement? its) => its is { } value ? JsonNode.Parse(value.GetRawText()) : null;
}

/// <summary>Lines to and from a command. ReadAsync gives null when it is over.</summary>
internal interface ILiveWire : IDisposable
{
    Task<string?> ReadAsync(CancellationToken cancel);
    Task WriteAsync(string line, CancellationToken cancel);
    /// Nothing more will be written, which ends the command.
    void End();
    /// What it said last beside the lines, for why it ended.
    string LastWords { get; }
}
