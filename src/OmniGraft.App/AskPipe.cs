using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A question, and the open session it comes from. IsOfApp: that runs in the Claude app.</summary>
internal sealed record Asked(HookRequest Request, int Process, bool IsOfApp)
{
    /// For Codex, and for helper agents: when it stops waiting and goes on by itself.
    public DateTimeOffset? Until { get; init; }
    /// What became of the person's answer: "" when Codex got it, otherwise why it didn't, in words.
    public Task<string> Outcome { get; init; } = Task.FromResult("");
}

/// <summary>Where the command of a hook asks. Each connection is one question, and only the one that asked gets its answer. A question lasts
/// as long as the session waits for it: answered there, ended or closed, it is gone here too. Codex shows its own question only when this one is
/// over. Whatever isn't sure is handed back.</summary>
internal sealed class AskPipe : IDisposable
{
    private const int Most = 16, MostKnown = 1000;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(2), Between = TimeSpan.FromMilliseconds(200);
    private readonly string name, helper;
    private readonly Func<HookRequest, Task<string?>> homeOf;
    private readonly Func<NamedPipeServerStream, string, string, bool> isCodex;
    private readonly Func<Asked, CancellationToken, Task<HookAnswer>> ask;
    private readonly CancellationTokenSource closed = new();
    private readonly Lock change = new();
    private readonly HashSet<Task> open = [];
    /// What Codex asked already, with the oldest first. Only in memory.
    private readonly OrderedDictionary<string, bool> known = [];
    private readonly Task listens;
    private CancellationTokenSource round = new();

    /// Another program has the name, so nothing can be asked here.
    public bool IsTaken { get; private set; }
    /// How long a session has to say that it waits. Tests on a slow PC need more.
    internal TimeSpan ToWait { get; init; } = Patience;
    /// This question couldn't be taken, and why. Called on another thread.
    public event Action<HookRequest, string>? Arrived;

    /// HomeOf gives the folder of the account that asks, if it may. Ask is called on another thread, and its token ends with the question.
    /// IsCodex says whether the Codex that runs this session called, and tests have their own.
    public AskPipe(string name, string helper, Func<HookRequest, Task<string?>> homeOf, Func<Asked, CancellationToken, Task<HookAnswer>> ask, Func<NamedPipeServerStream, string, string, bool>? isCodex = null)
    {
        (this.name, this.helper, this.homeOf, this.ask, this.isCodex) = (name, helper, homeOf, ask, isCodex ?? ((pipe, home, session) => HookCall.CodexOf(pipe, helper, home, session) is not null));
        listens = Task.Run(ListenAsync);
    }

    private async Task ListenAsync()
    {
        while (!closed.IsCancellationRequested)
        {
            NamedPipeServerStream? pipe = null;
            bool isFirst;
            lock (change) isFirst = open.Count == 0;
            try
            {
                pipe = new(name, PipeDirection.InOut, Most, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | (isFirst ? PipeOptions.FirstPipeInstance : 0));
                IsTaken = false;
                await pipe.WaitForConnectionAsync(closed.Token);
                var its = pipe;
                pipe = null;
                lock (change)
                {
                    var stop = round.Token;
                    var task = Task.Run(() => AnswerAsync(its, stop));
                    open.Add(task);
                    task.ContinueWith(t => { lock (change) open.Remove(t); }, TaskScheduler.Default);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                // All sixteen can be at work too, which passes.
                if (pipe is null && isFirst && e is not OperationCanceledException) IsTaken = true;
                try { await Task.Delay(Between, closed.Token); }
                catch (OperationCanceledException) { return; }
            }
            finally { pipe?.Dispose(); }
        }
    }

    private async Task AnswerAsync(NamedPipeServerStream pipe, CancellationToken stop)
    {
        using (pipe)
        using (var gone = CancellationTokenSource.CreateLinkedTokenSource(stop))
        {
            var outcome = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                byte[]? bytes;
                using (var limit = CancellationTokenSource.CreateLinkedTokenSource(stop))
                {
                    limit.CancelAfter(Patience);
                    bytes = await HookCall.ReceiveAsync(pipe, limit.Token);
                }
                if (bytes is null || HookCall.ReadRequest(bytes) is not { } request) return;
                var until = DateTimeOffset.UtcNow.AddSeconds(HookCall.CodexSeconds);
                // Says nothing more, so this ends when the command does.
                var ended = EndOfAsync(pipe, gone);
                var answer = HookAnswer.None;
                try { answer = request.Holds ? await HoldAsync(pipe, request, until, gone) : request.App == Provider.ChatGpt ? await AskCodexAsync(pipe, request, until, outcome, gone) : await AskAsync(pipe, request, gone); }
                catch (OperationCanceledException) { }
                using var last = new CancellationTokenSource(Patience);
                await HookCall.SendAsync(pipe, HookCall.Write(answer), last.Token);
                if (answer.Do != HookDecision.None) outcome.TrySetResult("");
                // Closing earlier could take the answer away again.
                await ended.WaitAsync(last.Token);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException or ObjectDisposedException or InvalidOperationException or TimeoutException) { }
            finally { outcome.TrySetResult(Phrase.Of("Codex had already gone on, so this answer wasn’t used.")); }
        }
    }

