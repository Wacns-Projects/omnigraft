using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OmniGraft.Core;

[JsonConverter(typeof(JsonStringEnumConverter<ProxyUse>))]
public enum ProxyUse { Windows, None, Own }

/// <summary>What OmniGraft connects to the internet for by itself.</summary>
public enum InternetUse { Limits, Faults, Updates, Commands, Claude, Speech, Messages, Storage, Address, Tools, Services, Skills, Check }

/// <summary>One of them, as the person reads it. Hosts are those that are asked first; a download can lead on to another one.</summary>
public sealed record InternetPlace(InternetUse Use, IReadOnlyList<string> Hosts)
{
    /// In words, as a part of a sentence.
    public string What => Use switch
    {
        InternetUse.Limits => Phrase.Of("limits and usage"),
        InternetUse.Faults => Phrase.Of("faults of the services"),
        InternetUse.Updates => Phrase.Of("updates of OmniGraft"),
        InternetUse.Commands => Phrase.Of("newer versions of the commands"),
        InternetUse.Claude => Phrase.Of("a newer Claude for Windows"),
        InternetUse.Speech => Phrase.Of("the speech model"),
        InternetUse.Messages => Phrase.Of("limit notifications to a messaging service"),
        InternetUse.Storage => Phrase.Of("settings that your PCs share"),
        InternetUse.Address => Phrase.Of("your public address and the speed"),
        InternetUse.Tools => Phrase.Of("the test of a connected tool"),
        InternetUse.Services => Phrase.Of("models, test and balance of your API services"),
        InternetUse.Skills => Phrase.Of("skills that you look for on GitHub"),
        _ => Phrase.Of("the health check and the test of the connection"),
    };
}

/// <summary>OmniGraft makes no connection now. The message says why, and where to change it.</summary>
public sealed class OfflineException(string message) : GraftException(message);

/// <summary>What the person chose about the internet. Password is encrypted for this Windows account, and only for this address and name.</summary>
public sealed record InternetChoice
{
    public bool Offline { get; init; }
    public ProxyUse Proxy { get; init; }
    public string Address { get; init; } = "";
    public string Except { get; init; } = "";
    public string User { get; init; } = "";
    public string Password { get; init; } = "";
    /// The settings can't be read, or couldn't and nobody has chosen since, so nobody knows whether anything may be asked.
    public bool IsUnknown { get; init; }

    // Compared by the app, and so never in another language. Said has what is shown.
    public const string IsOffline = "OmniGraft is set to stay offline. You can change that in its settings, under Windows and updates.";
    public const string Unknown = "OmniGraft stays offline, because its settings couldn't be read. You can change that in its settings, under Windows and updates.";

    private const string CantUseProxy = "Your own proxy can't be used as it is set. Correct it in the settings of OmniGraft, under Windows and updates.";

    /// Why nothing is connected to, or null. With an own proxy that can't be used, nothing goes past it.
    public string? Refusal => IsUnknown ? Unknown : Offline ? IsOffline : Proxy != ProxyUse.Own ? null
        : OwnProxy.Read(Address).Problem is not null || OwnProxy.ProblemOfExceptions(Except) is not null ? CantUseProxy
        : Password.Length > 0 && ProxyPassword.Reveal(this) is null ? ProxyPassword.Unreadable : null;

    /// A Refusal in the language of the app.
    public static string Said(string refusal) => refusal switch
    {
        IsOffline => Phrase.Of("OmniGraft is set to stay offline. You can change that in its settings, under Windows and updates."),
        Unknown => Phrase.Of("OmniGraft stays offline, because its settings couldn't be read. You can change that in its settings, under Windows and updates."),
        CantUseProxy => Phrase.Of("Your own proxy can't be used as it is set. Correct it in the settings of OmniGraft, under Windows and updates."),
        ProxyPassword.Unreadable => Phrase.Of("The password of your proxy can't be read on this PC. Type it again in the settings of OmniGraft, under Windows and updates."),
        _ => refusal,
    };

    /// No name and no password, also not an encrypted one.
    public override string ToString() => $"{(Offline || IsUnknown ? "offline" : "online")}, proxy: {Proxy}";

