using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>What Claude Code or Codex wants to do. Input is exactly what the tool would get. Helper is the kind of helper agent that asks, or "".
/// Server and Source say where a tool of an MCP server comes from, "" when Claude Code doesn't.</summary>
public sealed record HookRequest(string Home, string Session, string Tool, JsonElement Input, string Folder, string Helper, string Mode, string Server, string Source)
{
    /// Claude or ChatGpt. For Codex, Folder is that of the session: it doesn't say where a command runs.
    public Provider App { get; init; } = Provider.Claude;
    /// It is about to start a helper agent, and asks whether to. Nobody is asked about rights here.
    public bool Holds { get; init; }
    /// These three only for Codex. HelperId is "" when the session itself asks, and Record is the file of whoever asks.
    public string Turn { get; init; } = "";
    public string HelperId { get; init; } = "";
    public string Record { get; init; } = "";
}

public enum HookDecision { None, Allow, Deny }

/// <summary>None: Claude Code or Codex goes on asking by itself. Say is told to the agent with a no. Answers are those to its questions.
/// There is no way to change what was asked for, or to allow more than this once.</summary>
public sealed record HookAnswer(HookDecision Do, string Say = "", IReadOnlyDictionary<string, string>? Answers = null)
{
    public static readonly HookAnswer None = new(HookDecision.None);
}

/// <summary>The other end of the hook a person can turn on: Claude Code starts "omnigraft hook claude …" when it asks for a permission, and Codex
/// "omnigraft hook codex …", and this asks the running app. Whatever goes wrong, it says nothing and ends well, and then their own question is the only one.</summary>
public static class HookCall
{
    public const int Longest = 1 << 20;
    /// One byte of a request can take six between the two, such as \u0027, and some words of our own come on top.
    private const int LongestSent = 6 * Longest + (1 << 16);
    /// Claude Code ends the command after 600 seconds.
    public const int Seconds = 600;
    /// Codex shows its own question only when the command has ended, so it doesn't wait long. The entry says so to the person.
    public const int CodexSeconds = 30;
    internal static readonly TimeSpan Patience = TimeSpan.FromSeconds(Seconds - 10), ToConnect = TimeSpan.FromMilliseconds(300), WhileBusy = TimeSpan.FromSeconds(5);
    /// One that doesn't know the number of the other hands back. So does an app from before Codex.
    private const int Version = 1, OfCodex = 2, OfHolding = 3;

    public static string PipeName(string instance) => $"OmniGraft.App.{instance.ToUpperInvariant()}.Ask";

