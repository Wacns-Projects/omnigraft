using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>How the command of one account starts from OmniGraft.</summary>
public sealed record AccountStart
{
    /// Where its terminal opens, or "" for the person's own folder.
    public string Folder { get; init; } = "";
    /// As typed, on one line.
    public string Options { get; init; } = "";
    /// The key of a level of StartOptions, or "" for what is set in the command itself.
    public string Level { get; init; } = "";
    public IReadOnlyList<StartVariable> Variables { get; init; } = [];
    /// The http proxy that the app and the command of the account go through, or "".
    public string Proxy { get; init; } = "";
    /// The key of the only network the account is used on, or "" for any.
    public string Network { get; init; } = "";

    public bool IsEmpty => this is { Folder: "", Options: "", Level: "", Variables.Count: 0, Proxy: "", Network: "" };
}

/// <summary>What the person chose for the commands of their accounts, in starts.json. An older version would drop it from accounts.json with its next change.
/// Values of variables are encrypted for this Windows account. Nothing of it is exported.</summary>
public sealed class AccountStarts(string root)
{
    private sealed record SavedVariable(string Name, string Secret);
    private sealed record Entry(string App, string Account, DateTimeOffset Created, string Folder, string Options, string Level, IReadOnlyList<SavedVariable> Variables, string? Proxy = null, string? Network = null);
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private string Place => Path.Combine(root, "starts.json");
    /// Which API service each account uses.
    internal ApiServices Services { get; } = new(root);
    // With the date, or a new account in the folder of a removed one would get them.
    private static bool Is(Entry entry, Account account) => entry.App == Providers.Key(account.Provider)
        && entry.Account.Equals(account.DataDir ?? "", StringComparison.OrdinalIgnoreCase) && entry.Created.UtcTicks == account.Created.UtcTicks;

    /// While they can't be read, no account starts in a terminal.
    internal bool IsReadable()
    {
        try { Read(); return true; }
        catch (GraftException) { return false; }
    }

    private List<Entry> Read()
    {
        try
        {
            var all = JsonSerializer.Deserialize<List<Entry>>(Files.Retry(() => File.ReadAllText(Place, new UTF8Encoding(false, throwOnInvalidBytes: true))), Json);
            return all is not null && all.All(e => e is { App: not null, Account: not null, Folder: not null, Options: not null, Level: not null, Variables: not null }
                && e.Variables.All(v => v is { Name: not null, Secret: not null })) ? all : throw new JsonException();
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return []; }
        // Without them a command could do more than the person allowed, so nothing starts as if there were none.
        catch (Exception e) when (e is JsonException or DecoderFallbackException or IOException or UnauthorizedAccessException)
        {
            throw new GraftException(Phrase.Of($"{Place} can’t be read. It holds the terminal options of your accounts, so fix it or move it aside."));
        }
    }

    /// Without the values of the variables.
    public AccountStart Look(Account account) => Of(account, _ => null);

    /// With them, only for the command itself.
    internal AccountStart Load(Account account) => Of(account, Reveal);

    private AccountStart Of(Account account, Func<SavedVariable, string?> value) => Read().FirstOrDefault(e => Is(e, account)) is not { } its ? new()
        : new() { Folder = its.Folder, Options = its.Options, Level = its.Level, Proxy = its.Proxy ?? "", Network = its.Network ?? "", Variables = [.. its.Variables.Select(v => new StartVariable(v.Name, value(v)))] };

