using System.Globalization;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>What the command line asked for. Anything unknown is refused, so a
/// mistyped --demo never starts the real app.</summary>
internal sealed record Options
{
    public bool Background { get; init; }
    /// How it comes back after an update that was installed while no window was open. Whatever Settings say about starting with Windows. Every later version has to know it.
    public const string WithoutWindow = "--no-window";
    /// After an update, for a window that was minimized to the taskbar.
    public const string InTaskbar = "--minimized";
    public bool NoWindow { get; init; }
    public bool Minimized { get; init; }
    /// After an update, for a window that was left behind those of other programs.
    public const string BehindOthers = "--behind";
    public bool Behind { get; init; }
    /// What the version before noted about that window.
    public LeftWindow? Left { get; init; }
    /// What the updater starts the new version with.
    public static string[]? AfterUpdate(bool withWindow, bool minimized, bool behind = false) => withWindow ? null : [behind ? BehindOthers : minimized ? InTaskbar : WithoutWindow];
    public bool Demo { get; init; }
    public string? Screenshot { get; init; }
    public string? Theme { get; init; }
    /// What the demo shows, when it isn't everyday use.
    public DemoScene? Scene { get; init; }
    /// What to draw instead of the main window.
    public string? View { get; init; }
    public double? TextScale { get; init; }
    /// For somebody who translates: "ar", or a file with a language.
    public string? Language { get; init; }
    /// How large the window is in a picture.
    public System.Windows.Size? Size { get; init; }
    public (Provider Provider, string Name)? Open { get; init; }
    public ChatLink? Link { get; init; }
    /// A link that offers an API service. Nothing of it is saved before the person has seen it.
    public string? ServiceLink { get; init; }

    /// The pictures that --view can draw.
    private static readonly string[] Views =
    [
        "panel", "account", "account-grok-bot", "storage-service-s3", "start-options-agy", "account-both", "claude-link", "claude-code-link", "chatgpt-link", "antigravity-link", "link-settings", "settings", "settings-search", "settings-nothing", "settings-found", "settings-unread", "window-settings", "window-no-icon", "internet", "internet-offline", "internet-tested", "internet-failed", "internet-ways", "internet-wrong", "words-no-icon", "name-no-icon", "help-offline", "dictation-offer", "proxy", "proxy-saved", "proxy-lost", "proxy-wrong", "start-offer", "start-offered", "start-blocked", "sync", "sync-start", "sync-setup", "sync-damaged", "sync-on", "sync-off", "sync-back", "help", "health", "health-fine", "health-offline", "health-running", "health-stopped", "health-step", "health-removed", "report", "report-issue", "report-log", "licence", "credits", "palette", "palette-typed", "palette-account", "palette-names", "palette-nothing", "keys", "keys-choosing", "keys-taken", "keys-original", "dictation-key-used", "window-key-taken", "agent-settings", "limit-settings", "usage-settings", "claude-settings", "tray-settings", "tray-accounts", "tray-menu", "tray-menu-own", "sound-settings", "storage", "storage-end", "storage-measuring", "storage-stopped", "storage-failed", "storage-result", "storage-own", "own-files", "backup", "backup-end", "backup-done", "backup-blocked", "backup-restore", "backup-reset", "backup-undo", "backup-erase", "many-storage", "caches", "mini", "mini-limits", "edge", "alert-settings", "alert-levels", "widgets", "widget-accounts", "widget-limits", "widget-figure", "widget-past", "alert-service", "alert-service-saved", "alert-service-telegram", "alert-service-wrong", "alert-service-tested", "alert-command", "dictation-settings", "dictation-setup", "dictation-words-own", "dictation-hidden", "past-dictations", "past-dictations-empty", "dictation", "dictation-late", "dictation-words", "details", "details-broken", "browser", "remove", "tokens", "tokens-plans", "tokens-limits", "tokens-resets", "tokens-look", "tokens-look-chats", "tokens-look-none", "tokens-look-change", "tokens-look-early", "tokens-activity", "prices", "folders", "signins", "own-folder", "own-folder-found", "browser-signin", "code-signin", "claude-signin", "export-accounts", "import-accounts", "picture", "main",
        "terminal-settings", "tab-missing", "tab-other", "tab-found", "terminal-gone", "account-terminal-gone", "terminal-folder", "short", "short-path", "short-none", "short-problem", "short-other", "short-missing", "start-options", "start-options-warning", "start-options-wrong", "start-options-newer", "start-options-pasted",
        "past", "past-empty", "past-off", "past-kept", "past-gone", "past-hidden", "past-hidden-many", "past-left", "left", "left-stopped", "left-empty", "stopped", "stopped-chosen", "stopped-opened", "stopped-empty", "past-settings", "muted-settings", "muted-kept", "muted-levels", "claude-hidden",
        "add-kimi", "news", "limits", "limit", "subscriptions", "tools", "copy-tools", "add-tool", "add-hook", "skill-finder", "skill-finder-files", "skill-update", "combine", "tool-sets", "assistant-files", "assistant-files-hermes", "assistant-files-changed", "ask-assistant", "code-settings", "code-settings-codex", "services", "service", "service-new", "service-more", "service-from", "service-compare", "past-map", "service-choice", "service-desktop", "code-settings-antigravity", "savings", "metrics", "own-figures", "own-command", "computers", "phone", "phone-off", "planned", "planned-new", "planned-event", "terminals", "terminals-two", "terminals-empty", "saved-commands", "live", "live-new", "live-waiting", "live-done", "live-two", "risk-chat", "crew", "crew-empty", "crew-agents", "crew-agent", "crew-memory", "crew-task", "risk", "remote-control", "projects", "project-details", "commands", "kimi-page", "kimi-signin", "grok-signin", "chats", "chat", "hand-over", "hand-over-end", "helpers", "files", "files-many", "files-other", "files-odd", "secrets", "secrets-found", "secrets-looking", "secrets-none", "secrets-failed", "secrets-harmless", "agents", "answers", "ask", "ask-codex", "ask-question",
        "ask-plan", "ask-hold", "claude-update", "claude-closed", "others-closed", "others-hidden", "faults", "ask-usage", "ask-usage-space",
        "many", "many-cards", "many-lines", "many-drag", "many-cards-drag", "many-tag", "many-sorted", "many-details", "many-account", "several", "several-one", "several-none", "several-actions", "several-closed", "several-failed", "several-failed-bar", "several-busy", "several-details", "many-several", "online", "share", "shares", "setup", "google-project", "login-file", "storage-service",
        "how-to", "how-to-open", "how-to-demo", "info", "guide", "guide-done", "guide-none", "guide-import", .. DemoScenes.All.Select(s => "demo-" + s.Key),
        "status-line", "status-line-space", "status-line-end", "status-line-other", "status-line-ours", "status-line-agy", "status-line-codex"
    ];
    private static string ViewNames => Phrase.Of($"{string.Join(Phrase.Comma, Views[..^1])} or {Views[^1]}");

