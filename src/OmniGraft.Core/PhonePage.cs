using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>A device that may see the limits. Only a hash of its key is kept.</summary>
public sealed record Phone(Guid Id, string Name, string Hash, DateTimeOffset Added, DateTimeOffset Seen);

/// <summary>The devices that were added, in phones.json.</summary>
public sealed class Phones(string root)
{
    public const string FileName = "phones.json";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    /// One for all, as the window and the page each have their own.
    private static readonly Lock gate = new();
    private string Place => Path.Combine(root, FileName);

    public IReadOnlyList<Phone> Load()
    {
        try
        {
            lock (gate)
            {
                if (Files.ReadIfThere(Place, new UTF8Encoding(false, throwOnInvalidBytes: true)) is not { } text) return [];
                return JsonSerializer.Deserialize<List<Phone>>(text, Json) is { } all && all.All(p => p is { Name: not null, Hash.Length: 64 }) ? all : throw new JsonException();
            }
        }
        catch (Exception e) when (e is JsonException or DecoderFallbackException or IOException or UnauthorizedAccessException)
        {
            throw new GraftException(Phrase.Of($"{Place} can’t be read, so no device sees anything. Fix it or move it aside."));
        }
    }

    public void Change(Func<IReadOnlyList<Phone>, IReadOnlyList<Phone>> how)
    {
        lock (gate)
            try { Files.WriteAtomic(Place, JsonSerializer.Serialize(how(Load()), Json)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of("The list of devices couldn’t be saved.") + " " + e.Message); }
    }
}

/// <summary>A small page with the limits for the person's own devices in the same network. It can only be read: no address of it changes anything but the one that adds a device.</summary>
public sealed class PhonePage(string root, Func<PcUsage> figures, Func<DateTimeOffset>? clock = null) : IDisposable
{
    public const int Port = 41830, MostPhones = 20;
    private static readonly TimeSpan CodeHolds = TimeSpan.FromMinutes(10), Patience = TimeSpan.FromSeconds(10);
    private const string Cookie = "omnigraft";
    private readonly Phones phones = new(root);
    private readonly SemaphoreSlim atOnce = new(16);
    private readonly Lock gate = new();
    private readonly CancellationTokenSource ends = new();
    private TcpListener? listener;
    private (string Code, DateTimeOffset Until)? open;
    private DateTimeOffset Now => (clock ?? (() => DateTimeOffset.Now))();

    /// A device was added. Not on the thread of the window.
    public event Action? Added;

    /// The port, which only tests choose.
    public int Listen(int port = Port)
    {
        listener = new(IPAddress.Any, port) { ExclusiveAddressUse = true };
        try { listener.Start(); }
        catch (SocketException) { throw new GraftException(Phrase.Of($"Another program uses port {$"{port}"} of this PC, so the page can’t be shown.")); }
        _ = ServeAsync(listener);
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    /// A new link for one device. The one before no longer works.
    public string Invite(string address, int port = Port)
    {
        const string letters = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var code = RandomNumberGenerator.GetString(letters, 24);
        lock (gate) open = (code, Now + CodeHolds);
        return $"http://{address}:{port}/pair/{code}";
    }

    public void EndInvitation() { lock (gate) open = null; }

    /// The addresses of this PC in the home network, the one with a way out of it first.
    public static IReadOnlyList<string> Addresses()
    {
        try
        {
            return [.. NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .Select(n => n.GetIPProperties()).OrderByDescending(p => p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork))
                .SelectMany(p => p.UnicastAddresses).Select(u => u.Address).Where(a => a.AddressFamily == AddressFamily.InterNetwork && IsNear(a) && !IPAddress.IsLoopback(a)).Select(a => $"{a}").Distinct()];
        }
        catch (NetworkInformationException) { return []; }
    }

    /// Only this PC and private networks, also when a router lets others in.
    internal static bool IsNear(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        return IPAddress.IsLoopback(address) || address.GetAddressBytes() is [10, _, _, _] or [172, >= 16 and < 32, _, _] or [192, 168, _, _];
    }

