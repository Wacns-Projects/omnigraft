using System.Diagnostics;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>Whether a session can go on without asking for permissions, now or after a key press.</summary>
public enum ClaudeBypass { Unknown, No, Yes }

/// <summary>What the program that stays with a session says of it first.</summary>
public sealed record SayHello(string Home, ClaudeBypass Bypass);

/// <summary>A text for the session with this id.</summary>
public sealed record SayText(string Id, string Session, string Text);

/// <summary>The other end of the entry for messages: Claude Code starts "omnigraft hook listen claude …" with a session, and it stays until that ends.
/// It hands over what the app sends to its own session, in the way that Claude Code describes for a script of a session. The key for that never
/// leaves this program. Whatever goes wrong, it says nothing and ends well.</summary>
public static class HookListen
{
    private static readonly TimeSpan Again = TimeSpan.FromSeconds(3), Patience = TimeSpan.FromSeconds(5);
    /// How long Claude Code has to hang up on a wrong key. A test gives it longer.
    internal static TimeSpan ToRefuse { get; set; } = TimeSpan.FromMilliseconds(300);
    /// A session that is older when this program begins can have been changed since it began.
    internal static readonly TimeSpan JustBegun = TimeSpan.FromSeconds(30);
    private const int Version = 1;

    public static string PipeName(string instance) => $"OmniGraft.App.{instance.ToUpperInvariant()}.Say";
    /// Tells every one that runs from this file to end, also those that aren't connected, and every "omnigraft mcp" of it. Another OmniGraft in the same folder has the same.
    public static string EndName(string program) => $@"Local\OmniGraft.Say.End.{HookFile.HomeId(program)}";