    /// The app beside the folder of the command.
    public static Task RunAsync(string[] args, Stream input, Stream output) =>
        RunAsync(args, input, output, Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "OmniGraft.exe")), args is ["codex" or "hold", ..] ? TimeSpan.FromSeconds(CodexSeconds) : Patience);

    internal static async Task RunAsync(string[] args, Stream input, Stream output, string app, TimeSpan patience)
    {
        try
        {
            if (args is ["listen", ..]) { await HookListen.RunAsync(args[1..], input, app); return; }
            var holds = args is ["hold", ..];
            if (holds) args = args[1..];
            if (args is not ["claude" or "codex", { Length: 16 } instance, { Length: 16 } home] || !(instance + home).All(char.IsAsciiHexDigit)) return;
            if (await ReadAllAsync(input) is not { } bytes) return;
            using var asked = JsonDocument.Parse(bytes);
            if ((holds ? RequestToStart(asked.RootElement, home, args[0] == "codex") : args[0] == "codex" ? RequestOfCodex(asked.RootElement, home) : Request(asked.RootElement, home)) is not { } request) return;

            using var pipe = new NamedPipeClientStream(".", PipeName(instance), PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await ConnectAsync(pipe, PipeName(instance));
            // Before a word is said.
            if (!IsServer(pipe, app)) return;
            using var late = new CancellationTokenSource(patience);
            await SendAsync(pipe, Write(request), late.Token);
            if (await ReceiveAsync(pipe, late.Token) is { } answer && Decision(request, ReadAnswer(answer)) is { } decision) { await output.WriteAsync(decision); await output.FlushAsync(); }
        }
        catch (Exception e) when (e is not OutOfMemoryException) { }
    }

    /// The app takes one after the other, and is slower on a busy PC. When it doesn't run, Claude Code isn't held up.
    private static async Task ConnectAsync(NamedPipeClientStream pipe, string name)
    {
        try
        {
            using var soon = new CancellationTokenSource(ToConnect);
            await pipe.ConnectAsync(soon.Token);
        }
        catch (OperationCanceledException) when (WaitNamedPipe(@"\\.\pipe\" + name, 1) || Marshal.GetLastPInvokeError() != 2)
        {
            using var later = new CancellationTokenSource(WhileBusy);
            await pipe.ConnectAsync(later.Token);
        }
    }

    private static async Task<byte[]?> ReadAllAsync(Stream input)
    {
        using var all = new MemoryStream();
        var part = new byte[1 << 16];
        while (await input.ReadAsync(part) is > 0 and var read)
        {
            if (all.Length + read > Longest) return null;
            all.Write(part, 0, read);
        }
        return all.ToArray();
    }

    /// Null when it is nothing to be asked about here. In these modes Claude Code never asks, and only wants to know whether to refuse.
    internal static HookRequest? Request(JsonElement asked, string home) =>
        asked.Field("hook_event_name").Text() == "PermissionRequest" && asked.Field("session_id").Text() is { Length: > 0 } session && asked.Field("tool_name").Text() is { Length: > 0 } tool
        && asked.Field("tool_input") is { ValueKind: JsonValueKind.Object } input && (asked.Field("permission_mode").Text() ?? "") is not ("dontAsk" or "bypassPermissions") and var mode
            ? new(home, session, tool, input, asked.Field("cwd").Text() ?? "", asked.Field("agent_type").Text() ?? "", mode,
                asked.Field("mcp_server")?.Field("name").Text() ?? "", asked.Field("mcp_server")?.Field("source").Text() ?? "") : null;

    private static readonly string[] SaidByCodex = ["session_id", "turn_id", "agent_id", "agent_type", "transcript_path", "cwd", "hook_event_name", "model", "permission_mode", "tool_name", "tool_input"];

    /// Null for anything that isn't known, because it could be something the person should be told. Codex then asks by itself.
    internal static HookRequest? RequestOfCodex(JsonElement asked, string home) =>
        asked.ValueKind == JsonValueKind.Object && asked.EnumerateObject().All(f => SaidByCodex.Contains(f.Name))
        && asked.Field("hook_event_name").Text() == "PermissionRequest" && asked.Field("session_id").Text() is { } session && ChatResume.IsId(session) && asked.Field("turn_id").Text() is { } turn
        && asked.Field("transcript_path").Text() is { } record && asked.Field("tool_name").Text() is { } tool && asked.Field("tool_input") is { } input && IsOfCodex(tool, input)
        && (asked.Field("agent_id") is null || asked.Field("agent_id").Text() is { } helper && ChatResume.IsId(helper)) && asked.Field("permission_mode").Text() == "default"
            ? new(home, session, tool, input, asked.Field("cwd").Text() ?? "", asked.Field("agent_type").Text() ?? "", "default", "", "")
                { App = Provider.ChatGpt, Turn = turn, HelperId = asked.Field("agent_id").Text() ?? "", Record = record } : null;

    /// A command with its reason, or a patch. Access to the network also comes as a command, and only its reason tells.
    private static bool IsOfCodex(string tool, JsonElement input) => input.ValueKind == JsonValueKind.Object && input.Field("command").Text() is not null && tool switch
    {
        "Bash" => input.EnumerateObject().All(f => f.Name == "command" || f.Name == "description" && f.Value.ValueKind is JsonValueKind.String or JsonValueKind.Null)
            && !(input.Field("description").Text() ?? "").TrimStart().StartsWith("network-access", StringComparison.OrdinalIgnoreCase),
        "apply_patch" => input.EnumerateObject().All(f => f.Name == "command"),
        _ => false,
    };

    /// What starts a helper agent in each of the two.
    private static bool Starts(string tool, bool isCodex) => isCodex ? tool == "spawn_agent" : tool is "Agent" or "Task";

    internal static HookRequest? RequestToStart(JsonElement asked, string home, bool isCodex) =>
        asked.Field("hook_event_name").Text() == "PreToolUse" && asked.Field("session_id").Text() is { Length: > 0 } session && asked.Field("tool_name").Text() is { } tool && Starts(tool, isCodex)
        && asked.Field("tool_input") is { ValueKind: JsonValueKind.Object } input
            ? new(home, session, tool, input, asked.Field("cwd").Text() ?? "", asked.Field("agent_type").Text() ?? "", asked.Field("permission_mode").Text() ?? "", "", "") { App = isCodex ? Provider.ChatGpt : Provider.Claude, Holds = true } : null;

    /// What Claude Code and Codex read. Null for no decision.
    internal static byte[]? Decision(HookRequest request, HookAnswer answer)
    {
        if (answer.Do == HookDecision.None) return null;
        // Never a yes: that would also skip what they ask by themselves.
        if (request.Holds) return answer.Do != HookDecision.Deny ? null : Json(json =>
        {
            json.WriteStartObject("hookSpecificOutput");
            json.WriteString("hookEventName", "PreToolUse");
            json.WriteString("permissionDecision", "deny");
            json.WriteString("permissionDecisionReason", answer.Say.Length > 0 ? answer.Say : "The user held this helper agent back in OmniGraft.");
            json.WriteEndObject();
        });
        return Json(json =>
        {
            json.WriteStartObject("hookSpecificOutput");
            json.WriteString("hookEventName", "PermissionRequest");
            json.WriteStartObject("decision");
            json.WriteString("behavior", answer.Do == HookDecision.Allow ? "allow" : "deny");
            if (answer.Do == HookDecision.Deny) json.WriteString("message", answer.Say.Length > 0 ? answer.Say : "The user denied this in OmniGraft.");
            // Claude Code wants these two back with the answer. Everything else is never sent, so that what runs is what was asked for.
            else if (request.Tool is "AskUserQuestion" or "ExitPlanMode")
            {
                json.WriteStartObject("updatedInput");
                foreach (var its in request.Input.EnumerateObject()) if (its.Name != "answers" || request.Tool != "AskUserQuestion") its.WriteTo(json);
                if (request.Tool == "AskUserQuestion")
                {
                    json.WriteStartObject("answers");
                    foreach (var (question, choice) in answer.Answers ?? new Dictionary<string, string>()) json.WriteString(question, choice);
                    json.WriteEndObject();
                }
                json.WriteEndObject();
            }
            json.WriteEndObject();
            json.WriteEndObject();
        });
    }

    internal static byte[] Write(HookRequest request) => Json(json =>
    {
        json.WriteNumber("v", request.Holds ? OfHolding : request.App == Provider.ChatGpt ? OfCodex : Version);
        json.WriteString("home", request.Home);
        json.WriteString("session", request.Session);
        json.WriteString("tool", request.Tool);
        json.WritePropertyName("input");
        request.Input.WriteTo(json);
        json.WriteString("folder", request.Folder);
        json.WriteString("helper", request.Helper);
        json.WriteString("mode", request.Mode);
        json.WriteString("server", request.Server);
        json.WriteString("source", request.Source);
        if (request.Holds) json.WriteString("app", request.App == Provider.ChatGpt ? "codex" : "claude");
        if (request.Holds || request.App != Provider.ChatGpt) return;
        json.WriteString("turn", request.Turn);
        json.WriteString("helperId", request.HelperId);
        json.WriteString("record", request.Record);
    });

    /// Null when it isn't one of ours.
    public static HookRequest? ReadRequest(byte[] bytes)
    {
        try
        {
            using var read = JsonDocument.Parse(bytes);
            var all = read.RootElement;
            string Text(string name) => all.Field(name).Text() ?? "";
            if (all.Field("v").Number() == OfHolding)
                return Text("app") is "claude" or "codex" && (Text("app") == "codex") is var ofCodex && Text("home").Length > 0 && Text("session").Length > 0 && Starts(Text("tool"), ofCodex) && all.Field("input") is { ValueKind: JsonValueKind.Object } its
                    ? new(Text("home"), Text("session"), Text("tool"), its.Clone(), Text("folder"), Text("helper"), Text("mode"), "", "") { App = ofCodex ? Provider.ChatGpt : Provider.Claude, Holds = true } : null;
            var isOfCodex = all.Field("v").Number() == OfCodex;
            return (isOfCodex || all.Field("v").Number() == Version) && all.Field("input") is { ValueKind: JsonValueKind.Object } input && Text("home").Length > 0 && Text("session").Length > 0 && Text("tool").Length > 0
                && (!isOfCodex || ChatResume.IsId(Text("session")) && Text("helperId") is var by && (by.Length == 0 || ChatResume.IsId(by)) && Text("turn").Length > 0 && Text("record").Length > 0 && IsOfCodex(Text("tool"), input))
                ? new(Text("home"), Text("session"), Text("tool"), input.Clone(), Text("folder"), Text("helper"), Text("mode"), Text("server"), Text("source"))
                    { App = isOfCodex ? Provider.ChatGpt : Provider.Claude, Turn = Text("turn"), HelperId = Text("helperId"), Record = Text("record") } : null;
        }
        catch (JsonException) { return null; }
    }

    public static byte[] Write(HookAnswer answer) => Json(json =>
    {
        json.WriteNumber("v", Version);
        json.WriteString("do", answer.Do switch { HookDecision.Allow => "allow", HookDecision.Deny => "deny", _ => "none" });
        json.WriteString("say", answer.Say);
        json.WriteStartObject("answers");
        foreach (var (question, choice) in answer.Answers ?? new Dictionary<string, string>()) json.WriteString(question, choice);
        json.WriteEndObject();
    });

    internal static HookAnswer ReadAnswer(byte[] bytes)
    {
        using var read = JsonDocument.Parse(bytes);
        var all = read.RootElement;
        return all.Field("v").Number() != Version ? HookAnswer.None : new(all.Field("do").Text() switch { "allow" => HookDecision.Allow, "deny" => HookDecision.Deny, _ => HookDecision.None }, all.Field("say").Text() ?? "",
            all.Field("answers") is { ValueKind: JsonValueKind.Object } answers ? answers.EnumerateObject().Where(a => a.Value.ValueKind == JsonValueKind.String).ToDictionary(a => a.Name, a => a.Value.GetString()!) : null);
    }

    internal static byte[] Json(Action<Utf8JsonWriter> write)
    {
        using var all = new MemoryStream();
        using (var json = new Utf8JsonWriter(all)) { json.WriteStartObject(); write(json); json.WriteEndObject(); }
        return all.ToArray();
    }

    /// Four bytes with the length, then that many.
    public static async Task SendAsync(Stream pipe, byte[] message, CancellationToken stop)
    {
        var all = new byte[4 + message.Length];
        BinaryPrimitives.WriteInt32LittleEndian(all, message.Length);
        message.CopyTo(all, 4);
        await pipe.WriteAsync(all, stop);
        await pipe.FlushAsync(stop);
    }

    /// Null when the other side ended, or sends more than anything of ours is.
    public static async Task<byte[]?> ReceiveAsync(Stream pipe, CancellationToken stop)
    {
        var length = new byte[4];
        if (await pipe.ReadAtLeastAsync(length, 4, false, stop) < 4) return null;
        var size = BinaryPrimitives.ReadInt32LittleEndian(length);
        if (size is <= 0 or > LongestSent) return null;
        var message = new byte[size];
        return await pipe.ReadAtLeastAsync(message, size, false, stop) < size ? null : message;
    }

    /// The program that called, when it is the one expected, and the one that started it.
    public static (int Process, DateTimeOffset Started)? CallerOf(NamedPipeServerStream pipe, string helper)
    {
        if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var client) || !IsProgram((int)client, helper)) return null;
        return ParentOf((int)client);
    }

    /// The Codex that called, when the one that did is the program expected, and it is the very one that runs this session. Often that is the server
    /// in the background and not the one in the terminal. Asking Windows takes about a quarter of a second.
    public static (int Process, DateTimeOffset Started)? CodexOf(NamedPipeServerStream pipe, string helper, string home, string session) =>
        GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var client) && IsProgram((int)client, helper) ? CodexOf((int)client, home, session) : null;

    internal static (int Process, DateTimeOffset Started)? CodexOf(int client, string home, string session) =>
        ChatResume.IsId(session) && Above(client, "codex") is { } codex && FileHolder.Of(AgentWatch.LockOf(home, session)) == codex.Process ? codex : null;

    /// The nearest program with this name, at most three steps up. Codex starts a shell, which starts ours.
    internal static (int Process, DateTimeOffset Started)? Above(int process, string name)
    {
        for (var steps = 0; steps < 3; steps++)
        {
            if (ParentOf(process) is not { } parent) return null;
            process = parent.Process;
            try
            {
                using var its = Process.GetProcessById(process);
                if (its.StartTime != parent.Started) return null;
                if (its.ProcessName.Equals(name, StringComparison.OrdinalIgnoreCase)) return parent;
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { return null; }
        }
        return null;
    }

    /// Null when it has ended.
    internal static (int Process, DateTimeOffset Started)? ParentOf(int process)
    {
        try
        {
            using var its = Process.GetProcessById(process);
            if (NtQueryInformationProcess(its.SafeHandle, 0, out var about, Marshal.SizeOf<Basic>(), out _) != 0) return null;
            using var parent = Process.GetProcessById((int)about.Parent);
            // The number of one that ended can belong to a newer program.
            return parent.StartTime <= its.StartTime ? (parent.Id, parent.StartTime) : null;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { return null; }
    }

    /// Whether the other end of the pipe is that program.
    internal static bool IsServer(NamedPipeClientStream pipe, string path) => GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var server) && IsProgram((int)server, path);

    private static bool IsProgram(int process, string path)
    {
        try
        {
            using var its = Process.GetProcessById(process);
            return ProcessFile.Of(its) is { Length: > 0 } file && Files.Same(file, path);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { return false; }
    }

    [StructLayout(LayoutKind.Sequential)] private struct Basic { public nint Exit, Block, Affinity, Priority, Id, Parent; }
    [DllImport("ntdll.dll")] private static extern int NtQueryInformationProcess(SafeHandle process, int what, out Basic about, int size, out int written);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] internal static extern bool WaitNamedPipe(string name, uint milliseconds);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetNamedPipeServerProcessId(SafeHandle pipe, out uint process);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetNamedPipeClientProcessId(SafeHandle pipe, out uint process);
}
