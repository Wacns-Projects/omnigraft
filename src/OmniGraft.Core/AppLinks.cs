namespace OmniGraft.Core;

/// <summary>Whether a link of an app is for its usual account, or can be for any that is open.</summary>
public enum AppLinkKind { Invalid, Ordinary, Unsure }

/// <summary>Whose links these are. Claude Code has some of its own, which open a terminal and not a window.</summary>
public enum LinkApp { Claude, ChatGpt, Antigravity, ClaudeCode }

/// <summary>A sign-in that ends in the browser comes back as a link of the app, such as claude:, codex: or antigravity:. Windows gives all of them to one program, whichever window asked.
/// Such a link can hold a code that works once. So nothing here or in what calls it writes one down, shows it or puts it in a message.</summary>
// What a link may look like, and to ask when several are open, follow ClaudeLinks.cs in Claude Graft, (c) 2026 Aaditya Vitthal More, MIT.
public static class AppLinks
{
    private const int Longest = 16384;

    /// The apps whose links OmniGraft can sort.
    public static readonly IReadOnlyList<LinkApp> All = [LinkApp.Claude, LinkApp.ChatGpt, LinkApp.Antigravity, LinkApp.ClaudeCode];

    public static Provider ProviderOf(LinkApp app) => app switch { LinkApp.ChatGpt => Provider.ChatGpt, LinkApp.Antigravity => Provider.Antigravity, _ => Provider.Claude };
    public static string NameOf(LinkApp app) => app == LinkApp.ClaudeCode ? "Claude Code" : Providers.Label(ProviderOf(app));

    /// Seen in the Claude app and in Claude Graft, not in Anthropic's documents. The part of a path that begins with one of these answers something a window has asked for.
    private static readonly string[] Answers = ["login", "google-auth", "magic-link", "sso-callback", "mcp-auth-callback", "password-manager-finish"];

    public static string SchemeOf(LinkApp app) => app switch
    {
        LinkApp.Claude => "claude",
        LinkApp.ChatGpt => "codex",
        LinkApp.Antigravity => "antigravity",
        LinkApp.ClaudeCode => "claude-cli",
        _ => throw new ArgumentOutOfRangeException(nameof(app)),
    };

    /// The app that a link belongs to, or null.
    public static LinkApp? AppOf(string link)
    {
        foreach (var app in All) if (link.StartsWith(SchemeOf(app) + ":", StringComparison.OrdinalIgnoreCase)) return app;
        return null;
    }

    public static AppLinkKind KindOf(string link)
    {
        // It is never put into a line of another program, but only read here, or handed to Claude Code as one word. A folder in it can be written with its backslashes.
        if (AppOf(link) == LinkApp.ClaudeCode)
            return link.Length > Longest || link.Any(c => char.IsControl(c) || c == '"') || link.Length == SchemeOf(LinkApp.ClaudeCode).Length + 1 ? AppLinkKind.Invalid : TerminalLink.Read(link) is null ? AppLinkKind.Ordinary : AppLinkKind.Unsure;
        // A quote or a space could begin another option in a command line, and a backslash could take a quote's meaning away.
        if (AppOf(link) is not { } app || link.Length > Longest || link.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || char.IsSurrogate(c) || c is '"' or '\\')) return AppLinkKind.Invalid;
        var route = link[(SchemeOf(app).Length + 1)..];
        if (route.Length == 0) return AppLinkKind.Invalid;
        // Those of ChatGPT and Antigravity lead to a prompt from a website, a conversation, a plugin, or back from a sign-in or payment. Any can be meant for any account.
        if (app != LinkApp.Claude) return AppLinkKind.Unsure;
        if (route.IndexOfAny(['?', '#']) is >= 0 and var end) route = route[..end];
        // Written in another way it still is one. To ask once too often does no harm.
        for (var i = 0; i < 3; i++) route = Uri.UnescapeDataString(route);
        return route.Split('/', '\\').Any(part => Answers.Any(a => part.Trim().StartsWith(a, StringComparison.OrdinalIgnoreCase))) ? AppLinkKind.Unsure : AppLinkKind.Ordinary;
    }

    /// An extra account that the link can be for. Id is its process, as one that was opened again asked for nothing, or 0 where no window is needed.
    public sealed record Waiting(Account Account, int Id);

    public static IReadOnlyList<Waiting> WhoCanWait(Provider app, IEnumerable<Account> accounts, IReadOnlyList<Running.Entry> processes, Apps.Desktop? desktop) =>
        [.. from account in accounts where account is { IsDefault: false, LimitsOnly: false } && account.Provider == app
            let id = Running.Find(account, processes, desktop) where id is not null select new Waiting(account, id.Value)];

    /// A new terminal can be for every extra account.
    public static IReadOnlyList<Waiting> WhoCanRun(IEnumerable<Account> accounts) => [.. accounts.Where(a => a is { Provider: Provider.Claude, IsDefault: false, LimitsOnly: false, HomeDir: not null }).Select(a => new Waiting(a, 0))];
}
