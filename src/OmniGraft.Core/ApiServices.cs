using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>A header that a service wants besides the key. Its value can be a secret.</summary>
public sealed record ServiceHeader(string Name, string Value)
{
    public override string ToString() => Name;
}

/// <summary>What a service is paid with. Only for the service itself, never shown again.</summary>
public sealed record ServiceSecret(string Key, IReadOnlyList<ServiceHeader> Headers)
{
    public static readonly ServiceSecret None = new("", []);
    public override string ToString() => "secret";
}

/// <summary>Where a service says what is left, and which field of the answer it is: “data.balance”, or two with “ - ” between them. The unit is a word such as USD, or a field too.</summary>
public sealed record ServiceBalance(string Address, string Field, string Unit);

/// <summary>An AI service with a key of its own, which Claude Code or Codex can use instead of the subscription. ClaudeAddress is without /v1 and OpenAiAddress with it, as those commands want them.</summary>
public sealed record ApiService
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Note { get; init; } = "";
    public string ClaudeAddress { get; init; } = "";
    public string OpenAiAddress { get; init; } = "";
    /// The key goes in x-api-key as well, for a service that doesn't take it as a token.
    public bool KeyInHeader { get; init; }
    /// What answers in Claude Code: at the start, and when it asks for one of its own names. Empty leaves it to the service.
    public string Model { get; init; } = "";
    public string Opus { get; init; } = "";
    public string Sonnet { get; init; } = "";
    public string Haiku { get; init; } = "";
    /// What answers in Codex, and how much it can take at once. 0 leaves it to Codex.
    public string CodexModel { get; init; } = "";
    public int Context { get; init; }
    /// The same service at other hosts, of which the fastest can be taken.
    public IReadOnlyList<string> OtherHosts { get; init; } = [];
    public ServiceBalance? Balance { get; init; }
    /// The names it gave last, and those the person doesn't want to see.
    public IReadOnlyList<string> Models { get; init; } = [];
    public IReadOnlyList<string> HiddenModels { get; init; } = [];
    /// Encrypted for this Windows account and these addresses.
    public string Secret { get; init; } = "";
    /// What a newer version saves here.
    [JsonExtensionData] public Dictionary<string, JsonElement>? More { get; init; }

    /// A file can leave out what is always there.
    [JsonIgnore] internal bool IsWhole => this is { Name: not null, Note: not null, ClaudeAddress: not null, OpenAiAddress: not null, Model: not null, Opus: not null, Sonnet: not null, Haiku: not null, CodexModel: not null, Secret: not null }
        && new[] { OtherHosts, Models, HiddenModels }.All(l => l is not null && l.All(w => w is not null)) && Balance is null or { Address: not null, Field: not null, Unit: not null };
    [JsonIgnore] public bool HasSecret => Secret.Length > 0;
    [JsonIgnore] public IReadOnlyList<string> Addresses => [.. new[] { ClaudeAddress, OpenAiAddress }.Where(a => a.Length > 0)];
    [JsonIgnore] public IReadOnlyList<string> ShownModels => [.. Models.Except(HiddenModels)];
    public override string ToString() => Name;

    /// Which commands can use it.
    public bool Fits(Provider app) => app switch
    {
        Provider.Claude => ClaudeAddress.Length > 0, Provider.ChatGpt or Provider.Grok => OpenAiAddress.Length > 0, Provider.Kimi => Addresses.Count > 0, _ => false,
    };

    /// The same at another host. Nothing else of the addresses changes.
    public ApiService At(string host)
    {
        if (!Uri.TryCreate(host, UriKind.Absolute, out var to)) return this;
        var from = Addresses.Select(a => new Uri(a)).First();
        string Moved(string address) => address.Length > 0 && new Uri(address) is var its && Origin(its) == Origin(from) ? Origin(to) + its.AbsolutePath.TrimEnd('/') : address;
        return this with { ClaudeAddress = Moved(ClaudeAddress), OpenAiAddress = Moved(OpenAiAddress), Balance = Balance is { } b ? b with { Address = Moved(b.Address) } : null, OtherHosts = [.. OtherHosts.Where(h => h != host).Prepend(Origin(from))] };
    }
    internal static string Origin(Uri address) => address.GetLeftPart(UriPartial.Authority);

    /// What is wrong with it, or null. Asked when it is saved and again at each use, as the file can be edited by hand.
    public string? Problem()
    {
        if (Name.Trim() is not { Length: > 0 and <= 60 } || Name.Any(char.IsControl)) return Phrase.Of("Give the service a name.");
        if (Addresses.Count == 0) return Phrase.Of("Type at least one address.");
        if (Addresses.Concat(OtherHosts).Append(Balance?.Address ?? "").Where(a => a.Length > 0).Select(ProblemOf).FirstOrDefault(p => p is not null) is { } wrong) return wrong;
        if (OtherHosts.Any(h => new Uri(h).AbsolutePath != "/")) return Phrase.Of("The other addresses are only the beginning, such as https://api.example.com.");
        var hosts = Addresses.Select(a => Origin(new(a))).ToHashSet();
        if (Balance is { } balance && (balance.Field.Length == 0 || !hosts.Contains(Origin(new(balance.Address))))) return Phrase.Of("The address for the balance has to be at the service itself, and it needs a field.");
        if (new[] { Model, Opus, Sonnet, Haiku, CodexModel }.Any(m => m.Length > 0 && !IsModel(m))) return Phrase.Of("A name of a model has only letters, digits and . _ - : / @ ~ + [ ].");
        return Context is < 0 or > 100_000_000 ? Phrase.Of("The context size is a number of tokens.") : null;
    }

    public static bool IsModel(string name) => Regex.IsMatch(name, @"^[A-Za-z0-9~@][A-Za-z0-9._\-:/@~+\[\]]{0,199}\z");

    /// They go into the line that starts Codex, so only what is plain there. Without https the key could be read on the way, so that is only for this PC and the own network.
    internal static string? ProblemOf(string address)
    {
        if (!Regex.IsMatch(address, @"^https?://[A-Za-z0-9.\-\[\]:]+(/[A-Za-z0-9._~\-/]*)?\z") || !Uri.TryCreate(address, UriKind.Absolute, out var its) || its.UserInfo.Length > 0)
            return Phrase.Of("An address begins with https:// and has no spaces, name or question mark in it.");
        return its.Scheme == Uri.UriSchemeHttps || IsNear(its) ? null : Phrase.Of("Without https, only an address on this PC or in your own network can be used, as others could read the key on the way.");
    }

    internal static bool IsNear(Uri address)
    {
        if (address.IsLoopback) return true;
        if (!IPAddress.TryParse(address.IdnHost, out var its)) return false;
        if (its.IsIPv6UniqueLocal || its.IsIPv6LinkLocal) return true;
        return its.GetAddressBytes() is [10, _, _, _] or [192, 168, _, _] or [172, >= 16 and <= 31, _, _] or [169, 254, _, _];
    }

    internal static string? ProblemOf(ServiceSecret its)
    {
        if (its.Key.Length > 4000 || its.Key.Any(c => c is <= ' ' or > '~')) return Phrase.Of("This key has a space or a sign that no key has.");
        if (its.Headers.Count > 10) return Phrase.Count(10, $"At most 1 header fits.", $"At most {MessageNumbers.Count(10):count} headers fit.");
        foreach (var header in its.Headers)
        {
            if (!Regex.IsMatch(header.Name, @"^[A-Za-z][A-Za-z0-9\-]{0,59}\z") || header.Value.Length is 0 or > 2000 || header.Value.Any(c => c is < ' ' or > '~')) return Phrase.Of("Write each header on its own line as Name: value.");
            if (header.Name.ToLowerInvariant() is "authorization" or "x-api-key" or "host" or "content-length" or "content-type" or "connection" or "cookie") return Phrase.Of($"{header.Name} is set by OmniGraft or the app itself. Put the key in its own box.");
        }
        return its.Headers.DistinctBy(h => h.Name.ToUpperInvariant()).Count() < its.Headers.Count ? Phrase.Of("Two headers have the same name.") : null;
    }

    /// As typed, one on each line. Null where a line isn't one.
    public static IReadOnlyList<ServiceHeader>? HeadersIn(string text)
    {
        var lines = text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Select(l => l.Split(':', 2)).ToList();
        return lines.Any(l => l.Length < 2) ? null : [.. lines.Select(l => new ServiceHeader(l[0].Trim(), l[1].Trim()))];
    }

    // Somebody who changes only an address in the file doesn't get the key sent there.
    private byte[] For() => Encoding.UTF8.GetBytes(string.Join('\n', Addresses.Select(a => Origin(new(a))).Concat(OtherHosts.Select(h => Origin(new(h)))).Distinct().Order(StringComparer.Ordinal).Prepend("OmniGraft service")));

    internal bool HasHostsOf(ApiService other) => For().AsSpan().SequenceEqual(other.For());

    internal ApiService With(ServiceSecret its) => this with
    {
        Secret = its is { Key.Length: 0, Headers.Count: 0 } ? "" : Convert.ToBase64String(ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(its), For(), DataProtectionScope.CurrentUser)),
    };

    internal ServiceSecret Reveal()
    {
        if (!HasSecret) return ServiceSecret.None;
        try
        {
            var its = JsonSerializer.Deserialize<ServiceSecret>(ProtectedData.Unprotect(Convert.FromBase64String(Secret), For(), DataProtectionScope.CurrentUser));
            if (its is { Key: not null, Headers: not null } && ProblemOf(its) is null) return its;
        }
        catch (Exception e) when (e is CryptographicException or FormatException or JsonException) { }
        throw new GraftException(Phrase.Of($"The key of {Name} can’t be read on this PC, or its address was changed. Type the key again, and its extra headers if it had any."));
    }
}

