using System.Runtime.CompilerServices;

namespace OmniGraft.Core;

/// <summary>What works with which app, for docs/what-works.md. Each line asks the code that decides it in OmniGraft, so the table can't promise anything else. In English, as the page is.</summary>
public static class AppTable
{
    /// From is the code that was asked. Why has to know a reason for every app that lacks it.
    internal sealed record Line(string Group, string What, Func<Provider, bool> Has, Func<Provider, string> Why, string From);

    private static Line Of(string group, string what, Func<Provider, bool> has, Func<Provider, string> why, [CallerArgumentExpression(nameof(has))] string from = "") => new(group, what, has, why, from);

    private const string Accounts = "Accounts", Limits = "Limits and cost", Work = "Conversations and agents";
    private const string OnlyCommand = "OmniGraft knows only the command, not a desktop app.";

    internal static IReadOnlyList<Line> Lines { get; } =
    [
        Of(Accounts, "Open the desktop app as an account", AppParts.HasDesktop, _ => "It isn't known yet whether its desktop app can run once for each account without mixing them. The command opens in a terminal instead."),
        Of(Accounts, "Run the command as an account", p => Apps.CliName(p).Length > 0, _ => "It has no command."),
        Of(Accounts, "Sign in from OmniGraft", AppParts.SignsInByCommand, _ => "Its command has no separate sign-in. Open the account and sign in there."),
        Of(Accounts, "Sign in without a terminal, in your browser", AppParts.SignsInHere, p => AppParts.SignsInByCommand(p) ? "The sign-in runs in a terminal that OmniGraft opens." : "Open the account and sign in there."),
        Of(Accounts, "Use a folder you already have as an account", AppParts.CanUseFolder, p => p == Provider.Claude ? "Its app and its command have a folder each. Profiles of Claude Graft can be imported, and the limits of a sign-in in another folder can be shown."
            : "Its app and its command have a folder each, and OmniGraft makes both."),
        Of(Accounts, "Open the web page in a browser of the account's own", AppParts.HasPage, _ => "OmniGraft can't open its maker's web page for its accounts yet."),
        Of(Accounts, "Choose what a terminal may do without asking", p => StartOptions.LevelsOf(p).Count > 0, _ => "Its maker doesn't describe such levels for the command. Options of your own can be typed."),
        Of(Accounts, "Clear caches", AppParts.HasDesktop, _ => $"Only desktop apps keep caches that OmniGraft clears. {OnlyCommand}"),
        Of(Limits, "Show the limits", AppParts.HasLimits, _ => "It writes them down nowhere on this PC. Only a server that it starts itself tells them, and that can renew the sign-in while another copy uses it."),
        Of(Limits, "Limits also count what you use on other devices", p => AppParts.HasLimits(p) && !AppParts.LimitsAreHere(p), p => AppParts.HasLimits(p) ? "They are read from the file that it writes while you use it on this PC, so they are as of then." : "Its limits can't be read yet."),
        Of(Limits, "Limits in the status line of its terminal", AppParts.HasStatusLine, _ => "OmniGraft has no line for its terminal yet."),
        Of(Limits, "Count tokens and what they would cost", AppParts.HasTokens, _ => "OmniGraft can't read its records."),
        Of(Limits, "Tell of faults of the service", p => ServiceStatus.AddressOf(p) is not null, p => p == Provider.Antigravity ? "Google's public status pages cover only its edition for enterprises." : "OmniGraft can't read a status page of its maker yet."),
        Of(Work, "Find, read, export and continue conversations", AppParts.HasConversations, _ => "OmniGraft can't read its records."),
        Of(Work, "Continue one as a copy", ChatResume.CanCopy, _ => "No way to do that with its command is known."),
        Of(Work, "Continue one in another folder", ChatResume.CanMove, p => p switch { Provider.Kimi => "It refuses a conversation of another folder.", Provider.Antigravity => "Its command has no way to say it.", _ => "It isn't known whether it can." }),
        Of(Work, "Continue one with the sign-in of another account", AppParts.CanResumeAsAnother, _ => "No way to do that with its command is known."),
        Of(Work, "Delete one and bring it back", AppParts.CanDeleteChats, _ => "It has all conversations in databases that it goes on writing to."),
        Of(Work, "Copy one to another account", AppParts.CanCopyChats, p => p == Provider.Antigravity ? "It has all conversations in databases that it goes on writing to." : "It writes the ID of a conversation into many of its files, and can have it at xAI too."),
        Of(Work, "Keep copies of them, and take them to another PC", AppParts.HasChatFiles, p => p == Provider.Antigravity ? "It has all conversations in databases that it goes on writing to." : "It isn't known yet how to do that without harming what it keeps."),
        Of(Work, "Show running sessions, and tell when one waits or is done", AppParts.ShowsSessions, _ => "OmniGraft doesn't know yet how to tell whether its sessions work, wait or are done."),
        Of(Work, "Answer an agent and send it a message from OmniGraft", AppParts.HasSessions, p => AppParts.ShowsSessions(p) ? "It has no official way for another program to answer or to send a message in a session that is open." : "OmniGraft can't read its running sessions yet."),
    ];

    private static string Named(string[] apps) => apps.Length > 1 ? $"{string.Join(", ", apps[..^1])} and {apps[^1]}" : apps[0];

    /// The whole page.
    public static string Markdown()
    {
        var apps = Enum.GetValues<Provider>();
        var text = new List<string>
        {
            "# What works with which app", "",
            "What OmniGraft can do with each of the five apps, and why something isn't possible for one. [How OmniGraft works](how-it-works.md) has the details.", "",
            "Not listed are features that don't depend on the app, such as tags, notes, short commands, project folders, subscriptions and backups. Also not listed are imports from other tools, the settings that only one app has, and the server through which an agent can ask OmniGraft.", "",
            "This page is made from OmniGraft's code, and a test compares the two. To change it, change `src/OmniGraft.Core/AppTable.cs`.",
        };
        foreach (var group in Lines.GroupBy(l => l.Group))
        {
            text.AddRange(["", $"## {group.Key}", "", $"| | {string.Join(" | ", apps.Select(Providers.Label))} |", $"|---|{string.Concat(apps.Select(_ => "---|"))}"]);
            text.AddRange(group.Select(l => $"| {l.What} | {string.Join(" | ", apps.Select(p => l.Has(p) ? "Yes" : "No"))} |"));
            text.AddRange(["", "Why not:", ""]);
            foreach (var line in group)
                foreach (var why in apps.Where(p => !line.Has(p)).GroupBy(line.Why))
                    text.Add($"- **{line.What}**, {Named([.. why.Select(Providers.Label)])}: {why.Key}");
        }
        return string.Join("\n", text) + "\n";
    }
}
