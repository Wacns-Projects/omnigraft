using System.IO;
using System.IO.Pipes;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Where our programs that stay with sessions of Claude Code wait for messages. Each connection is one session, for as long as that is open.</summary>
internal sealed class SayPipe : IDisposable
{
    /// Windows allows a few more.
    private const int Most = 200;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(2), ToHandOver = TimeSpan.FromSeconds(10), Between = TimeSpan.FromMilliseconds(200);

    private sealed class Link(NamedPipeServerStream pipe, SayHello hello, string home, DateTimeOffset started)
    {
        public NamedPipeServerStream Pipe => pipe;
        public SayHello Hello => hello;
        public string Home => home;
        public DateTimeOffset Started => started;
        public SemaphoreSlim One { get; } = new(1);
        public (string Id, TaskCompletionSource<bool> Is)? Asked { get; set; }
    }

    private readonly string name, helper;
    private readonly Func<string, Task<(string? Home, bool IsOff)>> homeOf;
    private readonly CancellationTokenSource closed = new();
    private readonly Lock change = new();
    private readonly Dictionary<int, Link> links = [];
    private readonly HashSet<Task> open = [];

    /// HomeOf gives the folder of an account that has messages turned on, by its id. IsOff: it surely hasn't.
    public SayPipe(string name, string helper, Func<string, Task<(string? Home, bool IsOff)>> homeOf)
    {
        (this.name, this.helper, this.homeOf) = (name, helper, homeOf);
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
                await pipe.WaitForConnectionAsync(closed.Token);
                var its = pipe;
                pipe = null;
                lock (change)
                {
                    var task = Task.Run(() => ServeAsync(its));
                    open.Add(task);
                    task.ContinueWith(t => { lock (change) open.Remove(t); }, TaskScheduler.Default);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                try { await Task.Delay(Between, closed.Token); }
                catch (OperationCanceledException) { return; }
            }
            finally { pipe?.Dispose(); }
        }
    }

    private async Task ServeAsync(NamedPipeServerStream pipe)
    {
        using (pipe)
            try
            {
                byte[]? first;
                using (var limit = CancellationTokenSource.CreateLinkedTokenSource(closed.Token))
                {
                    limit.CancelAfter(Patience);
                    first = await HookCall.ReceiveAsync(pipe, limit.Token);
                }
                if (first is null || HookListen.ReadHello(first) is not { } hello || HookCall.CallerOf(pipe, helper) is not var (process, started)) return;
                var (home, isOff) = await homeOf(hello.Home);
                var session = home is null ? null : await ClaudeSession.FindAsync(home, process, started, closed.Token);
                // It can't be told just now, such as while somebody edits the settings. It asks again.
                if (home is null ? !isOff : session is null) return;
                // Turned off meanwhile, or the session isn't one to write to.
                if (home is null || session is not { IsInTerminal: true })
                {
                    await HookCall.SendAsync(pipe, HookListen.End, closed.Token);
                    // Closing earlier could take that away again.
                    await HookCall.ReceiveAsync(pipe, closed.Token).WaitAsync(Patience);
                    return;
                }
                var link = new Link(pipe, hello, home, started);
                lock (change) links[process] = link;
                try
                {
                    while (await HookCall.ReceiveAsync(pipe, closed.Token) is { } said)
                        if (HookListen.ReadAnswer(said) is var (id, written)) lock (change) if (link.Asked is { } asked && asked.Id == id) asked.Is.TrySetResult(written);
                }
                finally
                {
                    lock (change)
                    {
                        if (links.GetValueOrDefault(process) == link) links.Remove(process);
                        // It can have been handed over just before, so that isn't a no.
                        link.Asked?.Is.TrySetResult(true);
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException or ObjectDisposedException or InvalidOperationException or TimeoutException) { }
    }

    /// Whether that session can skip permissions, or null when none of our programs is with it.
    public ClaudeBypass? BypassOf(Agent agent) => LinkOf(agent)?.Hello.Bypass;

    private Link? LinkOf(Agent agent) { lock (change) return links.TryGetValue(agent.Process, out var link) && link.Started == agent.Started ? link : null; }

    /// False when it surely wasn't handed over.
    public async Task<bool> SayAsync(Agent agent, SayText text)
    {
        if (LinkOf(agent) is not { } link) return false;
        try { await link.One.WaitAsync(closed.Token); }
        catch (OperationCanceledException) { return false; }
        try
        {
            // It can show another conversation since, such as after /clear.
            if ((await ClaudeSession.FindAsync(link.Home, agent.Process, link.Started))?.Id != text.Session) return false;
            // Nothing was written so far, so this is a sure no.
            if (closed.IsCancellationRequested) return false;
            var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (change) link.Asked = (text.Id, answer);
            using var late = CancellationTokenSource.CreateLinkedTokenSource(closed.Token);
            late.CancelAfter(ToHandOver);
            try { await HookCall.SendAsync(link.Pipe, HookListen.Write(text), late.Token); }
            catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { return false; }
            // Without an answer in time it may have come all the same, and the record tells.
            catch (OperationCanceledException) { return true; }
            try { return await answer.Task.WaitAsync(late.Token); }
            catch (OperationCanceledException) { return true; }
        }
        finally
        {
            lock (change) link.Asked = null;
            link.One.Release();
        }
    }

    /// Ends our programs in the sessions of an account that has it turned off now.
    public async Task EndAsync(string id)
    {
        List<Link> its;
        lock (change) its = links.Values.Where(l => l.Hello.Home.Equals(id, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var link in its)
        {
            await link.One.WaitAsync();
            using var late = new CancellationTokenSource(Patience);
            try { await HookCall.SendAsync(link.Pipe, HookListen.End, late.Token); }
            catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException or InvalidOperationException) { }
            finally { link.One.Release(); }
        }
    }

    public void Dispose()
    {
        closed.Cancel();
        Task[] all;
        lock (change) all = [.. open];
        try { Task.WaitAll(all, Patience); } catch (AggregateException) { }
    }
}
