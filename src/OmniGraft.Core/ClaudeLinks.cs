namespace OmniGraft.Core;

/// <summary>Whether a claude link has to go back to the very window that it was asked for in.</summary>
public enum ClaudeLinkKind { Invalid, Ordinary, FromWindow }

/// <summary>A sign-in that ends in the browser comes back as a claude link, and Windows gives all of them to one program, whichever window asked.
/// Such a link can hold a code that works once. So nothing here or in what calls it writes one down, shows it or puts it in a message.</summary>
// What a link may look like, and to ask when several are open, follow ClaudeLinks.cs in Claude Graft, (c) 2026 Aaditya Vitthal More, MIT.
public static class ClaudeLinks
{
    private const string Scheme = "claude:";
    private const int Longest = 16384;

    /// Seen in the Claude app and in Claude Graft, not in Anthropic's documents. The part of a path that begins with one of these answers something a window has asked for.
    private static readonly string[] Answers = ["login", "google-auth", "magic-link", "sso-callback", "mcp-auth-callback", "password-manager-finish"];

    public static ClaudeLinkKind KindOf(string link)
    {
        // A quote or a space could begin another option in a command line, and a backslash could take a quote's meaning away.
        if (link.Length is <= 7 or > Longest || !link.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase) || link.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || char.IsSurrogate(c) || c is '"' or '\\')) return ClaudeLinkKind.Invalid;
        var route = link[Scheme.Length..];
        if (route.IndexOfAny(['?', '#']) is >= 0 and var end) route = route[..end];
        // Written in another way it still is one. To ask once too often does no harm.
        for (var i = 0; i < 3; i++) route = Uri.UnescapeDataString(route);
        return route.Split('/', '\\').Any(part => Answers.Any(a => part.Trim().StartsWith(a, StringComparison.OrdinalIgnoreCase))) ? ClaudeLinkKind.FromWindow : ClaudeLinkKind.Ordinary;
    }

    /// An extra account whose window can have asked. Id is its process, as one that was opened again asked for nothing.
    public sealed record Waiting(Account Account, int Id);

    public static IReadOnlyList<Waiting> WhoCanWait(IEnumerable<Account> accounts, IReadOnlyList<Running.Entry> processes, Apps.Desktop? app) =>
        [.. from account in accounts where account is { Provider: Provider.Claude, IsDefault: false, LimitsOnly: false }
            let id = Running.Find(account, processes, app) where id is not null select new Waiting(account, id.Value)];
}
