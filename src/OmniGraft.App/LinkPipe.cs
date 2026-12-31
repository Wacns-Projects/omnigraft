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
    public LinkPipe(string name, Action<ChatLink> got, Action<ApiService>? offered = null) => _ = Task.Run(() => ListenAsync(name, got, offered, closed.Token));

    private static async Task ListenAsync(string name, Action<ChatLink> got, Action<ApiService>? offered, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(stop);
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
                limit.CancelAfter(Patience);
                var bytes = new byte[ServiceShare.LongestLink + 1];
                var read = 0;
                try { while (read < bytes.Length && await pipe.ReadAsync(bytes.AsMemory(read), limit.Token) is > 0 and var more) read += more; }
                // On a busy PC the end can come late. What is here already counts.
                catch (OperationCanceledException) when (read > 0) { }
                var said = Encoding.ASCII.GetString(bytes, 0, read);
                if (ChatLink.Parse(said) is { } link) got(link);
                else if (ServiceShare.FromLink(said) is { } its) offered?.Invoke(its);
            }
            // One that says nothing, or the name is taken. The next one may do better.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                try { await Task.Delay(200, stop); }
                catch (OperationCanceledException) { return; }
            }
        }
    }

    public static bool Send(string name, ChatLink link, TimeSpan wait) => Send(name, link.ToString(), wait);
    public static bool Send(string name, string link, TimeSpan wait)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", name, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(wait);
            pipe.Write(Encoding.ASCII.GetBytes(link));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or TimeoutException) { return false; }
    }

    public void Dispose() => closed.Cancel();
}