/// <summary>Which service the command of an account uses.</summary>
public sealed record ServiceUse(string App, string Account, DateTimeOffset Created, string Service);

/// <summary>Everything in services.json, in the order of the person.</summary>
public sealed record ServiceBook
{
    public IReadOnlyList<ApiService> Services { get; init; } = [];
    public IReadOnlyList<ServiceUse> Uses { get; init; } = [];
    [JsonExtensionData] public Dictionary<string, JsonElement>? More { get; init; }

    // With the date, or a new account in the folder of a removed one would get it.
    internal static bool Is(ServiceUse use, Account account) => use.App == Providers.Key(account.Provider)
        && use.Account.Equals(account.DataDir ?? "", StringComparison.OrdinalIgnoreCase) && use.Created.UtcTicks == account.Created.UtcTicks;
    public string? IdOf(Account account) => Uses.FirstOrDefault(u => Is(u, account))?.Service;
    public ApiService? Of(Account account) => IdOf(account) is { } id ? Services.FirstOrDefault(s => s.Id == id) : null;
    /// By its name or its ID.
    public ApiService? Named(string name) => Services.FirstOrDefault(s => s.Id == name) ?? Services.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
}

/// <summary>The AI services with a key of their own, in services.json beside accounts.json. The files of Claude Code, Codex and the others are never changed for them.</summary>
public sealed class ApiServices(string root)
{
    public const string FileName = "services.json";
    public const int Most = 50;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private static readonly Lock Gate = new();
    private string Place => Path.Combine(root, FileName);

