namespace OmniGraft.Core;

/// <summary>What OmniGraft can do with each app. Of Kimi and Grok it knows only the command in a terminal, the tokens and the conversations so far, and the limits of Grok, and nothing may promise the rest or count it as zero.</summary>
public static class AppParts
{
    private static bool IsOnlyCommand(Provider app) => app is Provider.Kimi or Provider.Grok;

    /// A desktop app that can be opened as an account. Without one, an account opens in a terminal.
    public static bool HasDesktop(Provider app) => !IsOnlyCommand(app);
    /// Limits that can be read. Kimi's could be asked for only by starting its own server, which can renew the sign-in while another copy of Kimi uses it.
    public static bool HasLimits(Provider app) => app != Provider.Kimi;
    /// They come from a file that the app itself has written, so nobody is asked and the internet isn't needed.
    public static bool LimitsAreHere(Provider app) => app == Provider.Grok;
    /// Records whose conversations are shown.
    public static bool HasConversations(Provider app) => app is Provider.Claude or Provider.ChatGpt or Provider.Antigravity or Provider.Kimi or Provider.Grok;
    /// Sessions that are shown while they run.
    public static bool HasSessions(Provider app) => app is Provider.Claude or Provider.ChatGpt;
    /// A line at the bottom of its terminal that can show the limits.
    public static bool HasStatusLine(Provider app) => !IsOnlyCommand(app);
    /// A web page that opens in a browser of the account's own.
    public static bool HasPage(Provider app) => !IsOnlyCommand(app);
    /// Records whose tokens are counted.
    public static bool HasTokens(Provider app) => app is Provider.Claude or Provider.ChatGpt or Provider.Antigravity or Provider.Kimi or Provider.Grok;
    /// An account can be signed in by the app's command, in a terminal.
    public static bool SignsInByCommand(Provider app) => app is Provider.Claude or Provider.ChatGpt || IsOnlyCommand(app);

    /// The variable that leads the command to another data folder. Antigravity has none and gets a home folder instead.
    public static string? HomeVariable(Provider app) => app switch
    {
        Provider.Claude => "CLAUDE_CONFIG_DIR",
        Provider.ChatGpt => "CODEX_HOME",
        Provider.Kimi => "KIMI_CODE_HOME",
        Provider.Grok => "GROK_HOME",
        _ => null,
    };
}
