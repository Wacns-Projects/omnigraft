namespace OmniGraft.Core;

/// <summary>Finds sign-ins of Claude and Codex that other tools keep in folders of their own, and the folder of the Grok Bot app. Looks only at which files exist, and changes none.</summary>
public static class OtherSignIns
{
    /// Folders called .claude or .codex and something in the person's own folder that no account uses yet.
    public static IReadOnlyList<string> Find(IEnumerable<Account> accounts) => Find(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), accounts, GrokBot.UsualFolder);

    internal static IReadOnlyList<string> Find(string home, IEnumerable<Account> accounts, string? grokBot = null)
    {
        var used = accounts.ToList();
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        var found = Directory.Exists(home) ? Directory.EnumerateDirectories(home, ".claude*", options).Where(HoldsClaude).Concat(Directory.EnumerateDirectories(home, ".codex*", options).Where(HoldsCodex)) : [];
        if (grokBot is not null && GrokBot.IsFolder(grokBot)) found = found.Append(grokBot);
        return [.. found.Where(f => TokenPlaces.UserOf(f, used) is null && !HasGrokBot(f, used)).Order(StringComparer.OrdinalIgnoreCase)];
    }

    internal static bool HasGrokBot(string folder, IEnumerable<Account> accounts) => accounts.Any(a => GrokBot.Is(a) && Files.Same(a.HomeDir!, folder));

    /// The real path of a folder with a sign-in in it.
    internal static string Look(string folder)
    {
        folder = TokenPlaces.Local(folder);
        return GrokBot.IsFolder(folder) || HoldsClaude(folder) || HoldsCodex(folder) ? folder : throw new GraftException(Phrase.Of("No sign-in of Claude, Codex or Grok Bot was found there. Choose the .claude or .codex folder itself, or the folder with the data of the Claude app or of Grok Bot."));
    }

    /// The app of Grok Bot has some files of the same names as that of Claude.
    internal static Provider AppOf(string folder) => GrokBot.IsFolder(folder) ? Provider.Grok : HoldsClaude(folder) ? Provider.Claude : Provider.ChatGpt;
    private static bool HoldsCodex(string folder) => File.Exists(Path.Combine(folder, "auth.json")) && SignIn.OfCodexIn(folder).SignedIn == true;

    /// Claude Code's folder, or the Claude app's.
    private static bool HoldsClaude(string folder)
    {
        bool Has(string file) => File.Exists(Path.Combine(folder, file));
        return Has(".credentials.json") || Has("config.json") && Has("Local State");
    }
}
