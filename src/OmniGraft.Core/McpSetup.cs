using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>What the person adds to Claude Code, the Claude app or Codex, so that they can look up the usage here. OmniGraft never does it.
/// https://code.claude.com/docs/en/mcp, https://modelcontextprotocol.io/docs/develop/connect-local-servers and https://learn.chatgpt.com/docs/extend/mcp</summary>
public static class McpSetup
{
    /// Shown wherever this is set up.
    public const string Sent = "When you ask, the assistant reads your figures here and sends them to its maker: Anthropic for Claude, OpenAI for Codex. "
        + "That holds for all your accounts, also those of the other maker.";
    public const string What = "It gets plans, percentages, times, models, tokens, estimated costs and the names below. OmniGraft gives it no email addresses, account IDs, folders, conversations or sign-ins. "
        + "A name that may come from an email address is sent as a number, until you rename the account.";
    /// Before the lines of SentNames.
    public const string Names = "These names are sent. If one says too much, rename the account first:";
    public const string Reads = "The assistant can only read here: what OmniGraft saved last, and the public status pages of the services. It can’t open, change or sign in to an account.";

    /// An update of OmniGraft ends the program that they started.
    public const string AfterUpdate = "After an update of OmniGraft, sessions that were open can’t look anything up any more. In Claude Code, open /mcp and choose Reconnect. Close Codex or the Claude app and open it again.";

    /// The variables that say where OmniGraft and the usual accounts keep their files, when they are set. Codex hands few of its own on to what it starts,
    /// and an app that was opened in another way may not have them.
    public static IReadOnlyList<KeyValuePair<string, string>> Variables() => Variables(Environment.GetEnvironmentVariable);

    internal static IReadOnlyList<KeyValuePair<string, string>> Variables(Func<string, string?> variable)
    {
        var root = variable("OMNIGRAFT_HOME") is { Length: > 0 } custom ? Path.TrimEndingDirectorySeparator(Files.Full(custom)) : null;
        var all = new List<KeyValuePair<string, string>>();
        if (root is not null) all.Add(new("OMNIGRAFT_HOME", root));
        foreach (var name in new[] { "CLAUDE_CONFIG_DIR", "CODEX_HOME" })
            if (Launcher.ChosenHome(variable(name), root ?? AccountStore.DefaultRoot) is { } home) all.Add(new(name, Path.TrimEndingDirectorySeparator(home)));
        return all;
    }

    // In quotes, because PowerShell would keep a bare -- to itself when the command is a script, as with npm.
    private static string Program(string program) => $"'--' {Commands.Quoted(program)} mcp";
    // It takes everything up to the next option for a variable, so the name can't come right after.
    public static string ClaudeCode(string program, IReadOnlyList<KeyValuePair<string, string>> variables) =>
        $"claude mcp add {(variables.Count == 0 ? "" : $"--env {string.Join(' ', variables.Select(Pair))} ")}--transport stdio --scope user omnigraft {Program(program)}";
    public static string Codex(string program, IReadOnlyList<KeyValuePair<string, string>> variables) =>
        $"codex mcp add omnigraft {string.Concat(variables.Select(v => $"--env {Pair(v)} "))}{Program(program)}";
    private static string Pair(KeyValuePair<string, string> variable) => Commands.Quoted($"{variable.Key}={variable.Value}");
    public const string WithoutClaudeCode = "claude mcp remove omnigraft --scope user", WithoutCodex = "codex mcp remove omnigraft";

    /// The whole of claude_desktop_config.json, when nothing else is in it.
    public static string ClaudeApp(string program, IReadOnlyList<KeyValuePair<string, string>> variables)
    {
        var env = variables.Count == 0 ? "" : $",\n      \"env\": {{ {string.Join(", ", variables.Select(v => $"{Written(v.Key)}: {Written(v.Value)}"))} }}";
        return $$"""
            {
              "mcpServers": {
                "omnigraft": {
                  "command": {{Written(program)}},
                  "args": ["mcp"]{{env}}
                }
              }
            }
            """.ReplaceLineEndings();
    }

    private static string Written(string text) => JsonSerializer.Serialize(text, new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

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
