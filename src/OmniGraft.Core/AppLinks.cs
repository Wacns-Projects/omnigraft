namespace OmniGraft.Core;

/// <summary>Whether a link of an app is for its usual account, or can be for any that is open.</summary>
public enum AppLinkKind { Invalid, Ordinary, Unsure }

/// <summary>A sign-in that ends in the browser comes back as a link of the app, such as claude:, codex: or antigravity:. Windows gives all of them to one program, whichever window asked.
/// Such a link can hold a code that works once. So nothing here or in what calls it writes one down, shows it or puts it in a message.</summary>
// What a link may look like, and to ask when several are open, follow ClaudeLinks.cs in Claude Graft, (c) 2026 Aaditya Vitthal More, MIT.
public static class AppLinks
{
    private const int Longest = 16384;

    /// The apps whose links OmniGraft can sort.
    public static readonly IReadOnlyList<Provider> All = [Provider.Claude, Provider.ChatGpt, Provider.Antigravity];

    /// Seen in the Claude app and in Claude Graft, not in Anthropic's documents. The part of a path that begins with one of these answers something a window has asked for.
    private static readonly string[] Answers = ["login", "google-auth", "magic-link", "sso-callback", "mcp-auth-callback", "password-manager-finish"];

    public static string SchemeOf(Provider app) => app switch
    {
        Provider.Claude => "claude",
        Provider.ChatGpt => "codex",
        Provider.Antigravity => "antigravity",
        _ => throw new ArgumentOutOfRangeException(nameof(app)),
    };

    /// The app that a link belongs to, or null.
    public static Provider? AppOf(string link)
    {
        foreach (var app in All) if (link.StartsWith(SchemeOf(app) + ":", StringComparison.OrdinalIgnoreCase)) return app;
        return null;
    }

    public static AppLinkKind KindOf(string link)
    {
        // A quote or a space could begin another option in a command line, and a backslash could take a quote's meaning away.
        if (AppOf(link) is not { } app || link.Length > Longest || link.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || char.IsSurrogate(c) || c is '"' or '\\')) return AppLinkKind.Invalid;
        var route = link[(SchemeOf(app).Length + 1)..];
        if (route.Length == 0) return AppLinkKind.Invalid;
        // Those of ChatGPT and Antigravity lead to a prompt from a website, a conversation, a plugin, or back from a sign-in or payment. Any can be meant for any account.
        if (app != Provider.Claude) return AppLinkKind.Unsure;
        if (route.IndexOfAny(['?', '#']) is >= 0 and var end) route = route[..end];
        // Written in another way it still is one. To ask once too often does no harm.
        for (var i = 0; i < 3; i++) route = Uri.UnescapeDataString(route);
        return route.Split('/', '\\').Any(part => Answers.Any(a => part.Trim().StartsWith(a, StringComparison.OrdinalIgnoreCase))) ? AppLinkKind.Unsure : AppLinkKind.Ordinary;
    }

    /// An extra account that the link can be for. Id is its process, as one that was opened again asked for nothing.
    public sealed record Waiting(Account Account, int Id);

    public static IReadOnlyList<Waiting> WhoCanWait(Provider app, IEnumerable<Account> accounts, IReadOnlyList<Running.Entry> processes, Apps.Desktop? desktop) =>
        [.. from account in accounts where account is { IsDefault: false, LimitsOnly: false } && account.Provider == app
            let id = Running.Find(account, processes, desktop) where id is not null select new Waiting(account, id.Value)];
}
