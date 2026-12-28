using System.Text;

namespace OmniGraft.Core;

/// What the omnigraft command prints about it. That stays English.
public static partial class McpSetup
{
    /// For a terminal.
    /// <param name="program">The full path of omnigraft.exe.</param>
    public static string Text(string program, IReadOnlyList<Account> accounts, IReadOnlyList<SentName> names, IReadOnlyList<KeyValuePair<string, string>> variables)
    {
        var (claude, codex) = (ClaudeCode(program, variables), Codex(program, variables));
        var text = new StringBuilder($"""
            Claude Code, the Claude app and Codex can look up your limits, tokens and faults of the services in OmniGraft.

            {Simple(Sent)}
            {Simple(What)}
            {Simple(Reads)}

            {Names}
              {Simple(SentNames.Lines(names)).Replace("\n", "\n  ")}

            OmniGraft doesn't change their settings for it. Add it yourself where you want it. The lines are for PowerShell.

            Claude Code
              {claude}
              To take it out: {WithoutClaudeCode}{Others(Provider.Claude, claude, WithoutClaudeCode)}

            Claude app
              Choose Settings, Developer and Edit Config, and put this into the file. If it has "mcpServers" already, add only the part "omnigraft" there.
              Then quit the Claude app, also by the clock, and open it again. Each account's app has a file of its own.

            {ClaudeApp(program, variables)}

            Codex
              {codex}
              To take it out: {WithoutCodex}{Others(Provider.ChatGpt, codex, WithoutCodex)}

            {Simple(AfterUpdate)}
            Take it out before you remove OmniGraft.
            """);
        return text.ToString().ReplaceLineEndings();

        // Not every terminal shows the curly ones. In a path they have to stay.
        static string Simple(string words) => words.Replace('’', '\'').Replace('“', '"').Replace('”', '"');

        // Each account has settings of its own.
        string Others(Provider app, string line, string without) => string.Concat(accounts.Where(a => a.Provider == app && a is { IsDefault: false, LimitsOnly: false })
            .Select(a => $"\n  As {a.Name}:\n    {As(a, line)}\n    To take it out: {As(a, without)}"));

        static string As(Account account, string line) => $"omnigraft run {Providers.Key(account.Provider)} {account.Name} {line[(line.IndexOf(' ') + 1)..]}";
    }
}