    /// Windows puts whatever a page calls a link between quotes in a command line, and a quote in it would begin other options. So nothing else may stand beside it.
    public static bool IsLinkMisused(string[] args) => args.Contains("--link") && !(args is ["--link", var link] && (ChatLink.Parse(link) is not null || ServiceShare.FromLink(link) is not null));

    public static Options Parse(string[] args)
    {
        var options = new Options();
        for (var i = 0; i < args.Length; i++)
        {
            var option = args[i];
            string Next(string what) => ++i < args.Length ? args[i] : throw new GraftException(Phrase.Of($"{option} needs {what}."));
            options = args[i] switch
            {
                "--background" => options with { Background = true },
                WithoutWindow => options with { Background = true, NoWindow = true },
                InTaskbar => options with { Background = true, NoWindow = true, Minimized = true },
                BehindOthers => options with { Background = true, NoWindow = true, Behind = true },
                "--demo" => options with { Demo = true },
                "--screenshot" => options with { Screenshot = Next(Phrase.Of("a file name ending in .png")) },
                "--theme" => options with { Theme = Next(Phrase.Of("light or dark")) },
                "--scene" => options with { Scene = DemoScenes.Of(Next(DemoScenes.Names)) ?? throw new GraftException(Phrase.Of($"--scene needs {DemoScenes.Names}.")) },
                "--view" => options with { View = Next(ViewNames) },
                "--text-scale" => options with { TextScale = Percent(Next(Phrase.Of("a percentage from 100 to 225"))) },
                "--language" => options with { Language = Next(Phrase.Of("a language such as ar, or a file ending in .po")) },
                "--size" => options with { Size = SizeIn(Next(Phrase.Of("a width and a height, such as 860x700"))) },
                "--open" => options with { Open = (Providers.Parse(Next(Phrase.Of("an app and an account name"))), Next(Phrase.Of("an account name"))) },
                "--link" when i + 1 < args.Length && ServiceShare.FromLink(args[i + 1]) is not null => options with { ServiceLink = args[++i] },
                "--link" => options with { Link = ChatLink.Parse(Next(Phrase.Of("a link"))) ?? throw new GraftException(Phrase.Of("This isn’t a link to a conversation that OmniGraft knows.")) },
                _ => throw new GraftException(Phrase.Of($"OmniGraft doesn't know the option '{args[i]}'.")),
            };
        }
        if (options.Theme is not (null or "light" or "dark")) throw new GraftException(Phrase.Of("--theme needs light or dark."));
        if (options.View is not null && !Views.Contains(options.View.Split('+')[0]) || options.View is not null && options.Screenshot is null)
            throw new GraftException(Phrase.Of($"--view needs {ViewNames}, and --screenshot."));
        if (!options.Demo && (options.Screenshot ?? options.Theme) is not null || !options.Demo && (options.TextScale is not null || options.Size is not null || options.Language is not null))
            throw new GraftException(Phrase.Of("--screenshot, --theme, --text-scale, --size and --language only work together with --demo."));
        if (options.Scene is not null && (!options.Demo || options.View is not null)) throw new GraftException(Phrase.Of("--scene only works together with --demo, and not with --view."));
        if (options.Open is not null && (options.Demo || options.Background))
            throw new GraftException(Phrase.Of("--open can't be combined with other options."));
        return options;
    }

    private static double Percent(string text) =>
        double.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value is >= 100 and <= 225
            ? value / 100 : throw new GraftException(Phrase.Of("--text-scale needs a percentage from 100 to 225."));

    private static System.Windows.Size SizeIn(string text) =>
        text.Split('x') is [var wide, var high] && int.TryParse(wide, out var width) && int.TryParse(high, out var height) && width is >= 200 and <= 4000 && height is >= 200 and <= 4000
            ? new(width, height) : throw new GraftException(Phrase.Of("--size needs a width and a height, such as 860x700."));
}