    /// As saved in the settings of the app. Whoever has none is online, as at the beginning.
    /// <param name="wasThere">Its settings were there before, so a missing file says nothing: another program may be about to put it back.</param>
    public static InternetChoice In(string root, bool waits = true, bool wasThere = false)
    {
        try
        {
            var file = StrictJson.Read(Path.Combine(root, "settings.json"), 1 << 22, waits);
            if (file.ValueKind != JsonValueKind.Object) return new() { IsUnknown = true };
            string Text(string name) => file.TryGetProperty(name, out var its) && its.ValueKind == JsonValueKind.String ? its.GetString()! : "";
            var known = file.TryGetProperty(nameof(Offline), out var offline);
            return new()
            {
                IsUnknown = known && offline.ValueKind == JsonValueKind.Null, Offline = known && offline.ValueKind == JsonValueKind.True, Proxy = Enum.TryParse<ProxyUse>(Text("ProxyUse"), out var use) && Enum.IsDefined(use) ? use : ProxyUse.Windows,
                Address = Text("ProxyAddress"), Except = Text("ProxyExcept"), User = Text("ProxyUser"), Password = Text("ProxyPassword"),
            };
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return new() { IsUnknown = wasThere }; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException || StrictJson.IsDamage(e)) { return new() { IsUnknown = true }; }
    }
}

/// <summary>The password of the person's own proxy.</summary>
public static class ProxyPassword
{
    public const string Unreadable = "The password of your proxy can't be read on this PC. Type it again in the settings of OmniGraft, under Windows and updates.";

    // Somebody who changes only the address in the file doesn't get the password sent there.
    private static byte[] For(string address, string user) => Encoding.UTF8.GetBytes(string.Join('\n', "OmniGraft proxy", OwnProxy.Read(address).Its?.AbsoluteUri, user));

    public static string Hide(string password, string address, string user) =>
        password.Length == 0 ? "" : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(password), For(address, user), DataProtectionScope.CurrentUser));

    public static bool IsReadable(InternetChoice choice) => Reveal(choice) is not null;

    internal static string? Reveal(InternetChoice choice)
    {
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(choice.Password), For(choice.Address, choice.User), DataProtectionScope.CurrentUser)); }
        catch (Exception e) when (e is CryptographicException or FormatException) { return null; }
    }
}

/// <summary>A proxy with an address that the person typed, and the sites that are reached without it.</summary>
public sealed class OwnProxy(Uri its, IReadOnlyList<string> except, ICredentials? sign) : IWebProxy
{
    public ICredentials? Credentials { get => sign; set => throw new NotSupportedException(); }
    public Uri? GetProxy(Uri destination) => IsBypassed(destination) ? null : its;
    public bool IsBypassed(Uri host) => Excepts(except, host);
    public static bool Excepts(IReadOnlyList<string> except, Uri host) => except.Any(e => Fits(e, host.IdnHost));

    /// The address with everything it needs, or what is wrong with it. The words never repeat what was typed, as that can hold a password.
    public static (Uri? Its, string? Problem) Read(string typed)
    {
        var text = typed.Trim();
        if (text.Length == 0) return (null, Phrase.Of("Type the address of the proxy, such as proxy.example.com:8080."));
        if (!text.Contains("://")) text = "http://" + text;
        if (text.Contains('@')) return (null, Phrase.Of("Leave the name and the password out of the address. They have boxes of their own."));
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Host.Length == 0) return (null, Phrase.Of("This is no address of a proxy. It looks like proxy.example.com:8080."));
        if (uri.Scheme is not ("http" or "socks5")) return (null, Phrase.Of("Only http and socks5 proxies can be used."));
        if (uri.PathAndQuery.Length > 1 || uri.Fragment.Length > 0) return (null, Phrase.Of("Leave out what stands behind the port."));
        var end = text.TrimEnd('/');
        return !end.EndsWith($":{uri.Port}", StringComparison.Ordinal) || uri.Port <= 0 ? (null, Phrase.Of("Add the port at the end, such as :8080.")) : (uri, null);
    }

    /// As it is shown and saved.
    public static string Text(Uri its) => $"{its.Scheme}://{its.Authority}{(its.IsDefaultPort ? $":{its.Port}" : "")}";

    private static readonly char[] Between = [',', ';', ' ', '\t', '\r', '\n'];
    public static IReadOnlyList<string> Exceptions(string typed) => typed.Split(Between, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static string? ProblemOfExceptions(string typed) =>
        Exceptions(typed).Any(e => e.Any(c => !char.IsLetterOrDigit(c) && c is not ('.' or '-' or '*' or '_')) || e.Trim('*', '.').Length == 0 && e != "*")
            ? Phrase.Of("Write only the names of sites, such as example.com or *.example.com, with a comma between them.") : null;

    private static bool Fits(string pattern, string host)
    {
        // One that begins with a point stands for everything below it, as in other programs.
        var parts = (pattern.StartsWith('.') ? "*" + pattern : pattern).Split('*');
        if (parts.Length == 1) return host.Equals(parts[0], StringComparison.OrdinalIgnoreCase);
        if (!host.StartsWith(parts[0], StringComparison.OrdinalIgnoreCase) || !host.EndsWith(parts[^1], StringComparison.OrdinalIgnoreCase)) return false;
        var (at, end) = (parts[0].Length, host.Length - parts[^1].Length);
        foreach (var part in parts[1..^1])
        {
            var found = at <= end ? host.IndexOf(part, at, StringComparison.OrdinalIgnoreCase) : -1;
            if (found < 0 || found + part.Length > end) return false;
            at = found + part.Length;
        }
        return at <= end;
    }

    internal static OwnProxy Of(InternetChoice choice)
    {
        // Windows' own form of a name, for a proxy that asks for a sign-in of the company.
        var (domain, user) = choice.User.Split('\\', 2) is [var before, var after] ? (before, after) : ("", choice.User);
        return new(Read(choice.Address).Its!, Exceptions(choice.Except), choice.User.Length + choice.Password.Length == 0 ? null
            : new NetworkCredential(user, choice.Password.Length == 0 ? "" : ProxyPassword.Reveal(choice), domain));
    }
}

