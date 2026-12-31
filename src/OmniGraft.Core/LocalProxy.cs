using System.Net;
using System.Net.Sockets;
using System.Text;

namespace OmniGraft.Core;

/// <summary>The proxy that one account goes through: its app and its command, never OmniGraft itself. Only http, as the commands know no other.</summary>
public static class LocalProxy
{
    /// Where the usual programs listen: Clash and Mihomo, v2rayN, sing-box, Privoxy, Squid, Fiddler, mitmproxy and Burp.
    internal static readonly int[] Usual = [7890, 7897, 10809, 10808, 2080, 1087, 8118, 3128, 8888, 8080];

    /// What is wrong with it, or null.
    public static string? Problem(string typed) => typed.Trim().Length == 0 ? null
        : OwnProxy.Read(typed) is var (its, why) && its is null ? why
        : its!.Scheme != "http" ? Phrase.Of("Only an http proxy works for an account, as the commands know no other. Most proxy programs offer one too.") : null;

    /// As it is saved.
    public static string Written(string typed) => typed.Trim().Length > 0 && OwnProxy.Read(typed).Its is { } its ? OwnProxy.Text(its) : "";

    /// Variables that the person set for the command themself come first.
    internal static LaunchPlan With(LaunchPlan plan, Account account, AccountStarts starts)
    {
        if (Of(account, starts) is not { Length: > 0 } proxy) return plan;
        var all = new Dictionary<string, string?>(plan.Environment, StringComparer.OrdinalIgnoreCase);
        foreach (var name in new[] { "HTTPS_PROXY", "HTTP_PROXY" }) if (all.GetValueOrDefault(name) is null) all[name] = proxy;
        // What runs on this PC, such as a server that the command starts itself.
        if (all.GetValueOrDefault("NO_PROXY") is null) all["NO_PROXY"] = "localhost,127.0.0.1,::1";
        return plan with { Environment = all };
    }

    /// The apps are made with Chromium, which has an option for it. Some of what they start takes the variables instead.
    internal static LaunchPlan WithApp(LaunchPlan plan, Account account, AccountStarts starts) =>
        Of(account, starts) is not { Length: > 0 } proxy ? plan : With(plan, account, starts) with { Arguments = [.. plan.Arguments, $"--proxy-server={proxy}"] };

    /// While it can't be read, nothing starts: going without could show an address that the person wants to keep to themself.
    private static string Of(Account account, AccountStarts starts) => starts.Look(account).Proxy;

    /// The proxies that answer on this PC. Nothing leaves it.
    public static async Task<IReadOnlyList<string>> FindAsync(CancellationToken cancel) => await FindAsync(Usual, cancel);

    internal static async Task<IReadOnlyList<string>> FindAsync(IReadOnlyList<int> ports, CancellationToken cancel) =>
        [.. (await Task.WhenAll(ports.Select(async p => await AnswersAsync(p, cancel) ? $"http://127.0.0.1:{p}" : null))).OfType<string>()];

    /// It is asked for a way to a port of this PC where nothing listens. A proxy says yes, or that it couldn't. A web server doesn't know the question.
    private static async Task<bool> AnswersAsync(int port, CancellationToken cancel)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            using var its = new TcpClient(AddressFamily.InterNetwork);
            await its.ConnectAsync(IPAddress.Loopback, port, limit.Token);
            var stream = its.GetStream();
            await stream.WriteAsync("CONNECT 127.0.0.1:9 HTTP/1.1\r\nHost: 127.0.0.1:9\r\n\r\n"u8.ToArray(), limit.Token);
            var head = new byte[12];
            await stream.ReadExactlyAsync(head, limit.Token);
            return Encoding.ASCII.GetString(head) is var said && said.StartsWith("HTTP/1.") && said[9..] is ("200" or "403" or "407" or "500" or "502" or "503" or "504");
        }
        catch (Exception e) when (e is SocketException or IOException || e is OperationCanceledException && !cancel.IsCancellationRequested) { return false; }
    }
}
