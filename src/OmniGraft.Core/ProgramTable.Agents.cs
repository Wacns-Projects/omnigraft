using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace OmniGraft.Core;

/// Which agents run now, and whether a program is shown somewhere.
internal sealed partial class ProgramTable
{
    /// The home doesn't change while a command runs. What it was started with isn't kept.
    private readonly Dictionary<ProgramId, AgentCommand?> commands = [];

    public AgentCommand? CommandOf(ProgramNow program)
    {
        if (!commands.TryGetValue(program.Id, out var its)) commands[program.Id] = its = Command(program);
        // "?" is only a sign of ours that its folder isn't known, whatever folder it runs in.
        return its is null ? null : its with { Folder = its.Folder.Length > 0 ? "" : RunningCommands.FolderOf(program.Id.Number) };
    }

    private AgentCommand? Command(ProgramNow program)
    {
        var name = program.Name.ToLowerInvariant();
        Provider? app = name switch
        {
            "claude" => Provider.Claude, "codex" or "chatgpt" => Provider.ChatGpt, "agy" or "antigravity" => Provider.Antigravity, "agent-host" => Provider.Grok,
            _ => name.StartsWith("language_server", StringComparison.Ordinal) ? Provider.Antigravity : CommandInUse.Named(name),
        };
        if (app is null && name is not ("node" or "bun")) return null;
        try
        {
            using var own = Process.GetCurrentProcess();
            using var process = Process.GetProcessById(program.Id.Number);
            // Another person's can't be at work in these folders.
            if (process.SessionId != own.SessionId) return null;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return null; } // It has ended.
        // Others have programs of these names. One whose file Windows doesn't say may be it.
        if (CommandInUse.Named(name) is not null && !MayBeAgent(program)) return null;
        var words = CommandLine.Of(program.Id.Number);
        // The windows and helpers of an app made with Electron.
        if (words?.Any(w => w.StartsWith("--type=", StringComparison.Ordinal)) == true) return null;
        if (app is null && words is not null && (app = InNode(words)) is null) return null;
        var (hasEnded, text) = RunningCommands.VariablesOf(program.Id.Number);
        if (hasEnded) return null;
        var variables = text?.Split('\0');
        // OmniGraft started it to read something.
        if (variables?.Contains($"{RunningCommands.Mark}=1") == true) return null;
        var about = About(program.Id);
        return new(app, app is { } known && variables is not null ? HomeOf(known, variables) : "", WorksWhereItRuns(name, words) && about is { IsConsole: true } ? "" : "?") { OpenApp = OpenApp(name, words, about is { File: { Length: > 0 } file } && IsForWindows(file)) };
    }

    /// The name a person knows an open app by, also for its server, or "" for a command that somebody works with and for what can't be told.
    internal static string OpenApp(string name, string[]? words, bool isForWindows)
    {
        name = name.ToLowerInvariant();
        if (name.StartsWith("language_server", StringComparison.Ordinal)) return "Antigravity";
        if (isForWindows) return name switch { "chatgpt" => "ChatGPT", "antigravity" => "Antigravity", "claude" => "Claude", _ => "" };
        if (words is null || name is not "codex" && !(name is "node" or "bun" && InNode(words) == Provider.ChatGpt)) return "";
        // Only as the command itself. A question to Codex can have this word in it.
        return words.Skip(name == "codex" ? 1 : 2).FirstOrDefault(w => !w.StartsWith('-') && !w.Contains('=')) == "app-server" ? "Codex" : "";
    }

    /// An app or a server has conversations of many folders, and what stands behind a command can lead it to another one. So only a command alone, in Node with its script, tells.
    internal static bool WorksWhereItRuns(string name, string[]? words) => words is not null && !name.StartsWith("language_server", StringComparison.OrdinalIgnoreCase) && words.Length <= (name is "node" or "bun" ? 2 : 1);

    /// Some come from npm and run in Node or Bun.
    internal static Provider? InNode(string[] words)
    {
        foreach (var word in words.Skip(1).Take(4).Select(w => w.Replace('/', '\\')))
            foreach (var (part, app) in new[] { (@"\@anthropic-ai\claude-code\", Provider.Claude), (@"\@openai\codex\", Provider.ChatGpt), (@"\@moonshot-ai\kimi-code\", Provider.Kimi) })
                if (word.Contains(part, StringComparison.OrdinalIgnoreCase)) return app;
        return null;
    }

    /// The same folder that TokenRecords.Home gives for an account, or "" when it can't be told.
    internal static string HomeOf(Provider app, IEnumerable<string> variables)
    {
        var all = variables.Select(v => v.Split('=', 2)).Where(v => v is [{ Length: > 0 }, { Length: > 0 }]).DistinctBy(v => v[0], StringComparer.OrdinalIgnoreCase).ToDictionary(v => v[0], v => v[1], StringComparer.OrdinalIgnoreCase);
        var home = AppParts.HomeVariable(app) is { } name && all.TryGetValue(name, out var chosen) ? chosen
            : !all.TryGetValue("USERPROFILE", out var person) ? ""
            : app switch { Provider.Claude => Path.Combine(person, ".claude"), Provider.ChatGpt => Path.Combine(person, ".codex"), Provider.Antigravity => Path.Combine(person, ".gemini"), _ => KimiGrok.FolderOf(app, person) };
        return Path.IsPathFullyQualified(home) ? home : "";
    }

    public bool? IsUnseen(ProgramId program) => (consoles ?? ConsoleHelper.Shared)?.StateOf(program.Number) switch
    {
        ConsoleState.None => true,
        // That of a terminal's tab has no window in an older Windows, but then its host was started to draw none.
        ConsoleState.WithoutWindow => HostOf(program.Number) is { } host && CommandLine.Of(host) is { } words && Path.GetFileNameWithoutExtension(words[0]).Equals("conhost", StringComparison.OrdinalIgnoreCase)
            && !words.Contains("--headless", StringComparer.OrdinalIgnoreCase),
        ConsoleState.WithWindow => false,
        _ => null,
    };

    /// The program of Windows that keeps the console of this one, or null.
    private static int? HostOf(int process)
    {
        try
        {
            using var its = Process.GetProcessById(process);
            // ProcessConsoleHostProcess. The last two bits are signs.
            return NtQueryInformationProcess(its.SafeHandle, 49, out var host, nint.Size, out _) == 0 && ((int)host & ~3) is > 0 and var number ? number : null;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { return null; }
    }

    [DllImport("ntdll.dll")] private static extern int NtQueryInformationProcess(SafeHandle process, int what, out nint about, int size, out int written);
}