    /// A variable without a value keeps the one it has. A folder and a level that stay as they were aren't judged again: the drive can be away for now,
    /// and the level can be from a newer version.
    public void Save(Account account, AccountStart start)
    {
        var all = Read();
        var before = all.FirstOrDefault(e => Is(e, account));
        if (start.Folder.Length > 0 && start.Folder != before?.Folder && StartFolder.Problem(start.Folder) is { } wrong) throw new GraftException($"{wrong} {Phrase.Of("Nothing was saved.")}");
        var level = start.Level == before?.Level && !StartOptions.IsKnown(account.Provider, start.Level) ? "" : start.Level;
        if (StartOptions.Of(account.Provider, start.Options, level).Problem is { } problem) throw new GraftException(problem);
        if (LocalProxy.Problem(start.Proxy) is { } odd) throw new GraftException(odd);
        if (start.Network.Length > 0 && start.Network != before?.Network && AccountNetwork.NameOf(start.Network) is null) throw new GraftException(Phrase.Of("This isn’t a network."));
        if (start.Variables.Count > StartVariables.Most) throw new GraftException(Phrase.Count(StartVariables.Most, $"At most 1 variable fits.", $"At most {StartVariables.Most:count} variables fit."));
        if (start.Variables.DistinctBy(v => v.Name, StringComparer.OrdinalIgnoreCase).Count() < start.Variables.Count) throw new GraftException(Phrase.Of("Two variables have the same name."));
        var old = before?.Variables ?? [];
        var variables = start.Variables.Select(v =>
        {
            if ((StartVariables.Problem(v.Name, account) ?? (v.Value is null ? null : StartVariables.ProblemOfValue(v.Value))) is { } why) throw new GraftException(why);
            return v.Value is not null ? new(v.Name, Hide(v.Value))
                : old.FirstOrDefault(o => o.Name.Equals(v.Name, StringComparison.OrdinalIgnoreCase)) ?? throw new GraftException(Phrase.Of($"{v.Name} has no value yet."));
        }).ToList();
        all.RemoveAll(e => Is(e, account));
        if (!start.IsEmpty) all.Add(new(Providers.Key(account.Provider), account.DataDir ?? "", account.Created, start.Folder, start.Options.Trim(), start.Level, variables, LocalProxy.Written(start.Proxy) is { Length: > 0 } proxy ? proxy : null, start.Network.Length > 0 ? start.Network : null));
        Files.WriteAtomic(Place, JsonSerializer.SerializeToUtf8Bytes(all, Json), isPrivate: true);
    }

    internal bool Has(Account account) => Read().Any(e => Is(e, account));

    /// For an account that is removed, as the values can be secrets.
    internal void Forget(Account account)
    {
        try
        {
            var all = Read();
            if (all.RemoveAll(e => Is(e, account)) > 0) Files.WriteAtomic(Place, JsonSerializer.SerializeToUtf8Bytes(all, Json), isPrivate: true);
        }
        // Then the account couldn't be removed either. No other one gets them.
        catch (Exception e) when (e is GraftException or IOException or UnauthorizedAccessException) { }
    }

    private static string Hide(string value) => Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value), null, DataProtectionScope.CurrentUser));

    private static string Reveal(SavedVariable variable)
    {
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(variable.Secret), null, DataProtectionScope.CurrentUser)); }
        catch (Exception e) when (e is CryptographicException or FormatException)
        {
            throw new GraftException(Phrase.Of($"The value of {variable.Name} can’t be read on this PC. Type it again under Terminal options of this account."));
        }
    }

    /// Whether the options belong to these arguments: a plain start, or one that goes on with a conversation. Whoever types other ones gets just those.
    internal static bool Fits(Provider app, IReadOnlyList<string> arguments) => arguments.Count == 0 || (app, arguments) switch
    {
        (Provider.Claude, ["--resume", _] or ["--resume", _, "--fork-session"]) => true,
        (Provider.ChatGpt, ["resume" or "fork", var id]) => ChatResume.IsId(id),
        (Provider.Antigravity, ["--conversation", _]) or (Provider.Kimi, ["--session", _]) or (Provider.Grok, ["--resume", _] or ["--resume", _, "--fork-session"]) => true,
        _ => false,
    };

    /// Behind the others, where no option can take the word of a command for its value.
    public static IReadOnlyList<string> Together(Provider app, IReadOnlyList<string> arguments, AccountStart start)
    {
        var options = StartOptions.Of(app, start.Options, start.Level);
        return options.Problem is { } problem ? throw new GraftException(Phrase.Of($"The terminal options of this account can’t be used. {problem}")) : [.. arguments, .. options.Arguments];
    }

    /// The command as it is run, written for PowerShell. Made by what makes the real one.
    public static string Preview(Account account, AccountStart start) => string.Join(' ', Launcher.ForTerminal(account, Together(account.Provider, [], start)).Prepend(Apps.CliName(account.Provider)).Select(a => Regex.IsMatch(a, @"^[A-Za-z0-9_\-./:\\=+]+\z") ? a : Commands.Quoted(a)));
}
