using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>ChatGPT runs some commands as two Windows users it makes for the whole PC. Setting them up
/// needs administrator rights and gives them new passwords, which only the profile that did it knows.
/// So every extra profile is given the latest setup, instead of making its own and spoiling the others'.</summary>
public static class CodexSandbox
{
    private const string Users = @".sandbox-secrets\sandbox_users.json";
    private const string Marker = @".sandbox\setup_marker.json";
    private const string Group = "CodexSandboxUsers";

    /// What to know before the first ChatGPT setup on this PC, or null when there is one to share.
    internal static string? Warning(string home, string defaultHome) => Latest(home, defaultHome) is not null ? null
        : Phrase.Of("ChatGPT may ask for administrator permission to run codex-windows-sandbox-setup.exe, from OpenAI. It sets up the restricted space Codex runs commands in.");

    /// Never throws: without this the app still opens, and asks for its own setup.
    internal static void Prepare(string home, string defaultHome, string root)
    {
        var group = FindGroup();
        Quietly(() => Share(home, defaultHome, group));
        if (group is null) return;
        Quietly(() => Protect(root, group));
        // Its commands still need the rest of the profile, such as skills.
        if (Files.IsInside(home, root)) Quietly(() => Allow(home, group));
        LockLogin(home, group);
    }

    /// ChatGPT may replace the file when it renews the login, so this is repeated.
    internal static void LockLogin(string home) { if (FindGroup() is { } group) LockLogin(home, group); }

    private static void LockLogin(string home, SecurityIdentifier group) => Quietly(() =>
    {
        var file = new FileInfo(Path.Combine(home, "auth.json"));
        if (!file.Exists) return;
        var access = file.GetAccessControl();
        if (Has(access, group, AccessControlType.Deny, FileSystemRights.Read)) return;
        access.AddAccessRule(new(group, FileSystemRights.Modify, AccessControlType.Deny));
        file.SetAccessControl(access);
    });

    internal static void Share(string home, string defaultHome, SecurityIdentifier? group)
    {
        if (Latest(home, defaultHome) is not { } source) return;
        var from = Path.Combine(source, Users);
        var to = Path.Combine(home, Users);
        // Also when it has the passwords already, as a copy of a folder doesn't bring this along.
        if (group is not null) DenySecrets(home, group);
        if (!Files.Same(source, home) && !(File.Exists(to) && File.Exists(Path.Combine(home, Marker)) && File.ReadAllText(to) == File.ReadAllText(from)))
        {
            CopySetup(source, home, group);
        }
        var config = Path.Combine(home, "config.toml");
        var text = File.Exists(config) ? File.ReadAllText(config) : "";
        if (!Regex.IsMatch(text, @"^\s*(\[\s*windows\s*[\].]|windows\s*[.=])", RegexOptions.Multiline) && IsElevated(source))
            Files.WriteAtomic(config, (text.Length == 0 ? "" : text.TrimEnd() + "\n\n") + "[windows]\nsandbox = \"elevated\"\n");
    }

    private static void CopySetup(string source, string home, SecurityIdentifier? group)
    {
        var (from, to) = (Path.Combine(source, Users), Path.Combine(home, Users));
        var secrets = Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        // As ChatGPT's own setup does, and before the passwords are in it.
        if (group is not null) Deny(secrets, group);
        Files.WriteAtomic(to, File.ReadAllText(from));
        // The time tells which copy is the latest.
        File.SetLastWriteTimeUtc(to, File.GetLastWriteTimeUtc(from));
        Files.WriteAtomic(Path.Combine(home, Marker), File.ReadAllText(Path.Combine(source, Marker)));
    }

    private static IReadOnlyList<string> Extras(string root) => Path.Combine(root, "profiles", Providers.Key(Provider.ChatGpt)) is var all && Directory.Exists(all) ? [.. Directory.GetDirectories(all).Select(d => Path.Combine(d, "home")).Where(Directory.Exists)] : [];

    /// Of the usual home and all extra ones, the one with the newest setup. For a home that isn't beside them, such as that of a temporary session.
    internal static string NewestHome(string root, string defaultHome)
    {
        try { return Extras(root).Prepend(defaultHome).Where(IsWhole).MaxBy(h => File.GetLastWriteTimeUtc(Path.Combine(h, Users))) ?? defaultHome; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return defaultHome; }
    }

    /// Before a home goes. A setup made in it gave the two users new passwords, which nobody would know any more. The usual home is left alone as long as there is another.
    internal static void KeepSetup(string home, string root, string defaultHome) => Quietly(() =>
    {
        if (!IsWhole(home)) return;
        var newest = NewestHome(root, defaultHome);
        if (IsWhole(newest) && File.GetLastWriteTimeUtc(Path.Combine(newest, Users)) >= File.GetLastWriteTimeUtc(Path.Combine(home, Users))) return;
        if (Extras(root).Append(defaultHome).FirstOrDefault(Directory.Exists) is { } lasting) CopySetup(home, lasting, FindGroup());
    });