    private static async Task EndOfAsync(NamedPipeServerStream pipe, CancellationTokenSource gone)
    {
        try { _ = await pipe.ReadAsync(new byte[1]); }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException or InvalidOperationException) { }
        try { gone.Cancel(); } catch (ObjectDisposedException) { }
    }

    private async Task<HookAnswer> AskAsync(NamedPipeServerStream pipe, HookRequest request, CancellationTokenSource gone)
    {
        HookAnswer Back(string why) { Arrived?.Invoke(request, why); return HookAnswer.None; }
        if (await homeOf(request) is not { } home) return HookAnswer.None;
        if (HookCall.CallerOf(pipe, helper) is not var (process, started)) return Back(Phrase.Of("It didn’t come from Claude Code itself."));
        ClaudeSession? Now() => ClaudeSession.Of(home, process, started) is { } its && its.Id == request.Session && its.Waits ? its : null;
        // It is written a moment before the hook is called. One that never waits, as in a script, would only be held up.
        var session = Now();
        for (var until = DateTime.UtcNow + ToWait; session is null && DateTime.UtcNow < until; session = Now()) await Task.Delay(Between, gone.Token);
        if (session is null) return Back(Phrase.Of("Claude Code wasn’t waiting for an answer."));

        _ = WatchAsync(() => Now() == session, gone);
        var answer = await ask(new(request, process, session.Value.IsOfApp), gone.Token);
        // Answered there meanwhile. Claude Code would ignore this one, and it can't be meant for the next question.
        return gone.IsCancellationRequested || Now() != session ? HookAnswer.None : answer;
    }

    /// Before a helper agent starts. Without an answer in time it does, so nothing has to be sure here but who asks.
    private async Task<HookAnswer> HoldAsync(NamedPipeServerStream pipe, HookRequest request, DateTimeOffset until, CancellationTokenSource gone) =>
        HookCall.CallerOf(pipe, helper) is var (process, started) && await homeOf(request) is { } home
            // One that isn't known could be of the Claude app.
            ? await ask(new(request, process, request.App == Provider.Claude && ClaudeSession.Of(home, process, started)?.IsOfApp != false) { Until = until }, gone.Token) : HookAnswer.None;

    private async Task<HookAnswer> AskCodexAsync(NamedPipeServerStream pipe, HookRequest request, DateTimeOffset until, TaskCompletionSource<string> outcome, CancellationTokenSource gone)
    {
        HookAnswer Back(string why) { Arrived?.Invoke(request, why); return HookAnswer.None; }
        if (await homeOf(request) is not { } home) return HookAnswer.None;
        if (!isCodex(pipe, home, request.Session)) return Back(Phrase.Of("It didn’t come from the Codex that runs this session."));
        // A command that was allowed can ask for its own text again, and Codex asks again when it wants more rights, which it doesn't say.
        if (!IsNew(request)) return Back(Phrase.Of("Codex asked for the same again, perhaps with more rights."));
        if (await CodexTurn.WhyNotAsync(home, request, gone.Token) is { } why) return Back(why);
        var answer = await ask(new(request, 0, false) { Until = until, Outcome = outcome.Task }, gone.Token);
        if (gone.IsCancellationRequested || answer.Do == HookDecision.None) return HookAnswer.None;
        // A reviewer can have been turned on meanwhile, and this answer would skip it.
        if (CodexTurn.IsForPerson(home, request)) return answer;
        outcome.TrySetResult(Phrase.Of("An automatic reviewer decides in this session now, so this answer wasn’t used."));
        // It was shown, and its window says this.
        return HookAnswer.None;
    }

    /// The reason isn't compared, because whoever makes up a request can write another one. The same goes for how an id is written.
    private bool IsNew(HookRequest request)
    {
        var command = request.Input.GetProperty("command").GetString()!;
        if (request.Tool != "Bash") command = command.ReplaceLineEndings("\n").Trim();
        var who = (request.HelperId.Length > 0 ? request.HelperId : request.Session).ToLowerInvariant();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', request.Home.ToLowerInvariant(), who, request.Turn, request.Tool, command))));
        lock (change)
        {
            if (!known.TryAdd(hash, true)) return false;
            if (known.Count > MostKnown) known.RemoveAt(0);
            return true;
        }
    }

    private static async Task WatchAsync(Func<bool> isSame, CancellationTokenSource gone)
    {
        try
        {
            // Twice, because a file can't be read in the moment it is replaced.
            for (var missed = 0; missed < 2; missed = isSame() ? 0 : missed + 1) await Task.Delay(Between, gone.Token);
            gone.Cancel();
        }
        catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException) { }
    }

    /// Hands back whatever is open now, and waits a moment until the commands have ended. An update couldn't replace them otherwise.
    public void HandBack()
    {
        CancellationTokenSource old;
        Task[] all;
        lock (change) { (old, round) = (round, new()); all = [.. open]; }
        old.Cancel();
        try { Task.WaitAll(all, Patience); } catch (AggregateException) { }
    }

    public void Dispose()
    {
        closed.Cancel();
        HandBack();
        // The name is free only then, and the next one couldn't have it before.
        try { listens.Wait(Patience); } catch (AggregateException) { }
    }
}
