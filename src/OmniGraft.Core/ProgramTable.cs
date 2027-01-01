using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>The programs that run on this PC, asked of Windows itself. No port is ever connected to, and nothing is ended but by IHeldProgram.</summary>
/// <param name="consoles">For tests. Otherwise the one that this program uses.</param>
internal sealed partial class ProgramTable(ConsoleHelper? consoles = null) : IProgramTable
{
    /// What doesn't change while a program runs, but for its folder.
    private readonly Dictionary<ProgramId, ProgramFacts> facts = [];
    private readonly Dictionary<ProgramId, Provider?> agents = [];
    /// Whether one that is named like Kimi or Grok is it. Many programs are called agent, and each is asked once.
    private readonly Dictionary<ProgramId, bool?> named = [];

    // All of them at once, with the time each began. Asking for each would need rights and far more time.

    public IReadOnlyList<ProgramNow> All()
    {
        var found = new List<ProgramNow>();
        for (var size = 1 << 20; size <= 1 << 26; size *= 2)
        {
            var place = Marshal.AllocHGlobal(size);
            try
            {
                var said = NtQuerySystemInformation(5, place, size, out _);
                if (said == unchecked((int)0xC0000004)) continue; // It needs more room.
                if (said != 0) break;
                // The places are those of a 64-bit Windows, the only one OmniGraft is made for.
                for (var at = place; ;)
                {
                    var (next, created, number) = (Marshal.ReadInt32(at), Marshal.ReadInt64(at, 32), (int)Marshal.ReadInt64(at, 80));
                    // The first ones are Windows itself, which has no file and no time.
                    if (number > 4 && created > 0 && Marshal.ReadIntPtr(at, 64) is var letters and not 0 && Marshal.PtrToStringUni(letters, (ushort)Marshal.ReadInt16(at, 56) / 2) is var name)
                        found.Add(new(new(number, DateTimeOffset.FromFileTime(created)), (int)Marshal.ReadInt64(at, 88), name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name, Marshal.ReadInt64(at, 8), Marshal.ReadInt64(at, 40) + Marshal.ReadInt64(at, 48)));
                    if (next == 0) break;
                    at += next;
                }
                break;
            }
            finally { Marshal.FreeHGlobal(place); }
        }
        var running = found.Select(p => p.Id).ToHashSet();
        foreach (var gone in facts.Keys.Where(k => !running.Contains(k)).ToList()) facts.Remove(gone);
        foreach (var gone in agents.Keys.Where(k => !running.Contains(k)).ToList()) agents.Remove(gone);
        foreach (var gone in named.Keys.Where(k => !running.Contains(k)).ToList()) named.Remove(gone);
        foreach (var gone in commands.Keys.Where(k => !running.Contains(k)).ToList()) commands.Remove(gone);
        silent.RemoveWhere(p => !running.Contains(p));
        return found;
    }