    /// <summary>For commands that Codex can't run any more. Gives the account the setup that works for another one, or when it has that already, lets ChatGPT make a new one.
    /// Says whether the next start asks for administrator permission.</summary>
    public static bool Repair(AccountStore store, Account account)
    {
        account.RefuseIfOnlyRead();
        var all = store.All().Where(a => a is { Provider: Provider.ChatGpt, LimitsOnly: false, IsPlace: false }).ToList();
        if (all.Any(a => Running.Find(a) is not null)) throw new GraftException(Phrase.Of("ChatGPT is open. Quit it as every account first, then try again."));
        var look = new RunningCommands.OneLook();
        var homes = all.Select(a => a.HomeDir ?? TokenRecords.Home(a)).ToList();
        if (homes.Select(look.Why).FirstOrDefault(w => w is not null) is { } busy) throw new GraftException(busy);
        return Repair(account.HomeDir ?? TokenRecords.Home(account), homes, FindGroup());
    }

    internal static bool Repair(string home, IReadOnlyList<string> homes, SecurityIdentifier? group)
    {
        // Also those of removed accounts, as the next opening looks there too.
        homes = [.. homes.Concat(homes.Append(home).SelectMany(Beside)).Distinct(StringComparer.OrdinalIgnoreCase)];
        var newest = homes.Append(home).Where(IsWhole).MaxBy(h => File.GetLastWriteTimeUtc(Path.Combine(h, Users)));
        if (newest is not null && !(IsWhole(home) && File.ReadAllText(Path.Combine(home, Users)) == File.ReadAllText(Path.Combine(newest, Users))))
        {
            // What is broken would count as the newest again.
            SetAside(home);
            Share(home, newest, group);
            return false;
        }
        // Two setups can't both be right, as each gives the two users new passwords.
        foreach (var one in homes.Append(home).Distinct(StringComparer.OrdinalIgnoreCase)) SetAside(one);
        return true;
    }

    private static bool IsWhole(string home)
    {
        try { return new[] { Users, Marker }.All(f => JsonFields.ReadFile(Path.Combine(home, f)) is { ValueKind: System.Text.Json.JsonValueKind.Object }); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// Under another name, in the same protected folder.
    private static void SetAside(string home)
    {
        foreach (var file in new[] { Users, Marker }.Select(f => Path.Combine(home, f)).Where(File.Exists)) File.Move(file, file + ".before-repair", overwrite: true);
    }

    private static bool IsElevated(string home)
    {
        var file = Path.Combine(home, "config.toml");
        return File.Exists(file)
            && Regex.IsMatch(File.ReadAllText(file), @"^\s*\[windows\][^\[]*?^\s*sandbox\s*=\s*""elevated""", RegexOptions.Multiline);
    }

    private static IEnumerable<string> Beside(string home) => Path.GetDirectoryName(Path.GetDirectoryName(home)) is { } beside && Path.GetFileName(home) == "home" && Directory.Exists(beside)
        ? Directory.GetDirectories(beside).Select(d => Path.Combine(d, "home")) : [];

    /// The profile whose setup is the newest: the usual one, or an extra one beside this one.
    private static string? Latest(string home, string defaultHome)
    {
        try
        {
            return Beside(home).Append(home).Prepend(defaultHome)
                .Where(h => File.Exists(Path.Combine(h, Users)) && File.Exists(Path.Combine(h, Marker)))
                .MaxBy(h => File.GetLastWriteTimeUtc(Path.Combine(h, Users)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private static SecurityIdentifier? FindGroup()
    {
        try { return (SecurityIdentifier)new NTAccount(Environment.MachineName, Group).Translate(typeof(SecurityIdentifier)); }
        catch (Exception e) when (e is IdentityNotMappedException or SystemException) { return null; }
    }

    /// Its commands still need the rest of the profile once nobody else may read it, but not the login.
    internal static void LetIn(string home) { if (FindGroup() is { } group) { Quietly(() => DenySecrets(home, group)); Quietly(() => Allow(home, group)); LockLogin(home, group); } }

    /// Before the first login is written there. Opening an account does the same, but that can be later.
    internal static void Protect(string root) { if (FindGroup() is { } group) Quietly(() => Protect(root, group)); }

    // ChatGPT lets these users read every folder in the home folder, again each time it starts.
    // Taking that away would not last, but Windows puts a refusal before it.
    internal static void Protect(string root, SecurityIdentifier group) => Deny(Directory.CreateDirectory(root), group);

    private static void DenySecrets(string home, SecurityIdentifier group) { if (new DirectoryInfo(Path.GetDirectoryName(Path.Combine(home, Users))!) is { Exists: true } secrets) Deny(secrets, group); }

    private static void Deny(DirectoryInfo folder, SecurityIdentifier group) =>
        Add(folder, group, FileSystemRights.Modify, AccessControlType.Deny);

    // Set on the folder itself, this comes before a refusal inherited from further up.
    internal static void Allow(string home, SecurityIdentifier group) =>
        Add(new(home), group, FileSystemRights.ReadAndExecute, AccessControlType.Allow);

    private static void Add(DirectoryInfo folder, SecurityIdentifier group, FileSystemRights rights, AccessControlType type)
    {
        var access = folder.GetAccessControl();
        // Windows rewrites everything inside the folder, so only when it is needed.
        if (Has(access, group, type, FileSystemRights.Read)) return;
        access.AddAccessRule(new(group, rights, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, type));
        folder.SetAccessControl(access);
    }

    private static bool Has(FileSystemSecurity access, SecurityIdentifier group, AccessControlType type, FileSystemRights rights) =>
        access.GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
            .Any(r => r.IdentityReference.Equals(group) && r.AccessControlType == type && (r.FileSystemRights & rights) == rights);

    private static void Quietly(Action action)
    {
        try { action(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or PrivilegeNotHeldException) { }
    }
}
