namespace OmniGraft.Core;

/// <summary>What OmniGraft can do with each app. Of Kimi and Grok it knows only the command in a terminal, the tokens, the conversations and the open sessions so far, and the limits of Grok, and nothing may promise the rest or count it as zero.</summary>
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
    public static bool ShowsSessions(Provider app) => HasSessions(app) || IsOnlyCommand(app) || app == Provider.Antigravity;
    /// Sessions that OmniGraft can also be asked by, and records that can be added from another folder.
    public static bool HasSessions(Provider app) => app is Provider.Claude or Provider.ChatGpt;
    /// A line at the bottom of its terminal that can show the limits.
    public static bool HasStatusLine(Provider app) => !IsOnlyCommand(app);
    /// The app's own way to go on with its command from a phone or a browser. Codex has none that a command turns on.
    public static bool HasRemoteControl(Provider app) => app is Provider.Claude or Provider.Antigravity;
    /// What its command is told for it.
    public static IReadOnlyList<string> RemoteControl(Provider app) => app == Provider.Antigravity ? ["remote-control", "start"] : ["remote-control"];
    /// A web page that opens in a browser of the account's own.
    public static bool HasPage(Provider app) => !IsOnlyCommand(app);
    /// Records whose tokens are counted.
    public static bool HasTokens(Provider app) => app is Provider.Claude or Provider.ChatGpt or Provider.Antigravity or Provider.Kimi or Provider.Grok;
    /// An account can be signed in by the app's command, in a terminal.
    public static bool SignsInByCommand(Provider app) => app is Provider.Claude or Provider.ChatGpt or Provider.Antigravity || IsOnlyCommand(app);

    /// A conversation of one account can be continued with the sign-in of another.
    public static bool CanResumeAsAnother(Provider app) => app == Provider.Claude;
    /// Its sign-in can be done from our window, with the person's browser.
    public static bool SignsInHere(Provider app) => !IsOnlyCommand(app);
    /// A data folder that the person made for a second account can be used where it is. Antigravity has no variable that leads to one.
    public static bool CanUseFolder(Provider app) => HomeVariable(app) is not null;
    /// Each conversation is in files of its own that OmniGraft knows enough of to keep a copy, delete and restore it, and take it to another PC. Antigravity has all in databases it goes on writing to.
    public static bool HasChatFiles(Provider app) => app is Provider.Claude or Provider.ChatGpt;
    public static bool CanDeleteChats(Provider app) => app != Provider.Antigravity;
    public static bool CanCopyChats(Provider app) => app is Provider.Claude or Provider.ChatGpt or Provider.Kimi;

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