    public ServiceBook Load() { lock (Gate) return Read(); }
    /// To hand it to the person, who enters it elsewhere.
    public string KeyOf(string id) => Load().Services.FirstOrDefault(s => s.Id == id)?.Reveal().Key ?? "";

    /// Without a secret it keeps the one it has, which counts only as long as the hosts stay the same.
    public ApiService Save(ApiService service, ServiceSecret? secret = null)
    {
        service = service with { Name = service.Name.Trim(), Note = service.Note.Trim(), ClaudeAddress = service.ClaudeAddress.Trim().TrimEnd('/'), OpenAiAddress = service.OpenAiAddress.Trim().TrimEnd('/'), OtherHosts = [.. service.OtherHosts.Select(h => h.Trim().TrimEnd('/'))] };
        if ((service.Problem() ?? (secret is null ? null : ApiService.ProblemOf(secret))) is { } wrong) throw new GraftException(wrong);
        lock (Gate)
        {
            var book = Read();
            if (book.Services.Any(s => s.Id != service.Id && s.Name.Equals(service.Name, StringComparison.OrdinalIgnoreCase))) throw new GraftException(Phrase.Of($"There is a service called {service.Name} already."));
            var before = book.Services.FirstOrDefault(s => s.Id == service.Id);
            if (before is null && book.Services.Count >= Most) throw new GraftException(Phrase.Count(Most, $"At most 1 service fits.", $"At most {MessageNumbers.Count(Most):count} services fit."));
            if (service.Id.Length == 0) service = service with { Id = Guid.NewGuid().ToString("N")[..8] };
            service = secret is not null ? service.With(secret) : service with { Secret = before?.Secret ?? "" };
            // The key isn't sent to a new address without a word.
            service.Reveal();
            Write(book with { Services = before is null ? [.. book.Services, service] : [.. book.Services.Select(s => s.Id == service.Id ? service : s)] });
            return service;
        }
    }

    /// Null keeps what is saved of it. That goes on to the same hosts only, so with another address both have to be typed again.
    public ApiService SaveParts(ApiService service, string? key, IReadOnlyList<ServiceHeader>? headers)
    {
        if (key is null && headers is null) return Save(service);
        var before = service.Id.Length == 0 ? null : Load().Services.FirstOrDefault(s => s.Id == service.Id);
        ServiceSecret old;
        try { old = before is null || key is not null && headers is not null ? ServiceSecret.None : before.Reveal(); }
        // With a new key it can be used again.
        catch (GraftException) when (key is not null) { old = ServiceSecret.None; }
        var kept = old with { Key = key is null ? old.Key : "", Headers = headers is null ? old.Headers : [] };
        if ((kept.Key.Length > 0 || kept.Headers.Count > 0) && service.Problem() is null && !service.HasHostsOf(before!)) throw new GraftException(Phrase.Of("The address is another one now. Type the key and the headers again, so that nothing goes there by mistake."));
        return Save(service, new(key ?? old.Key, headers ?? old.Headers));
    }

