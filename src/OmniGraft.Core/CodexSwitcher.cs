using System.Diagnostics;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>Finds the accounts saved in Codex Account Switcher. Finding them reads only its list.
/// A saved login is brought over only when the person asks: OpenAI replaces a login when it renews,
/// so two tools that both go on using one would end up signing one of them out.</summary>
public static class CodexSwitcher
{
    /// Source is what an account made from this one remembers, so it is offered once.
    public sealed record Login(Provider Provider, string Name, string Source, string? AccountId = null, string? File = null, bool FromEmail = false);

    private sealed record Entry(string? Id, string? Provider, string? DisplayName, string? Email, string? AccountID);
    private sealed record State(List<Entry?>? Accounts, string? ActiveAccountID, string? ActiveAntigravityAccountID);

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    public static IReadOnlyList<Login> Find() => Find(Apps.Local);

    /// The active accounts are left out: they are the ones the default apps use.
    public static IReadOnlyList<Login> Find(string local)
    {
        var file = Path.Combine(local, "Codex Account Switcher", "accounts.json");
        State state;
        try { state = JsonSerializer.Deserialize<State>(File.ReadAllText(file), Json) ?? throw new JsonException(); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return []; }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            throw new GraftException(Phrase.Of($"Codex Account Switcher's list, {file}, can't be read. Open the Switcher to check it, then try again."));
        }
        var found = new List<Login>();
        foreach (var entry in state.Accounts ?? [])
        {
            if (entry is not { Id.Length: > 0 }) continue;
            // Lists from before the Switcher knew Antigravity name no provider.
            Provider? provider = entry.Provider switch
            {
                null or "codex" => Provider.ChatGpt,
                "antigravity" => Provider.Antigravity,
                _ => null,
            };
            var active = provider == Provider.Antigravity ? state.ActiveAntigravityAccountID : state.ActiveAccountID;
            if (provider is null || entry.Id.Equals(active, StringComparison.OrdinalIgnoreCase)) continue;
            var name = string.IsNullOrWhiteSpace(entry.DisplayName) ? entry.Email ?? "" : entry.DisplayName;
            var tellsEmail = SentNames.TellsEmail(name, entry.Email);
            // An address would make a long name that shows up in folders and shortcuts.
            name = name.Split('@')[0].Trim();
            found.Add(new(provider.Value, name.Length > 0 ? name : Providers.Key(provider.Value), "codex-switcher:" + entry.Id,
                entry.AccountID, LoginFile(Path.GetDirectoryName(file)!, provider.Value, entry.Id), tellsEmail));
        }
        return found;
    }

    // Antigravity logins are kept in another form than its app reads, so those need a sign-in.
    private static string? LoginFile(string folder, Provider provider, string id)
    {
        if (provider != Provider.ChatGpt || !Guid.TryParse(id, out _)) return null;
        var file = Path.Combine(folder, "accounts", id, "auth.json");
        return File.Exists(file) ? file : null;
    }

    public static bool IsRunning()
    {
        var all = Process.GetProcesses();
        try
        {
            return all.Any(p => p.ProcessName.Replace("-", "").Replace(" ", "").Contains("CodexAccountSwitcher", StringComparison.OrdinalIgnoreCase));
        }
        finally { foreach (var process in all) process.Dispose(); }
    }

    /// Gives an account the login the Switcher saved. The Switcher's own file is left as it is.
    public static void BringLogin(Login login, Account account, AccountStore store)
    {
        account.RefuseIfOnlyRead();
        if (login.Source.StartsWith("codex-switcher:", StringComparison.Ordinal) && IsRunning())
            throw new GraftException(Phrase.Of("Codex Account Switcher is running and could renew this login meanwhile. Quit it from its icon near the clock, then try again."));
        if (Running.Find(account) is not null)
            throw new GraftException(Phrase.Of($"“{account.Name}” is open. Quit it first, then try again."));
        BringLogin(login, account, Launcher.UsualCodexHomes, store.All(), store.Root);
    }

    internal static void BringLogin(Login login, Account account, IReadOnlyList<string> usualHomes, IReadOnlyList<Account> all, string root)
    {
        if (login.File is not { } file || account.HomeDir is not { } home || account.Provider != Provider.ChatGpt)
            throw new GraftException(Phrase.Of($"There is no saved login to bring for “{login.Name}”. Open the account and sign in once."));
        var target = Path.Combine(home, "auth.json");
        if (File.Exists(target)) throw new GraftException(Phrase.Of($"“{account.Name}” already has a login, so it was kept."));
        CodexLogin saved;
        try { saved = CodexLogin.Read(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new GraftException(Phrase.Of($"The saved login for “{login.Name}” can't be read. Open the account and sign in once."));
        }
        catch (GraftException)
        {
            throw new GraftException(Phrase.Of($"The saved login for “{login.Name}” isn't usable. Open the account and sign in once."));
        }
        if (login.AccountId is { } expected && saved.AccountId != expected)
            throw new GraftException(Phrase.Of($"The saved login for “{login.Name}” isn't usable. Open the account and sign in once."));
        if (saved.UserOf(all, usualHomes) is { } user)
            throw new GraftException(user.IsDefault ? Phrase.Of($"“{login.Name}” is the login your usual ChatGPT uses, so it wasn't copied: sharing it would sign one of them out.")
                : Phrase.Of($"“{login.Name}” is the login “{user.Name}” uses, so it wasn't copied: sharing it would sign one of them out."));
        saved.Write(home, root);
    }
}
