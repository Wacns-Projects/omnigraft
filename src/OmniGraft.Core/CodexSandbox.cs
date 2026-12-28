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
        if (!Files.Same(source, home) && !(File.Exists(to) && File.Exists(Path.Combine(home, Marker)) && File.ReadAllText(to) == File.ReadAllText(from)))
        {
            var secrets = Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            // As ChatGPT's own setup does, and before the passwords are in it.
            if (group is not null) Deny(secrets, group);
            Files.WriteAtomic(to, File.ReadAllText(from));
            // The time tells which copy is the latest.
            File.SetLastWriteTimeUtc(to, File.GetLastWriteTimeUtc(from));
            Files.WriteAtomic(Path.Combine(home, Marker), File.ReadAllText(Path.Combine(source, Marker)));
        }
        var config = Path.Combine(home, "config.toml");
        var text = File.Exists(config) ? File.ReadAllText(config) : "";
        if (!Regex.IsMatch(text, @"^\s*(\[\s*windows\s*[\].]|windows\s*[.=])", RegexOptions.Multiline) && IsElevated(source))
            Files.WriteAtomic(config, (text.Length == 0 ? "" : text.TrimEnd() + "\n\n") + "[windows]\nsandbox = \"elevated\"\n");
    }

    private static bool IsElevated(string home)
    {
        var file = Path.Combine(home, "config.toml");
        return File.Exists(file)
            && Regex.IsMatch(File.ReadAllText(file), @"^\s*\[windows\][^\[]*?^\s*sandbox\s*=\s*""elevated""", RegexOptions.Multiline);
    }

    /// The profile whose setup is the newest: the usual one, or an extra one beside this one.
    private static string? Latest(string home, string defaultHome)
    {
        try
        {
            var beside = Path.GetDirectoryName(Path.GetDirectoryName(home));
            var homes = Directory.Exists(beside) ? Directory.GetDirectories(beside).Select(d => Path.Combine(d, "home")) : [];
            return homes.Append(home).Prepend(defaultHome)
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

    /// Before the first login is written there. Opening an account does the same, but that can be later.
    internal static void Protect(string root) { if (FindGroup() is { } group) Quietly(() => Protect(root, group)); }

    // ChatGPT lets these users read every folder in the home folder, again each time it starts.
    // Taking that away would not last, but Windows puts a refusal before it.
    internal static void Protect(string root, SecurityIdentifier group) => Deny(Directory.CreateDirectory(root), group);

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