    /// The same one at another of its hosts, with its key.
    public ApiService Move(ApiService service, string host)
    {
        if (!service.OtherHosts.Contains(host)) throw new GraftException(Phrase.Of("This address isn’t one of the service."));
        return Save(service.At(host), service.Reveal());
    }

    public ApiService Copy(ApiService service)
    {
        var names = Load().Services.Select(s => s.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var name = Enumerable.Range(2, Most + 1).Select(i => $"{service.Name[..Math.Min(service.Name.Length, 55)]} {i}").First(n => !names.Contains(n));
        return Save(service with { Id = "", Name = name }, service.Reveal());
    }

    /// The accounts that use it go back to their own sign-in, which the person was told.
    public void Remove(string id) => Change(b => b with { Services = [.. b.Services.Where(s => s.Id != id)], Uses = [.. b.Uses.Where(u => u.Service != id)] });

    public void KeepModels(string id, IReadOnlyList<string> models) => Change(b => b with { Services = [.. b.Services.Select(s => s.Id == id ? s with { Models = models } : s)] });

    /// One place up or down.
    public void Shift(string id, int by) => Change(b =>
    {
        var all = b.Services.ToList();
        var (from, to) = (all.FindIndex(s => s.Id == id), all.FindIndex(s => s.Id == id) + by);
        if (from < 0 || to < 0 || to >= all.Count) return b;
        (all[from], all[to]) = (all[to], all[from]);
        return b with { Services = all };
    });

    /// Null goes back to the sign-in of the account.
    public void Use(Account account, string? id)
    {
        account.RefuseIfOnlyRead();
        Change(b =>
        {
            var others = b.Uses.Where(u => !ServiceBook.Is(u, account));
            if (id is null) return b with { Uses = [.. others] };
            var its = b.Services.FirstOrDefault(s => s.Id == id) ?? throw new GraftException(Phrase.Of("This service isn’t there any more."));
            if (ServiceStart.WhyNot(account, its) is { } why) throw new GraftException(why);
            return b with { Uses = [.. others, new(Providers.Key(account.Provider), account.DataDir ?? "", account.Created, id)] };
        });
    }

    internal bool Has(Account account) => Load().IdOf(account) is not null;
    internal void Forget(Account account)
    {
        try { if (Has(account)) Change(b => b with { Uses = [.. b.Uses.Where(u => !ServiceBook.Is(u, account))] }); }
        // Then no command starts with it either, and no other account gets it.
        catch (GraftException) { }
    }

    /// What the command of an account starts with: the one named for this time, or the one chosen for it. A choice that can't be followed is never the subscription instead.
    internal ApiService? For(Account account, string? once)
    {
        var book = Load();
        if (once is not null) return book.Named(once) ?? throw new GraftException(Phrase.Of($"There is no service called {once}."));
        return book.IdOf(account) is null ? null : book.Of(account) ?? throw new GraftException(Phrase.Of("The service chosen for this account isn’t there any more. Choose another one, or its own sign-in."));
    }

    private void Change(Func<ServiceBook, ServiceBook> change)
    {
        lock (Gate) { var now = Read(); var next = change(now); if (next != now) Write(next); }
    }

    private void Write(ServiceBook book)
    {
        try { Files.WriteAtomic(Place, JsonSerializer.SerializeToUtf8Bytes(book, Json), isPrivate: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of("The services couldn’t be saved.") + " " + e.Message); }
    }

    private ServiceBook Read()
    {
        try
        {
            if (Files.ReadIfThere(Place, new UTF8Encoding(false, throwOnInvalidBytes: true)) is not { } text) return new();
            var book = JsonSerializer.Deserialize<ServiceBook>(text, Json);
            return book is { Services: not null, Uses: not null } && book.Uses.All(u => u is { App: not null, Account: not null, Service: not null })
                && book.Services.All(s => s is { Id.Length: > 0, IsWhole: true } && s.Problem() is null) ? book : throw new JsonException();
        }
        catch (Exception e) when (e is JsonException or DecoderFallbackException or IOException or UnauthorizedAccessException or ArgumentException or UriFormatException)
        {
            throw new GraftException(Phrase.Of($"{Place} can’t be read. It holds your API services, so fix it or move it aside."));
        }
    }
}