    /// Ends them all, and those that begin before this is disposed.
    public static IDisposable EndAll(string program)
    {
        try
        {
            var end = EndOf(program);
            end.Set();
            return new Ends(end);
        }
        // Something else has that name. Nothing that is taken away or updated afterwards may fail for it.
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException) { return new Ends(null); }
    }

    /// The one that comes first makes it. Made in a session that runs as administrator, it would otherwise be closed to all others of the person.
    internal static EventWaitHandle EndOf(string program)
    {
        using var me = WindowsIdentity.GetCurrent();
        var rights = new EventWaitHandleSecurity();
        rights.AddAccessRule(new(me.User!, EventWaitHandleRights.FullControl, AccessControlType.Allow));
        return EventWaitHandleAcl.Create(false, EventResetMode.ManualReset, EndName(program), out _, rights);
    }

    private sealed class Ends(EventWaitHandle? end) : IDisposable { public void Dispose() { end?.Reset(); end?.Dispose(); } }

    internal static async Task RunAsync(string[] args, Stream input, string app)
    {
        // Otherwise the session's folder couldn't be moved or deleted for as long as this runs.
        Directory.SetCurrentDirectory(Environment.SystemDirectory);
        if (HookCall.ParentOf(Environment.ProcessId) is not var (parent, started)) return;
        await RunAsync(args, input, app, Environment.ProcessPath!, parent, started, Environment.GetEnvironmentVariable, DateTimeOffset.Now);
    }

    internal static async Task RunAsync(string[] args, Stream input, string app, string program, int parent, DateTimeOffset started, Func<string, string?> variable, DateTimeOffset now)
    {
        if (args is not ["claude", { Length: 16 } instance, { Length: 16 } id] || !(instance + id).All(char.IsAsciiHexDigit)) return;
        using var asked = await JsonDocument.ParseAsync(input);
        var about = asked.RootElement;
        if (about.Field("hook_event_name").Text() != "SessionStart" || variable("CLAUDE_CODE_MESSAGING_SOCKET") is not { } inbox || variable("CLAUDE_CODE_MESSAGING_TOKEN") is not { Length: > 0 } key
            || !inbox.StartsWith(Pipes, StringComparison.OrdinalIgnoreCase)) return;
        var home = variable("CLAUDE_CONFIG_DIR") is { Length: > 0 } chosen ? chosen : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
        if (!HookFile.HomeId(home).Equals(id, StringComparison.OrdinalIgnoreCase) || await ClaudeSession.FindAsync(home, parent, started) is not { IsInTerminal: true }) return;

        using var ended = new CancellationTokenSource();
        void End() { try { ended.Cancel(); } catch (ObjectDisposedException) { } }
        using var claude = Process.GetProcessById(parent);
        claude.EnableRaisingEvents = true;
        claude.Exited += (_, _) => End();
        if (claude.HasExited) return;
        using var end = EndOf(program);
        var waits = ThreadPool.RegisterWaitForSingleObject(end, (_, _) => End(), null, Timeout.Infinite, true);
        try
        {
            // The first one stays. It saw how the session began, and serves it also after /clear and /resume.
            using var only = new Mutex(false, $@"Local\OmniGraft.Say.{parent}.{started.ToFileTime()}", out var isFirst);
            if (!isFirst) return;
            var bypass = now - started > JustBegun || about.Field("source").Text() is not ("startup" or "resume") ? ClaudeBypass.Unknown
                : ClaudeSettings.CanBypass(CommandLine.Of(parent), home, about.Field("cwd").Text() ?? "");
            await ServeAsync(PipeName(instance), app, new(id, bypass), text => PostAsync(inbox[Pipes.Length..], key, text, ended.Token), ended.Token);
        }
        catch (OperationCanceledException) { }
        finally { waits.Unregister(null); }
    }

    private const string Pipes = @"\\.\pipe\";

    /// OmniGraft can be closed and started again meanwhile.
    private static async Task ServeAsync(string name, string app, SayHello hello, Func<SayText, Task<bool>> post, CancellationToken ended)
    {
        var refused = 0;
        while (true)
        {
            try
            {
                using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.ConnectAsync(TimeSpan.FromMilliseconds(100), ended);
                refused = 0;
                // Before a word is said.
                if (HookCall.IsServer(pipe, app))
                {
                    await HookCall.SendAsync(pipe, Write(hello), ended);
                    while (await HookCall.ReceiveAsync(pipe, ended) is { } said)
                    {
                        using var read = JsonDocument.Parse(said);
                        if (read.RootElement.Field("v").Number() != Version || read.RootElement.Field("do").Text() == "end") return;
                        if (ReadText(read.RootElement) is not { } text) continue;
                        var isWritten = await post(text);
                        await HookCall.SendAsync(pipe, HookCall.Json(json =>
                        {
                            json.WriteNumber("v", Version);
                            json.WriteString("id", text.Id);
                            json.WriteBoolean("written", isWritten);
                        }), ended);
                    }
                }
            }
            // One of the two runs as administrator, and that doesn't change while they do.
            catch (UnauthorizedAccessException) { if (++refused == 5) return; }
            catch (Exception e) when (e is IOException or TimeoutException or JsonException or InvalidOperationException) { }
            await Task.Delay(Again, ended);
        }
    }

    /// False when it surely wasn't taken. Nothing tells whether a text that was written is held back or refused.
    internal static async Task<bool> PostAsync(string inbox, string key, SayText text, CancellationToken ended)
    {
        using var late = CancellationTokenSource.CreateLinkedTokenSource(ended);
        late.CancelAfter(Patience);
        var isWritten = false;
        try
        {
            using var pipe = new NamedPipeClientStream(".", inbox, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await pipe.ConnectAsync(late.Token);
            byte[] both = [.. HookCall.Json(json => { json.WriteString("type", "auth"); json.WriteString("token", key); }), (byte)'\n', .. HookCall.Json(json =>
            {
                json.WriteString("type", "user");
                json.WriteStartObject("message");
                json.WriteString("role", "user");
                json.WriteString("content", text.Text);
                json.WriteEndObject();
                json.WriteString("session_id", text.Session);
            }), (byte)'\n'];
            await pipe.WriteAsync(both, late.Token);
            await pipe.FlushAsync(late.Token);
            isWritten = true;
            // It hangs up at once on a wrong key, and says nothing otherwise.
            using var soon = CancellationTokenSource.CreateLinkedTokenSource(late.Token);
            soon.CancelAfter(ToRefuse);
            return await pipe.ReadAsync(new byte[1], soon.Token) > 0;
        }
        catch (OperationCanceledException) when (!ended.IsCancellationRequested) { return isWritten; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or TimeoutException) { return false; }
    }

    internal static byte[] Write(SayHello hello) => HookCall.Json(json =>
    {
        json.WriteNumber("v", Version);
        json.WriteString("home", hello.Home);
        json.WriteString("bypass", hello.Bypass switch { ClaudeBypass.No => "no", ClaudeBypass.Yes => "yes", _ => "unknown" });
    });

    /// Null when it isn't one of ours.
    public static SayHello? ReadHello(byte[] bytes)
    {
        try
        {
            using var read = JsonDocument.Parse(bytes);
            return read.RootElement.Field("v").Number() == Version && read.RootElement.Field("home").Text() is { Length: > 0 } home
                ? new(home, read.RootElement.Field("bypass").Text() switch { "no" => ClaudeBypass.No, "yes" => ClaudeBypass.Yes, _ => ClaudeBypass.Unknown }) : null;
        }
        catch (JsonException) { return null; }
    }

    public static byte[] Write(SayText text) => HookCall.Json(json =>
    {
        json.WriteNumber("v", Version);
        json.WriteString("do", "say");
        json.WriteString("id", text.Id);
        json.WriteString("session", text.Session);
        json.WriteString("text", text.Text);
    });

    public static byte[] End => HookCall.Json(json => { json.WriteNumber("v", Version); json.WriteString("do", "end"); });

    private static SayText? ReadText(JsonElement all) => all.Field("do").Text() == "say" && all.Field("id").Text() is { Length: > 0 } id && all.Field("session").Text() is { Length: > 0 } session
        && all.Field("text").Text() is { Length: > 0 } text ? new(id, session, text) : null;

    /// Whether the text with this id was written to the session, or null for another answer.
    public static (string Id, bool Written)? ReadAnswer(byte[] bytes)
    {
        try
        {
            using var read = JsonDocument.Parse(bytes);
            return read.RootElement.Field("id").Text() is { } id && read.RootElement.Field("written") is { ValueKind: JsonValueKind.True or JsonValueKind.False } written ? (id, written.GetBoolean()) : null;
        }
        catch (JsonException) { return null; }
    }
}