    private async Task ServeAsync(TcpListener its)
    {
        while (!ends.IsCancellationRequested)
        {
            TcpClient caller;
            try { caller = await its.AcceptTcpClientAsync(ends.Token); }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException) { return; }
            // One that gave up before it was answered.
            catch (SocketException) { continue; }
            if (caller.Client.RemoteEndPoint is not IPEndPoint from || !IsNear(from.Address) || !atOnce.Wait(0)) { caller.Dispose(); continue; }
            _ = Task.Run(async () => { try { await AnswerAsync(caller); } finally { caller.Dispose(); atOnce.Release(); } });
        }
    }

    private async Task AnswerAsync(TcpClient caller)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ends.Token);
        limit.CancelAfter(Patience);
        try
        {
            var stream = caller.GetStream();
            var (status, more, body) = Answer(await OnThisPc.HeadAsync(stream, limit.Token));
            var bytes = Encoding.UTF8.GetBytes(body);
            var head = $"HTTP/1.1 {status}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\n"
                + $"X-Content-Type-Options: nosniff\r\nContent-Security-Policy: default-src 'none'; style-src 'unsafe-inline'; form-action 'self'; frame-ancestors 'none'; base-uri 'none'\r\n{more}\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(head), limit.Token);
            await stream.WriteAsync(bytes, limit.Token);
        }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
    }

    internal (string Status, string More, string Body) Answer(string request)
    {
        var lines = request.Split("\r\n");
        if (lines[0].Split(' ') is not [var how, var path, ['H', 'T', 'T', 'P', ..]]) return ("400 Bad Request", "", "");
        string Header(string name) => lines.Skip(1).FirstOrDefault(l => l.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase)) is { } line ? line[(name.Length + 1)..].Trim() : "";
        try
        {
            if (path.StartsWith("/pair/", StringComparison.Ordinal))
            {
                if (how is not ("GET" or "POST")) return ("405 Method Not Allowed", "", "");
                // Only looking at a link, as a chat app does for a preview, adds nothing and doesn't use it up.
                if (!IsOpen(path[6..], use: how == "POST")) return ("403 Forbidden", "", Page(Phrase.Of("This link no longer works"), Paragraph(Phrase.Of("Each link adds one device and works for ten minutes. Make a new one in OmniGraft on your PC."))));
                if (how == "GET") return ("200 OK", "", Page(Phrase.Of("Show limits on this device"), $"{Paragraph(Phrase.Of($"This device will see the limits that OmniGraft knows on {Environment.MachineName}, as long as it is in the same network."))}<form method=post><button>{Safe(Phrase.Of("Add this device"))}</button></form>"));
                var key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
                var its = new Phone(Guid.NewGuid(), NameOf(Header("User-Agent")), HashOf(key), Now, Now);
                phones.Change(all => all.Count >= MostPhones ? throw new GraftException(Phrase.Of("There are too many devices. Remove one in OmniGraft first.")) : [.. all, its]);
                Added?.Invoke();
                return ("303 See Other", $"Location: /\r\nSet-Cookie: {Cookie}={key}; Path=/; Max-Age=31536000; HttpOnly; SameSite=Strict\r\n", "");
            }
            if (how != "GET") return ("405 Method Not Allowed", "", "");
            if (path != "/") return ("404 Not Found", "", "");
            var given = Header("Cookie").Split(';', StringSplitOptions.TrimEntries).FirstOrDefault(c => c.StartsWith(Cookie + "=", StringComparison.Ordinal))?[(Cookie.Length + 1)..];
            if (given is null || Known(given) is not { } phone) return ("403 Forbidden", "", Page(Phrase.Of("This device isn’t added"), Paragraph(Phrase.Of("In OmniGraft on your PC, open Usage and cost, then More, then On your phone."))));
            // Not with each look, as that would write the file every minute.
            if (Now - phone.Seen > TimeSpan.FromHours(1)) phones.Change(all => [.. all.Select(p => p.Id == phone.Id ? p with { Seen = Now } : p)]);
            return ("200 OK", "", Limits(figures(), Now));
        }
        catch (GraftException e) { return ("500 Internal Server Error", "", Page(Phrase.Of("The limits can’t be shown"), Paragraph(e.Message))); }
    }

    private bool IsOpen(string code, bool use)
    {
        lock (gate)
        {
            if (open is not { } its || its.Until < Now || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(code), Encoding.UTF8.GetBytes(its.Code))) return false;
            if (use) open = null;
            return true;
        }
    }

    private static string HashOf(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
    private Phone? Known(string key) => HashOf(key) is var hash ? phones.Load().FirstOrDefault(p => p.Hash == hash) : null;

    /// The device says what it is, so only words of our own are kept.
    internal static string NameOf(string agent) => agent switch
    {
        _ when agent.Contains("iPhone") => "iPhone", _ when agent.Contains("iPad") => "iPad", _ when agent.Contains("Android") => "Android",
        _ when agent.Contains("Macintosh") => "Mac", _ when agent.Contains("Windows") => "Windows", _ when agent.Contains("Linux") => "Linux", _ => Phrase.Of("Device"),
    };

    private static string Safe(string text) => WebUtility.HtmlEncode(text);
    private static string Paragraph(string text) => $"<p>{Safe(text)}</p>";

    internal static string Limits(PcUsage its, DateTimeOffset now)
    {
        var all = new StringBuilder();
        foreach (var account in its.Accounts.Where(a => a.Read is not null))
        {
            all.Append($"<section><h2>{Safe(Providers.Parse(account.App) is { } app ? Providers.Label(app) : account.App)} <span>{Safe(account.Name)}{(account.Plan is { Length: > 0 } plan ? Safe($", {plan}") : "")}</span></h2>");
            foreach (var limit in account.Limits)
            {
                // Rounded down, so a limit never looks better than it is.
                var left = (int)Math.Floor(limit.Left);
                all.Append($"<div class=l><b>{Safe(limit.Name)}</b><span>{Safe(Phrase.Of($"{MessageNumbers.Count(left)} % left"))}</span></div><div class=\"b{(left < 20 ? " low" : "")}\"><i style=\"width:{left}%\"></i></div>");
                if (limit.Resets is { } resets) all.Append($"<small>{Safe(Phrase.Of($"Resets {When(resets, now)}"))}</small>");
            }
            if (account.Limits.Count == 0) all.Append(Paragraph(Phrase.Of("Its limits have reset since they were read.")));
            all.Append($"<small>{Safe(Phrase.Of($"Read {When(account.Read!.Value, now)}"))}</small></section>");
        }
        return Page(Phrase.Of($"Limits on {its.Pc}"), all.Length > 0 ? all.ToString() : Paragraph(Phrase.Of("OmniGraft knows no limits yet.")), refreshes: true);
    }

    private static string When(DateTimeOffset at, DateTimeOffset now) => at.ToLocalTime() is var there && there.Date == now.ToLocalTime().Date ? there.ToString("t", CultureInfo.CurrentCulture) : there.ToString("ddd d MMM, ", CultureInfo.CurrentCulture) + there.ToString("t", CultureInfo.CurrentCulture);

    private static string Page(string title, string body, bool refreshes = false) => $$$"""
        <!doctype html><html><head><meta charset=utf-8><meta name=viewport content="width=device-width,initial-scale=1"><meta name=color-scheme content="light dark">{{{(refreshes ? "<meta http-equiv=refresh content=60>" : "")}}}
        <title>{{{Safe(title)}}}</title><style>
        :root{--back:#f3f3f3;--card:#fff;--ink:#1b1b1b;--quiet:#5c5c5c;--bar:#0f7b0f;--low:#c42b1c;--rail:#ddd}
        @media(prefers-color-scheme:dark){:root{--back:#202020;--card:#2b2b2b;--ink:#fff;--quiet:#c5c5c5;--bar:#6ccb5f;--low:#ff99a4;--rail:#454545}}
        body{margin:0 auto;max-width:34rem;padding:1.25rem 1rem 3rem;background:var(--back);color:var(--ink);font:1rem/1.45 system-ui,sans-serif}
        h1{font-size:1.4rem;margin:0 0 1rem}h2{font-size:1rem;margin:0 0 .5rem}h2 span,small{color:var(--quiet);font-weight:400}small{display:block;margin:.25rem 0 .6rem;font-size:.85rem}
        section{background:var(--card);border-radius:.5rem;padding:1rem;margin-bottom:.75rem}.l{display:flex;justify-content:space-between;gap:1rem;margin-top:.5rem}.l b{font-weight:600}
        .b{height:.5rem;border-radius:.25rem;background:var(--rail);margin-top:.3rem;overflow:hidden}.b i{display:block;height:100%;background:var(--bar)}.low i{background:var(--low)}
        button{font:inherit;font-weight:600;padding:.75rem 1.25rem;border:0;border-radius:.4rem;background:var(--ink);color:var(--back)}
        </style></head><body><h1>{{{Safe(title)}}}</h1>{{{body}}}</body></html>
        """;

    public void Dispose()
    {
        ends.Cancel();
        listener?.Stop();
    }
}
