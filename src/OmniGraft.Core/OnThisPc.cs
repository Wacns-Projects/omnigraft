using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace OmniGraft.Core;

/// <summary>What OmniGraft says to a program on this PC over a port. There is no way to name another PC here, so none of it can reach the internet.</summary>
internal static class OnThisPc
{
    /// Whether a program could listen there now.
    public static bool IsFree(int port)
    {
        using var its = new TcpListener(IPAddress.Loopback, port) { ExclusiveAddressUse = true };
        try { its.Start(); return true; }
        // Taken, or kept back by Windows.
        catch (SocketException) { return false; }
    }

    /// Asks for something with a token and waits until it was heard. False when nobody took it.
    public static bool Post(int port, string path, string token, TimeSpan wait)
    {
        try { return Task.Run(() => PostAsync(port, path, token, wait)).GetAwaiter().GetResult(); }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException) { return false; }
    }

    private static async Task<bool> PostAsync(int port, string path, string token, TimeSpan wait)
    {
        using var late = new CancellationTokenSource(wait);
        using var its = new TcpClient(AddressFamily.InterNetwork);
        await its.ConnectAsync(IPAddress.Loopback, port, late.Token);
        var stream = its.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"POST {path} HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nAuthorization: Bearer {token}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"), late.Token);
        return (await HeadAsync(stream, late.Token)).StartsWith("HTTP/1.1 2", StringComparison.Ordinal);
    }

    /// The first lines of a request or an answer, up to the empty one.
    internal static async Task<string> HeadAsync(NetworkStream stream, CancellationToken cancel)
    {
        var (all, read) = (new byte[8192], 0);
        while (read < all.Length && await stream.ReadAsync(all.AsMemory(read), cancel) is > 0 and var more)
        {
            read += more;
            if (all.AsSpan(0, read).IndexOf("\r\n\r\n"u8) >= 0) break;
        }
        return Encoding.ASCII.GetString(all, 0, read);
    }
}

/// <summary>An address on this PC that leads a browser once to another one with a secret in it. A browser gets its address on its command line, which
/// other programs of this person can read and some PCs log. By then this one leads nowhere any more.</summary>
internal sealed class OneTimeAddress : IDisposable
{
    private readonly TcpListener listener = new(IPAddress.Loopback, 0) { ExclusiveAddressUse = true };
    private readonly CancellationTokenSource ends;
    private readonly string path = "/" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16)), to;
    private int used;

    public string Address { get; }

    public OneTimeAddress(string to, TimeSpan lasts)
    {
        this.to = to;
        listener.Start();
        Address = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}{path}";
        ends = new(lasts);
        _ = ServeAsync(ends.Token);
    }

    private async Task ServeAsync(CancellationToken end)
    {
        try { while (true) _ = AnswerAsync(await listener.AcceptTcpClientAsync(end), end); }
        catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException) { }
        finally { listener.Stop(); }
    }

    /// Each on its own, as a browser can open a connection long before it asks for something.
    private async Task AnswerAsync(TcpClient client, CancellationToken end)
    {
        using var its = client;
        try
        {
            var stream = its.GetStream();
            var asked = (await OnThisPc.HeadAsync(stream, end)).Split('\r')[0].Split(' ');
            var isIt = asked is ["GET", var where, _] && where == path && Interlocked.Exchange(ref used, 1) == 0;
            // It isn't kept by the browser, nor told to the page.
            var said = isIt ? $"302 Found\r\nLocation: {to}\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer" : "404 Not Found";
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {said}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"), CancellationToken.None);
            if (!isIt) return;
            its.Client.Shutdown(SocketShutdown.Send);
            Dispose();
        }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
    }

    public void Dispose()
    {
        try { ends.Cancel(); }
        catch (ObjectDisposedException) { }
    }
}
