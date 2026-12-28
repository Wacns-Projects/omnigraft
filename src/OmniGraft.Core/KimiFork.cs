using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>Begins a copy of a conversation of Kimi. Its command makes one and says its ID, but doesn't open it.</summary>
public static partial class KimiFork
{
    [GeneratedRegex(@"^Forked to (session_[0-9A-Fa-f-]{36})(?![0-9A-Za-z_-])", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex Told();

    /// The ID of the copy, or null when Kimi made none and has said why.
    public static string? Begin(Account account, string id, out int code) => Begin(account, id, Launcher.Read, out code);

    internal static string? Begin(Account account, string id, Func<Account, IReadOnlyList<string>, (int Code, string Output)> run, out int code)
    {
        (code, var said) = run(account, ChatResume.FromAnywhere(account, id, copy: true));
        if (code != 0) return null;
        return IdIn(said) is { } made && !made.Equals(id, StringComparison.OrdinalIgnoreCase) ? made : throw new GraftException(Phrase.Of("Kimi didn't say which conversation the copy is. Look for it in the list of conversations."));
    }

    internal static string? IdIn(string said) => Told().Match(said) is { Success: true } found && ChatResume.IsIdOf(Provider.Kimi, found.Groups[1].Value) ? found.Groups[1].Value : null;
}
