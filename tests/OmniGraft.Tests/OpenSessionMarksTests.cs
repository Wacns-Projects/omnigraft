using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// <summary>All ways known to have a session of Kimi or Grok open, with made-up programs. Only when none of them can be is it closed.</summary>
public sealed class OpenSessionMarksTests : IDisposable
{
    private const string Session = "00000000-0000-4000-8000-000000000001", Helper = "00000000-0000-4000-8000-000000000002";
    private static readonly DateTimeOffset Began = new(2030, 5, 14, 11, 0, 0, default);
    private readonly string root = Path.Combine(Path.GetTempPath(), "og-marks-" + Guid.NewGuid().ToString("N"));
    public OpenSessionMarksTests() => Directory.CreateDirectory(root);
    public void Dispose() => Files.DeleteTree(root);

    /// A program with the number 7. Mark is what the app noted: the number and when, or text that can't be read.
    public sealed record Way(string What, Provider App, string Program = "", string? File = null, string[]? Words = null, string? Mark = null, bool IsHere = true, bool IsClosed = false, string Says = "", string? Editor = null, string Has = "moonshot-ai.kimi-code-0.11.4", string? Variable = null) { public override string ToString() => $"{App}: {What}"; }

    private static string Lock(int pid, int hours = 0, string? pc = null) => JsonSerializer.Serialize(new { pid, startedAt = Began.AddHours(hours).ToUnixTimeMilliseconds(), hostname = pc ?? Environment.MachineName });
    private static string List(string id, int pid) => JsonSerializer.Serialize(new[] { new { session_id = id, pid, opened_at = Began } });

    private static readonly Way[] All =
    [
        new("nothing runs", Provider.Kimi, IsClosed: true),
        new("a left lock and nothing runs", Provider.Kimi, Mark: Lock(8), IsClosed: true),
        new("a lock whose number another program has now", Provider.Kimi, "notepad", Mark: Lock(7, -2), IsClosed: true),
        new("a lock of any program that runs", Provider.Kimi, "somebody", Mark: Lock(7), Says: "noted that it is open"),
        new("a lock that can't be read", Provider.Kimi, Mark: "{", Says: "can't tell in which program"),
        new("a lock without a number", Provider.Kimi, Mark: "{}", Says: "can't tell in which program"),
        new("a lock of another PC", Provider.Kimi, Mark: Lock(8, 0, "ANOTHER"), Says: "can't tell in which program"),
        new("a terminal without a lock", Provider.Kimi, "kimi", Says: "may have it open: kimi."),
        new("a terminal and a left lock", Provider.Kimi, "kimi", Mark: Lock(8)),
        new("a download with its own name", Provider.Kimi, "kimi-windows-x64"),
        new("the desktop app", Provider.Kimi, "Kimi Code"),
        new("the desktop app, preview", Provider.Kimi, "Kimi Code Preview", Mark: Lock(8)),
        new("VS Code with Kimi", Provider.Kimi, "Code", Editor: ".vscode", Says: "An editor can have it open"),
        new("VS Code without Kimi", Provider.Kimi, "Code", Editor: ".vscode", Has: "other.tool-1.0.0", IsClosed: true),
        new("VS Code with an empty folder", Provider.Kimi, "Code", Editor: ".vscode", Has: "", IsClosed: true),
        new("Insiders with Kimi", Provider.Kimi, "Code - Insiders", Editor: ".vscode-insiders"),
        new("Insiders without Kimi", Provider.Kimi, "Code - Insiders", Editor: ".vscode-insiders", Has: "a", IsClosed: true),
        new("Cursor with Kimi", Provider.Kimi, "Cursor", Editor: ".cursor"),
        new("Cursor without Kimi", Provider.Kimi, "Cursor", Editor: ".cursor", Has: "a", IsClosed: true),
        new("Windsurf with Kimi", Provider.Kimi, "Windsurf", Editor: ".windsurf"),
        new("Windsurf without Kimi", Provider.Kimi, "Windsurf", Editor: ".windsurf", Has: "a", IsClosed: true),
        new("VSCodium with Kimi", Provider.Kimi, "VSCodium", Editor: ".vscode-oss"),
        new("VSCodium without Kimi", Provider.Kimi, "VSCodium", Editor: ".vscode-oss", Has: "a", IsClosed: true),
        new("Kimi only in another editor", Provider.Kimi, "Code", Editor: ".cursor"),
        new("VS Code with other extensions", Provider.Kimi, "Code", Editor: ".vscode", Has: "a", Words: ["code", "--extensions-dir=C:\\x"]),
        new("VS Code with other extensions, in two words", Provider.Kimi, "Code", Editor: ".vscode", Has: "a", Words: ["code", "--extensions-dir", "x"]),
        new("VS Code with an extension in the making", Provider.Kimi, "Code", Editor: ".vscode", Has: "a", Words: ["code", "--extensionDevelopmentPath=x"]),
        new("VS Code with a variable", Provider.Kimi, "Code", Editor: ".vscode", Has: "a", Variable: "VSCODE_EXTENSIONS=C:\\x"),
        new("VS Code that is portable", Provider.Kimi, "Code", File: @"portable\Code.exe", Editor: ".vscode", Has: "a"),
        new("VS Code that says nothing", Provider.Kimi, "Code", File: "", Editor: ".vscode", Has: "a"),
        new("an editor whose folder isn't known", Provider.Kimi, "Kiro", Editor: ".kiro", Has: "a"),
        new("VS Code and a left lock", Provider.Kimi, "Code", Editor: ".vscode", Mark: Lock(8)),
        new("an editor without its folder", Provider.Kimi, "Cursor"),
        new("npm", Provider.Kimi, "node", Words: ["node", @"C:\npm\node_modules\@moonshot-ai\kimi-code\dist\main.mjs"]),
        new("npm in Bun", Provider.Kimi, "bun", Words: ["bun", "--smol", "-r", "a", "-r", "b", "C:/x/@moonshot-ai/kimi-code/dist/main.mjs"]),
        new("Node that says nothing", Provider.Kimi, "node"),
        new("Node of somebody else that says nothing", Provider.Kimi, "node", IsHere: false, IsClosed: true),
        new("Node with something else", Provider.Kimi, "node", Words: ["node", "server.js"], IsClosed: true),
        new("a terminal of Grok", Provider.Kimi, "grok", IsClosed: true),

        new("nothing runs", Provider.Grok, IsClosed: true),
        new("a left entry and nothing runs", Provider.Grok, Mark: List(Session, 8), IsClosed: true),
        new("an entry of a program that runs", Provider.Grok, "somebody", Mark: List(Session, 7), Says: "noted that it is open"),
        new("an entry of its helper", Provider.Grok, "somebody", Mark: List(Helper, 7), Says: "noted that it is open"),
        new("an entry of another session", Provider.Grok, "somebody", Mark: List("other", 7), IsClosed: true),
        new("a list that can't be read", Provider.Grok, Mark: "[", Says: "can't be read"),
        new("a terminal", Provider.Grok, "grok"),
        new("agent stdio in an editor and a left entry", Provider.Grok, "grok", Words: ["grok", "agent", "stdio"], Mark: List(Session, 8), Says: "may have it open: grok."),
        new("the leader without a window", Provider.Grok, "grok", Words: ["grok", "agent", "leader"], Mark: List(Session, 8), Says: "grok leader kill"),
        new("a download of WinGet", Provider.Grok, "grok-1.0.116-windows-x86_64"),
        new("the name gork", Provider.Grok, "gork"),
        new("its helper", Provider.Grok, "agent-host"),
        new("the name agent", Provider.Grok, "agent", File: @"bin\agent.exe", Mark: List(Session, 8)),
        new("the name agent, from npm", Provider.Grok, "agent", File: @"node_modules\@xai-official\agent.exe"),
        new("the name agent, from WinGet", Provider.Grok, "agent", File: @"Packages\xAI.GrokBuild_Source\agent.exe"),
        new("an agent that says nothing", Provider.Grok, "agent", File: ""),
        new("an agent of somebody else that says nothing", Provider.Grok, "agent", File: "", IsHere: false, IsClosed: true),
        new("an agent of others", Provider.Grok, "agent", File: @"others\agent.exe", IsClosed: true),
        new("VS Code", Provider.Grok, "Code", IsClosed: true),
        new("a terminal of Kimi", Provider.Grok, "kimi", IsClosed: true),
        new("another app", Provider.Antigravity),
    ];
    public static IEnumerable<object[]> Ways => All.Select(w => new object[] { w });

