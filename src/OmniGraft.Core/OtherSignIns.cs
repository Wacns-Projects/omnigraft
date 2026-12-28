namespace OmniGraft.Core;

/// <summary>Finds Claude sign-ins that other tools keep in folders of their own. Looks only at which files exist, and changes none.</summary>
public static class OtherSignIns
{
    /// Folders called .claude and something in the person's own folder that no account uses yet.
    public static IReadOnlyList<string> Find(IEnumerable<Account> accounts) => Find(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), accounts);

    internal static IReadOnlyList<string> Find(string home, IEnumerable<Account> accounts)
    {
        var used = accounts.ToList();
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        return Directory.Exists(home) ? Directory.EnumerateDirectories(home, ".claude*", options).Where(f => HoldsClaude(f) && TokenPlaces.UserOf(f, used) is null)
            .Order(StringComparer.OrdinalIgnoreCase).ToList() : [];
    }

    /// The real path of a folder with a Claude sign-in in it.
    internal static string Look(string folder)
    {
        folder = TokenPlaces.Local(folder);
        return HoldsClaude(folder) ? folder : throw new GraftException(File.Exists(Path.Combine(folder, "auth.json"))
            ? Phrase.Of("This looks like a folder of Codex. Only Claude sign-ins can be shown from other folders.")
            : Phrase.Of("No Claude sign-in was found there. Choose the .claude folder itself, or the folder with the Claude app's data."));
    }

    /// Claude Code's folder, or the Claude app's.
    private static bool HoldsClaude(string folder)
    {
        bool Has(string file) => File.Exists(Path.Combine(folder, file));
        return Has(".credentials.json") || Has("config.json") && Has("Local State");
    }
}