/// <summary>What the settings of Claude Code say about messages from outside and about permissions.</summary>
public static class ClaudeSettings
{
    /// Null: nothing is said. Otherwise whether every place that says something lets them in, and the person's own does.
    public static bool? LetsIn(string home, string folder)
    {
        bool? mine = null;
        foreach (var (file, isOwn) in Files(home, folder))
        {
            if (Read(file) is not { } all) { if (File.Exists(file)) return false; continue; }
            if (all.Field("crossSessionInbound") is not { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) } said) continue;
            // Claude Code takes a word it doesn't know for "hold".
            if (said.ValueKind != JsonValueKind.String || said.GetString() != "accept") return false;
            if (isOwn) mine = true;
        }
        return mine;
    }

    /// Only that is a no where nothing can have turned it on. The settings can be other ones later, but it is decided when the session begins.
    internal static ClaudeBypass CanBypass(IReadOnlyList<string>? line, string home, string folder)
    {
        if (line is null) return ClaudeBypass.Unknown;
        var isSure = true;
        for (var i = 0; i < line.Count; i++)
        {
            var (name, value) = line[i].IndexOf('=') is > 0 and var at ? (line[i][..at], line[i][(at + 1)..]) : (line[i], i + 1 < line.Count ? line[i + 1] : "");
            if (name.Contains("dangerously", StringComparison.OrdinalIgnoreCase) || name is "--permission-mode" or "--inherit-permission-mode" && value == Bypass) return ClaudeBypass.Yes;
            // Settings of their own, and an agent that can have a mode of its own.
            if (name is "--settings" or "--agent" or "--agents" or "--managed-settings") isSure = false;
        }
        foreach (var (file, _) in Files(home, folder))
            if (Read(file) is { } all)
            {
                if (all.Field("permissions").Field("defaultMode").Text() == Bypass) return ClaudeBypass.Yes;
                if (all.Field("agent") is not null) isSure = false;
            }
            else if (File.Exists(file)) isSure = false;
        return isSure && !IsManagedElsewhere() ? ClaudeBypass.No : ClaudeBypass.Unknown;
    }

    private const string Bypass = "bypassPermissions";

    private static IEnumerable<(string File, bool IsOwn)> Files(string home, string folder)
    {
        yield return (Path.Combine(home, "settings.json"), true);
        // What an organisation sends, as Claude Code keeps it.
        yield return (Path.Combine(home, "remote-settings.json"), false);
        if (Path.IsPathFullyQualified(folder))
            for (var at = folder; at is not null; at = Path.GetDirectoryName(at))
                foreach (var name in new[] { "settings.json", "settings.local.json" })
                    if (Path.Combine(at, ".claude", name) is var file && !Core.Files.Same(file, Path.Combine(home, name))) yield return (file, false);
        var managed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "ClaudeCode");
        yield return (Path.Combine(managed, "managed-settings.json"), false);
        if (Directory.Exists(Path.Combine(managed, "managed-settings.d"))) foreach (var file in Directory.GetFiles(Path.Combine(managed, "managed-settings.d"), "*.json")) yield return (file, false);
    }

    /// An organisation can also set them in the registry.
    private static bool IsManagedElsewhere()
    {
        foreach (var hive in new[] { Microsoft.Win32.Registry.LocalMachine, Microsoft.Win32.Registry.CurrentUser })
            using (var key = hive.OpenSubKey(@"SOFTWARE\Policies\ClaudeCode")) if (key is not null) return true;
        return false;
    }

    private static JsonElement? Read(string file) => JsonFields.ReadFile(file) is { ValueKind: JsonValueKind.Object } all ? all : null;
}
