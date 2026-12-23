using System.IO.Pipes;
using System.Text;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>How a second copy hands a link to the one that runs. Only programs of the same Windows user can, and whatever arrives is checked again.</summary>
internal sealed class LinkPipe : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(2);
    private readonly CancellationTokenSource closed = new();

    /// Got is called on another thread.
    public LinkPipe(string name, Action<ChatLink> got) => _ = Task.Run(() => ListenAsync(name, got, closed.Token));

    private static async Task ListenAsync(string name, Action<ChatLink> got, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(stop);
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
                limit.CancelAfter(Patience);
                var bytes = new byte[ChatLink.Longest + 1];
                var read = await pipe.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, limit.Token);
                if (ChatLink.Parse(Encoding.ASCII.GetString(bytes, 0, read)) is { } link) got(link);
            }
            // One that says nothing, or the name is taken. The next one may do better.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                try { await Task.Delay(200, stop); }
                catch (OperationCanceledException) { return; }
            }
        }
    }

    public static bool Send(string name, ChatLink link, TimeSpan wait)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", name, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(wait);
            pipe.Write(Encoding.ASCII.GetBytes(link.ToString()));
            // Closed before the other side is ready for it, the link would be lost.
            return Task.Run(pipe.WaitForPipeDrain).Wait(wait);
        }
        catch (Exception e) when ((e is AggregateException { InnerException: { } inner } ? inner : e) is IOException or UnauthorizedAccessException or TimeoutException) { return false; }
    }

    public void Dispose() => closed.Cancel();
}
