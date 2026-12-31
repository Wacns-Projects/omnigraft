using System.Text;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>A link that opens Claude Code in a new terminal, such as claude-cli://open?cwd=…&amp;q=…: in which folder, and with which words in its prompt. Claude Code only shows those and sends nothing by itself.</summary>
// Anthropic describes open, q, cwd and repo. That of a plugin, and the options for a prompt from a link, were read in Claude Code 2.1.334.
public sealed partial record TerminalLink(string? Folder, string? Repo, string? Prompt)
{
    private const int LongestPrompt = 5000, LongestFolder = 4096, LongestMarket = 256;

    /// Null for what Claude Code wouldn't open either, or that only a later one knows.
    public static TerminalLink? Read(string link)
    {
        if (AppLinks.AppOf(link) != LinkApp.ClaudeCode) return null;
        var rest = link[(AppLinks.SchemeOf(LinkApp.ClaudeCode).Length + 1)..];
        if (rest.StartsWith("//", StringComparison.Ordinal)) rest = rest[2..];
        var hasMark = rest.Contains('#');
        if (hasMark) rest = rest[..rest.IndexOf('#')];
        var query = rest.IndexOf('?') is >= 0 and var at ? rest[(at + 1)..] : "";
        return rest.Split('/', '?')[0] switch { "open" => Open(query), "install-plugin" when !hasMark => Plugin(query), _ => null };
    }

    private static TerminalLink? Open(string query)
    {
        var (folder, repo, prompt) = (Value(query, "cwd"), Value(query, "repo"), Value(query, "q")?.Trim());
        // Claude Code refuses these, and so do we: another PC, a way up, and what can't be seen.
        if (folder is not null && (folder.Length > LongestFolder || folder.Any(IsUnseen) || folder.Split('/', '\\').Contains("..") || folder.Replace('/', '\\').StartsWith(@"\\", StringComparison.Ordinal))) return null;
        if (repo is not null && !RepoName().IsMatch(repo)) return null;
        prompt = prompt?.ReplaceLineEndings("\n");
        if (prompt is not null && (prompt.Length > LongestPrompt || prompt.Any(c => char.IsControl(c) && c is not ('\n' or '\t')))) return null;
        return new(folder, folder is null ? repo : null, prompt is { Length: > 0 } ? prompt : null);
    }

    private static TerminalLink? Plugin(string query)
    {
        if (Value(query, "plugin") is not { } plugin || !PluginName().IsMatch(plugin)) return null;
        var market = Value(query, "marketplace") ?? "anthropics/claude-plugins-official";
        return market.Length > LongestMarket || !MarketName().IsMatch(market) || market.Split('/', ':').Any(p => p is "." or "..") ? null : new(null, null, $"/plugin install {plugin} --marketplace {market}");
    }

    private static bool IsUnseen(char c) => char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.Control or System.Globalization.UnicodeCategory.Format
        or System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator;

    /// The first of that name, as a browser reads it. Null when it is empty.
    private static string? Value(string query, string name)
    {
        foreach (var part in query.Split('&'))
        {
            var (key, value) = part.IndexOf('=') is >= 0 and var at ? (part[..at], part[(at + 1)..]) : (part, "");
            if (Plain(key) == name) return Plain(value) is { Length: > 0 } text ? text : null;
        }
        return null;
        static string Plain(string text) => Uri.UnescapeDataString(text.Replace('+', ' '));
    }

    /// Where the terminal opens, or null for the person's own folder. For a repository it is where Claude Code was last run in a copy of it: by this account, or else by the usual one.
    public string? FolderFor(Account account) => Folder ?? (Repo is null ? null : FolderOf(Repo, Usage.OwnerFileOf(account), Usage.OwnerFileOf(Account.Default(Provider.Claude))));

    internal static string? FolderOf(string repo, params string[] files) =>
        files.SelectMany(f => JsonFields.ReadFile(f).Field("githubRepoPaths").Field(repo.ToLowerInvariant()).Items()).Select(f => ((System.Text.Json.JsonElement?)f).Text()).FirstOrDefault(f => f is not null && StartFolder.Problem(f) is null);

    /// What Claude Code gets, in signs that every terminal leaves alone. The first makes it say below the prompt that it came from a link.
    public IReadOnlyList<string> Arguments => Prompt is null ? [Origin] : [Origin, "--prefill-b64=" + Convert.ToBase64String(Encoding.UTF8.GetBytes(Prompt)).TrimEnd('=').Replace('+', '-').Replace('/', '_')];
    private const string Origin = "--deep-link-origin";

    [GeneratedRegex(@"\A[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+\z")] private static partial Regex RepoName();
    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9._-]{0,99}\z")] private static partial Regex PluginName();
    /// A repository of GitHub, or an address of one elsewhere, with a branch behind # or @.
    [GeneratedRegex(@"\A[A-Za-z0-9_][A-Za-z0-9_.@:/+~#-]*\z")] private static partial Regex MarketName();
}