    [Theory, MemberData(nameof(Ways), DisableDiscoveryEnumeration = true)]
    public void Only_a_sure_one_is_closed(Way way)
    {
        foreach (var file in new[] { @"bin\grok.exe", @"bin\agent.exe", @"others\agent.exe", @"node_modules\@xai-official\agent.exe", @"Packages\xAI.GrokBuild_Source\agent.exe", @"portable\data\x" })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(root, file))!);
            File.WriteAllText(Path.Combine(root, file), "");
        }
        var mark = Path.Combine(root, way.App == Provider.Kimi ? $@"locks\sessions\{Session}.lock" : "active_sessions.json");
        Directory.CreateDirectory(Path.GetDirectoryName(mark)!);
        if (way.Mark is not null) File.WriteAllText(mark, way.Mark);
        if (way.Editor is not null) Directory.CreateDirectory(Path.Combine(root, way.Editor, "extensions", way.Has));
        var isEditor = way.App == Provider.Kimi && way.Program is not ("" or "node");
        var open = new OpenSessions(() => [(1, "explorer", true), .. way.Program.Length > 0 ? new[] { (7, way.Program, way.IsHere) } : []], _ => way.File is { Length: > 0 } file ? Path.Combine(root, file) : way.File ?? (isEditor ? Path.Combine(root, "others", "x.exe") : null),
            _ => way.Words ?? (isEditor ? ["x"] : null), _ => ["USERPROFILE=" + root, way.Variable ?? "A=B"], id => id == 7 && way.Program.Length > 0 ? Began : null);
        var why = open.WhyNotClosed(way.App, root, [Session, Helper]);
        Assert.Equal((way.ToString(), way.IsClosed), (way.ToString(), why is null));
        Assert.Contains(way.Says, why ?? "");
    }

    [Fact]
    public void Without_a_list_of_programs_nothing_is_sure() =>
        Assert.Contains("which programs run", new OpenSessions(() => [], _ => null, _ => null, _ => null, _ => null).WhyNotClosed(Provider.Kimi, root, [Session]));

    [Fact]
    public void The_programs_of_this_PC_can_be_asked()
    {
        // What it says depends on what runs here.
        var why = new OpenSessions().WhyNotClosed(Provider.Grok, root, [Session]);
        Assert.True(why is null || why.Contains("may have it open"));
    }
}