    public Provider? AgentOf(ProgramNow program)
    {
        if (program.Name.ToLowerInvariant() is not ("codex" or "agy" or "node" or "bun")) return CommandInUse.Named(program.Name) is { } its && IsNamed(its, program) == true ? its : null;
        if (agents.TryGetValue(program.Id, out var known)) return known;
        return agents[program.Id] = Of();

        Provider? Of()
        {
            var name = program.Name.ToLowerInvariant();
            if (name == "codex") return Provider.ChatGpt;
            if (name is "node" or "bun") return CommandLine.Of(program.Id.Number)?.Skip(1).Take(4).Any(a => a.EndsWith(@"\@moonshot-ai\kimi-code\dist\main.mjs", StringComparison.OrdinalIgnoreCase)) == true ? Provider.Kimi : null;
            try { using var its = Process.GetProcessById(program.Id.Number); return ProcessFile.Of(its) is { Length: > 0 } ? Provider.Antigravity : null; }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception or IOException or UnauthorizedAccessException) { return null; }
        }
    }

    public bool MayBeAgent(ProgramNow program) => CommandInUse.Named(program.Name) is { } app && IsNamed(app, program) != false;

    /// Null when Windows doesn't say its file.
    private bool? IsNamed(Provider app, ProgramNow program)
    {
        if (named.TryGetValue(program.Id, out var known)) return known;
        // One that ended, or that OmniGraft reads with, is soon gone.
        return FileOf(program.Id) is { } file ? named[program.Id] = CommandInUse.IsOf(app, file) : false;
    }

    public ProgramFacts? About(ProgramId program)
    {
        // It can go on to work in another folder.
        if (facts.TryGetValue(program, out var known)) return RunningCommands.FolderOf(program.Number) is { Length: > 0 } folder && folder != known.Folder ? facts[program] = known with { Folder = folder } : known;
        try
        {
            using var process = Process.GetProcessById(program.Number);
            string why;
            try
            {
                // Held on to, so that everything below is about this one.
                _ = process.SafeHandle;
                if (Running.StartOf(process) != program.Started) return null;
                why = MayEnd(process) ? "" : NotOurs;
            }
            catch (Win32Exception) { return facts[program] = new("", WhyNot: NotOurs); }
            var file = ProcessFile.Of(process);
            if (file is null) return null;
            var (name, started) = (Path.GetFileNameWithoutExtension(file), CommandLine.Of(program.Number));
            return facts[program] = new(file, ScriptOf(name, started), RunningCommands.FolderOf(program.Number), file.Length == 0 ? NotOurs : why, IsTyped(name, started), started?.Any(a => a.StartsWith("--headless", StringComparison.OrdinalIgnoreCase)) == true, IsForConsole(file));
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return null; } // It has ended.
    }

    public string? FileOf(ProgramId program)
    {
        if (About(program) is not { } about) return null;
        var (hasEnded, text) = RunningCommands.VariablesOf(program.Number);
        return hasEnded || text?.Split('\0').Contains($"{RunningCommands.Mark}=1") == true ? null : about.File;
    }

    private static string NotOurs => Phrase.Of("It runs as administrator or for somebody else.");

    // What it was started with can hold a password, so only a name of a file that is surely the script comes out of these.

    private static readonly HashSet<string> Shells = new(["cmd", "powershell", "pwsh", "bash", "sh", "zsh", "dash", "fish", "nu"], StringComparer.OrdinalIgnoreCase),
        Runners = new(["node", "bun", "deno", "python", "pythonw", "python3", "py", "pyw", "ruby", "perl", "php", "java", "javaw", "dotnet", "tsx", "ts-node", "cscript", "wscript", "rscript", "lua", .. Shells], StringComparer.OrdinalIgnoreCase);
    [GeneratedRegex(@"^[\p{L}\p{N}_@.+-][\p{L}\p{N}_@.+ -]{0,59}\.(js|mjs|cjs|jsx|ts|mts|cts|tsx|py|pyw|rb|pl|php|ps1|cmd|bat|sh|jar|dll|vbs|wsf|r|lua)$", RegexOptions.IgnoreCase)] private static partial Regex ScriptName();
    /// Behind these stands no file but the program itself, as text.
    [GeneratedRegex(@"^([-/]c|/k|-[a-z]*c|-e|-p|-pe|--eval|--print|-command|-e(nc|ncodedcommand)?)$", RegexOptions.IgnoreCase)] private static partial Regex AsText();

    internal static string ScriptOf(string name, string[]? started)
    {
        if (started is null || !Runners.Contains(name)) return "";
        for (var i = 1; i < started.Length; i++)
        {
            var word = started[i];
            if (AsText().IsMatch(word)) return "";
            if (word.StartsWith('-') || word.StartsWith('/')) continue;
            // An address or a value could end like a file too.
            if (word.Contains("://") || word.Contains('=')) return "";
            // The first word that is no option is the script, or the value of an option before it. Behind the script stands what was given to it.
            if (ScriptName().IsMatch(LastOf(word))) return LastOf(word);
            if (!started[i - 1].StartsWith('-')) return "";
        }
        return "";

        static string LastOf(string path) => path[(path.LastIndexOfAny(['\\', '/']) + 1)..];
    }

    /// Whether it waits for what somebody types. When that can't be told, it does.
    internal static bool IsTyped(string name, string[]? started)
    {
        if (!Runners.Contains(name)) return false;
        if (started is null or { Length: < 2 }) return true;
        var words = started.Skip(1).ToList();
        if (name.Equals("cmd", StringComparison.OrdinalIgnoreCase)) return !words.Any(w => w.StartsWith("/c", StringComparison.OrdinalIgnoreCase)) || words.TakeWhile(w => !w.StartsWith("/c", StringComparison.OrdinalIgnoreCase)).Any(w => w.StartsWith("/k", StringComparison.OrdinalIgnoreCase));
        if (name.ToLowerInvariant() is "powershell" or "pwsh")
            return words.Any(w => w.StartsWith("-noe", StringComparison.OrdinalIgnoreCase)) || !words.Any(w => w.ToLowerInvariant() is "-c" or "-command" or "-f" or "-file" or "-e" or "-ec" or "-enc" or "-encodedcommand" || !w.StartsWith('-') && w.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase));
        if (Shells.Contains(name)) return !words.Any(w => w.StartsWith('-') && !w.StartsWith("--") && w.EndsWith('c') || !w.StartsWith('-') && !w.StartsWith('+'));
        return words is ["-i"];
    }

    /// Of the same person and session, with no more rights than this program, and nothing Windows can't do without.
    private static bool MayEnd(Process process)
    {
        using var own = Process.GetCurrentProcess();
        if (process.SessionId != own.SessionId || !IsProcessCritical(process.SafeHandle, out var isCritical) || isCritical) return false;
        return TokenOf(process.SafeHandle) is { } its && TokenOf(own.SafeHandle) is { } ours && its.Person == ours.Person && its.Rights <= ours.Rights;
    }

    private static (string Person, int Rights)? TokenOf(SafeHandle process)
    {
        if (!OpenProcessToken(process, 0x000A, out var token)) return null; // TOKEN_QUERY | TOKEN_DUPLICATE
        try
        {
            using var who = new WindowsIdentity(token);
            _ = GetTokenInformation(token, 25, 0, 0, out var size); // TokenIntegrityLevel
            if (who.User is not { } person || size <= 0) return null;
            var place = Marshal.AllocHGlobal(size);
            try
            {
                if (!GetTokenInformation(token, 25, place, size, out _)) return null;
                var level = Marshal.ReadIntPtr(place);
                return (person.Value, Marshal.ReadInt32(GetSidSubAuthority(level, (uint)Marshal.ReadByte(GetSidSubAuthorityCount(level)) - 1)));
            }
            finally { Marshal.FreeHGlobal(place); }
        }
        finally { CloseHandle(token); }
    }

    public IReadOnlySet<int> WithWindow()
    {
        var found = new HashSet<int>();
        EnumWindows((window, _) =>
        {
            if (IsWindowVisible(window) && GetWindowRect(window, out var place) && place.Right > place.Left && place.Bottom > place.Top)
            {
                GetWindowThreadProcessId(window, out var owner);
                found.Add(owner);
            }
            return true;
        }, 0);
        return found;
    }

    public IHeldProgram? Hold(ProgramId program)
    {
        Process? process = null;
        try
        {
            process = Process.GetProcessById(program.Number);
            _ = process.SafeHandle;
            if (Running.StartOf(process) == program.Started && !process.HasExited) return new Held(process);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { }
        process?.Dispose();
        return null;
    }

    private sealed class Held(Process process) : IHeldProgram
    {
        public bool AskToEnd()
        {
            try { return Running.TellToEnd(process, evenIfRefused: false); }
            catch (Exception e) when (e is InvalidOperationException or Win32Exception) { return false; }
        }
        public bool HasEnded(TimeSpan wait)
        {
            try { return process.WaitForExit(wait); }
            catch (Exception e) when (e is InvalidOperationException or Win32Exception) { return false; }
        }
        public void End()
        {
            try { process.Kill(); }
            // It ended by itself, or Windows doesn't let us. HasEnded says which.
            catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
        }
        public void Dispose() => process.Dispose();
    }

    private struct Rect { public int Left, Top, Right, Bottom; }
    private delegate bool WindowSeen(nint window, nint data);
    [DllImport("ntdll.dll")] private static extern int NtQuerySystemInformation(int kind, nint place, int size, out int needed);
    [DllImport("kernel32.dll")] private static extern bool IsProcessCritical(SafeHandle process, out bool isCritical);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    [DllImport("advapi32.dll")] private static extern bool OpenProcessToken(SafeHandle process, uint rights, out nint token);
    [DllImport("advapi32.dll")] private static extern bool GetTokenInformation(nint token, int kind, nint place, int size, out int needed);
    [DllImport("advapi32.dll")] private static extern nint GetSidSubAuthorityCount(nint sid);
    [DllImport("advapi32.dll")] private static extern nint GetSidSubAuthority(nint sid, uint which);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowSeen seen, nint data);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Rect place);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int process);
}
