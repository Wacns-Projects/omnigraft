using System.IO.Pipes;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A question, and the open session it comes from. IsOfApp: that runs in the Claude app.</summary>
internal sealed record Asked(HookRequest Request, int Process, bool IsOfApp);

/// <summary>Where the command of a hook asks. Each connection is one question, and only the one that asked gets its answer. A question lasts
/// as long as the session waits for it: answered there, ended or closed, it is gone here too. Whatever isn't sure is handed back.</summary>
internal sealed class AskPipe : IDisposable
{
    private const int Most = 16;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(2), Between = TimeSpan.FromMilliseconds(200);
    private readonly string name, helper;
    private readonly Func<string, Task<string?>> homeOf;
    private readonly Func<Asked, CancellationToken, Task<HookAnswer>> ask;
    private readonly CancellationTokenSource closed = new();
    private readonly Lock change = new();
    private readonly HashSet<Task> open = [];
    private CancellationTokenSource round = new();

    /// Another program has the name, so nothing can be asked here.
    public bool IsTaken { get; private set; }
    /// A question for this account couldn't be taken, and why. Called on another thread.
    public event Action<string, string>? Arrived;

    /// HomeOf gives the folder of an account that may ask, by its id. Ask is called on another thread, and its token ends with the question.
    public AskPipe(string name, string helper, Func<string, Task<string?>> homeOf, Func<Asked, CancellationToken, Task<HookAnswer>> ask)
    {
        (this.name, this.helper, this.homeOf, this.ask) = (name, helper, homeOf, ask);
        _ = Task.Run(ListenAsync);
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
            try
            {
                byte[]? bytes;
                using (var limit = CancellationTokenSource.CreateLinkedTokenSource(stop))
                {
                    limit.CancelAfter(Patience);
                    bytes = await HookCall.ReceiveAsync(pipe, limit.Token);
                }
                if (bytes is null || HookCall.ReadRequest(bytes) is not { } request) return;
                // Says nothing more, so this ends when the command does.
                var ended = EndOfAsync(pipe, gone);
                var answer = HookAnswer.None;
                try { answer = await AskAsync(pipe, request, gone); }
                catch (OperationCanceledException) { }
                using var last = new CancellationTokenSource(Patience);
                await HookCall.SendAsync(pipe, HookCall.Write(answer), last.Token);
                // Closing earlier could take the answer away again.
                await ended.WaitAsync(last.Token);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException or ObjectDisposedException or InvalidOperationException or TimeoutException) { }
    }

    private static async Task EndOfAsync(NamedPipeServerStream pipe, CancellationTokenSource gone)
    {
        try { _ = await pipe.ReadAsync(new byte[1]); }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException or InvalidOperationException) { }
        try { gone.Cancel(); } catch (ObjectDisposedException) { }
    }

    private async Task<HookAnswer> AskAsync(NamedPipeServerStream pipe, HookRequest request, CancellationTokenSource gone)
    {
        HookAnswer Back(string why) { Arrived?.Invoke(request.Home, why); return HookAnswer.None; }
        if (await homeOf(request.Home) is not { } home) return HookAnswer.None;
        if (HookCall.CallerOf(pipe, helper) is not var (process, started)) return Back("It didn’t come from Claude Code itself.");
        ClaudeSession? Now() => ClaudeSession.Of(home, process, started) is { } its && its.Id == request.Session && its.Waits ? its : null;
        // It is written a moment before the hook is called. One that never waits, as in a script, would only be held up.
        var session = Now();
        for (var until = DateTime.UtcNow + Patience; session is null && DateTime.UtcNow < until; session = Now()) await Task.Delay(Between, gone.Token);
        if (session is null) return Back("Claude Code wasn’t waiting for an answer.");

        _ = WatchAsync(() => Now() == session, gone);
        var answer = await ask(new(request, process, session.Value.IsOfApp), gone.Token);
        // Answered there meanwhile. Claude Code would ignore this one, and it can't be meant for the next question.
        return gone.IsCancellationRequested || Now() != session ? HookAnswer.None : answer;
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
    }
}
