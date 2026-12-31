using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OmniGraft.Core;

/// <summary>A copy of the sign-ins of all accounts, for when a file with one is lost. Only this Windows user on this PC can open it, and it is put back only where there is no sign-in any more:
/// each app renews a sign-in now and then, and an older copy could end the newer one.</summary>
public static class LoginBackup
{
    private const string Format = "omnigraft-logins";
    private const int Longest = 8 << 20;

    private static string HomeOf(Account account) => account.HomeDir ?? TokenRecords.Home(account);
    private static string? FileOf(Account account) => account.LimitsOnly || account.IsPlace ? null
        : account.Provider == Provider.ChatGpt ? CodexLogin.FileIn(HomeOf(account)) : SavedLogins.PathIn(account.Provider, HomeOf(account));
    private static string IdOf(Account account) => $"{Providers.Key(account.Provider)}|{(account.IsDefault ? Account.DefaultName : AccountFile.IdOf(account))}";

    public const string FileName = "sign-ins.bin", DamagedName = "sign-ins found damaged.bin";
    public static string PathIn(string root) => Path.Combine(root, Erase.Backups, FileName);

    /// How many were saved. Without any, an older copy stays, as it can be the only one.
    public static int Save(AccountStore store, string file) => Save(store.All(), file, new AccountBin(store).Noted());

    /// <param name="away">Those that were removed and can come back.</param>
    internal static int Save(IReadOnlyList<Account> accounts, string file, IReadOnlyList<Account>? away = null)
    {
        var logins = new JsonObject();
        var known = accounts.Concat(away ?? []).Select(IdOf).ToHashSet();
        // One that was signed out or lost since stays in the copy as it was. One that can't be read now ends this, as writing would lose what is in it.
        try { foreach (var (id, text) in Load(file).Where(l => known.Contains(l.Key))) logins[id] = text; }
        catch (DamagedLoginsException)
        {
            try { File.Move(file, Path.Combine(Path.GetDirectoryName(file)!, DamagedName), overwrite: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of($"The sign-ins couldn’t be backed up. {e.Message}")); }
        }
        var count = 0;
        foreach (var account in accounts)
            if (FileOf(account) is { } its && Text(its) is { } text) { logins[IdOf(account)] = text; count++; }
        if (count == 0) return 0;
        Write(file, logins);
        return count;
    }

    /// Those that nobody should put back any more.
    internal static void Drop(string root, IEnumerable<Account> accounts)
    {
        var file = PathIn(root);
        try
        {
            if (!File.Exists(file)) return;
            var (had, gone) = (Load(file), accounts.Select(IdOf).ToHashSet());
            var logins = new JsonObject();
            foreach (var (id, text) in had.Where(l => !gone.Contains(l.Key))) logins[id] = text;
            if (logins.Count == had.Count) return;
            if (logins.Count == 0) File.Delete(file); else Write(file, logins);
        }
        // The next daily copy leaves it out too.
        catch (Exception e) when (e is GraftException or IOException or UnauthorizedAccessException) { }
    }

    private static void Write(string file, JsonObject logins)
    {
        var plain = Encoding.UTF8.GetBytes(new JsonObject { ["format"] = Format, ["logins"] = logins }.ToJsonString());
        try { Files.WriteAtomic(file, ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException) { throw new GraftException(Phrase.Of($"The sign-ins couldn’t be backed up. {e.Message}")); }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    private sealed class DamagedLoginsException() : GraftException(Phrase.Of("The backup of the sign-ins can’t be opened. Only the Windows user who made it can, on the same PC."));

    private static string? Text(string file)
    {
        try { return new FileInfo(file) is { Exists: true, Length: > 2 and < 256 * 1024 } && JsonFields.ReadFile(file) is { ValueKind: JsonValueKind.Object } ? File.ReadAllText(file) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private static Dictionary<string, string> Load(string file)
    {
        try
        {
            if (!File.Exists(file)) return [];
            if (new FileInfo(file).Length > Longest) throw new JsonException();
            using var its = JsonDocument.Parse(ProtectedData.Unprotect(Files.Retry(() => File.ReadAllBytes(file)), null, DataProtectionScope.CurrentUser));
            if (its.RootElement.Field("format").Text() != Format || its.RootElement.Field("logins") is not { ValueKind: JsonValueKind.Object } logins) throw new JsonException();
            return logins.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.String).ToDictionary(p => p.Name, p => p.Value.GetString()!);
        }
        catch (Exception e) when (e is JsonException or CryptographicException) { throw new DamagedLoginsException(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of($"The backup of the sign-ins can’t be read now, so nothing was changed. {e.Message}")); }
    }

    /// Those that lost theirs and can have it back.
    public static IReadOnlyList<Account> Lost(AccountStore store, string file) => Lost(store.All(), file);

    internal static IReadOnlyList<Account> Lost(IReadOnlyList<Account> accounts, string file) => Lost(accounts, Load(file));
    private static IReadOnlyList<Account> Lost(IReadOnlyList<Account> accounts, Dictionary<string, string> saved) =>
        [.. accounts.Where(a => saved.TryGetValue(IdOf(a), out var text) && FileOf(a) is { } its && !File.Exists(its) && !IsElsewhere(a, text, accounts))];

    /// A login of ChatGPT can be renewed only once, so it is never put beside the same one of another account.
    private static bool IsElsewhere(Account account, string text, IReadOnlyList<Account> accounts)
    {
        if (account.Provider != Provider.ChatGpt || JsonFields.Parse(text) is not { } its || its.Field("OPENAI_API_KEY").Text() is { Length: > 0 }) return false;
        try { return CodexLogin.Parse(its).UserOf(accounts.Where(a => a != account), account.IsDefault ? [] : Launcher.UsualCodexHomes) is not null; }
        // Nobody can tell, so it isn't put back.
        catch (GraftException) { return true; }
    }

    public static IReadOnlyList<Account> PutBack(AccountStore store, string file) => PutBack(store.All(), file);

    internal static IReadOnlyList<Account> PutBack(IReadOnlyList<Account> accounts, string file)
    {
        var (saved, back) = (Load(file), new List<Account>());
        foreach (var account in Lost(accounts, saved))
        {
            using var alone = LoginUse.Alone(account, TimeSpan.FromSeconds(5));
            var its = FileOf(account)!;
            // Signed in meanwhile.
            if (File.Exists(its)) continue;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(its)!);
                Files.WriteAtomic(its, saved[IdOf(account)]);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of($"The sign-in of “{account.Name}” couldn’t be put back. {e.Message}")); }
            if (account.Provider == Provider.ChatGpt) CodexSandbox.LockLogin(HomeOf(account));
            back.Add(account);
        }
        return back;
    }
}
