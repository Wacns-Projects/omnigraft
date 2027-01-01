using System.Text.Encodings.Web;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>What the person adds to Claude Code, the Claude app or Codex, so that they can look up the usage here. OmniGraft never does it.
/// https://code.claude.com/docs/en/mcp, https://modelcontextprotocol.io/docs/develop/connect-local-servers and https://learn.chatgpt.com/docs/extend/mcp</summary>
public static partial class McpSetup
{
    /// Shown wherever this is set up.
    public static string Sent => Phrase.Of("When you ask, the assistant reads your figures here and sends them to its maker: Anthropic for Claude, OpenAI for Codex. That holds for all your accounts, also those of the other maker.");
    public static string What => Phrase.Of("It gets plans, percentages, times, models, tokens, estimated costs and the names below. Unless you allow more in OmniGraft, it gets no email addresses, account IDs, folders, conversations or sign-ins.")
        + " " + Phrase.Of("A name that may come from an email address is sent as a number, until you rename the account.");
    /// Before the lines of SentNames.
    public static string Names => Phrase.Of("These names are sent. If one says too much, rename the account first:");
    public static string Reads => Phrase.Of("The assistant can only read here: what OmniGraft saved last, and the public status pages of the services. It can’t open, change or sign in to an account.") + " " + Phrase.Of("It can do more only after you allow that in OmniGraft.");

    /// An update of OmniGraft ends the program that they started.
    public static string AfterUpdate => Phrase.Of("After an update of OmniGraft, sessions that were open can’t look anything up any more. In Claude Code, open /mcp and choose Reconnect. Close Codex or the Claude app and open it again.");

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
}