/// <summary>The one place through which OmniGraft connects to the internet. Nothing else in it may make a connection, which InternetPlacesTests looks after.</summary>
public static class Internet
{
    public static IReadOnlyList<InternetPlace> Places { get; } =
    [
        new(InternetUse.Limits, ["api.anthropic.com"]),
        new(InternetUse.Faults, ["status.claude.com", "status.openai.com", "status.moonshot.cn", "status.x.ai"]),
        new(InternetUse.Updates, ["github.com", "api.github.com"]),
        new(InternetUse.Commands, ["registry.npmjs.org", "downloads.claude.ai", "releases.openai.com", "antigravity-cli-auto-updater-974169037036.us-central1.run.app", "code.kimi.ai", "x.ai"]),
        new(InternetUse.Claude, ["claude.ai", "downloads.claude.ai"]),
        new(InternetUse.Speech, ["huggingface.co"]),
        // Only the one that the person set up. A server of ntfy can also be their own.
        new(InternetUse.Messages, ["ntfy.sh", "api.telegram.org", "discord.com", "hooks.slack.com"]),
        // Only the storage service that the person set up. This is a made-up name.
        new(InternetUse.Storage, ["cloud.example.com"]),
        new(InternetUse.Address, [PublicAddress.Host]),
        // Only the one that the person tests. This is a made-up name too.
        new(InternetUse.Tools, ["mcp.example.com"]),
        // Only those that the person added.
        new(InternetUse.Services, ["api.example.com"]),
        new(InternetUse.Skills, ["api.github.com", "raw.githubusercontent.com"]),
        new(InternetUse.Check, ["status.claude.com", "status.openai.com", "github.com"]),
    ];

    /// Asked before each connection. The app has its own settings in memory; everything else reads the file.
    public static Func<InternetChoice> Choice { get; set; } = () => InternetChoice.In(AccountStore.DefaultRoot);

    /// For what isn't a connection of its own, such as a command that connects.
    public static void Require() { if (Choice().Refusal is { } why) throw new OfflineException(InternetChoice.Said(why)); }

    /// Each request goes by what is chosen at that moment, also for a client that is kept.
    public static HttpMessageHandler Handler(InternetUse use, bool redirects = false, DecompressionMethods decompress = DecompressionMethods.None, TimeSpan? connect = null, Func<InternetChoice>? choice = null) =>
        new Way(use, choice ?? (() => Choice()), proxy =>
        {
            var its = new SocketsHttpHandler { UseCookies = false, AllowAutoRedirect = redirects, AutomaticDecompression = decompress };
            if (connect is { } most) its.ConnectTimeout = most;
            // As Windows has it is what .NET does by itself.
            if (proxy.Proxy != ProxyUse.Windows) (its.UseProxy, its.Proxy) = proxy.Proxy == ProxyUse.Own ? (true, OwnProxy.Of(proxy)) : (false, null);
            return its;
        });

    private sealed class Way(InternetUse use, Func<InternetChoice> choice, Func<InternetChoice, SocketsHttpHandler> make) : HttpMessageHandler
    {
        private readonly Lock gate = new();
        private InternetChoice? made;
        private HttpMessageInvoker? its;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            var now = choice();
            if (now.Refusal is { } why) throw new OfflineException(InternetChoice.Said(why));
            if (Places.All(p => p.Use != use)) throw new InvalidOperationException($"{use} is missing in the list of places.");
            HttpMessageInvoker to;
            lock (gate)
            {
                // Never one that was made for another proxy or password. What still runs through the last one may finish, and its connections close by themselves.
                if (its is null || now != made) (made, its) = (now, new(make(now)));
                to = its;
            }
            return to.SendAsync(request, cancel);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) its?.Dispose();
            base.Dispose(disposing);
        }
    }
}
