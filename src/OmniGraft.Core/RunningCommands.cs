using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace OmniGraft.Core;

/// <summary>Which programs run now as an account, told by the variables that lead a command to its folder. Claude Code has a file for each session, but Codex and
/// Antigravity have none, and none of them keeps anything open all the time.</summary>
internal static class RunningCommands
{
    /// Folders is null when Windows doesn't say, as for one that runs as administrator.
    internal sealed record Entry(string Name, IReadOnlyList<string>? Folders)
    {
        /// OmniGraft, or its command in a terminal, started it to read something. It ends by itself.
        public bool IsOurs { get; init; }
    }

    /// The variable that every command started by OmniGraft gets.
    internal const string Mark = "OMNIGRAFT_ASKS";
    /// Longer than any of our own commands may take.
    private static readonly TimeSpan OursEnd = TimeSpan.FromSeconds(60);

    /// <summary>For many folders at once. Waits for our own commands, which the person couldn't close.</summary>
    internal sealed class OneLook(Func<IReadOnlyList<Entry>>? now = null, Action? wait = null)
    {
        private IReadOnlyList<Entry>? all;
        public string? Why(string folder)
        {
            for (var began = Stopwatch.StartNew(); ; all = null)
            {
                all ??= (now ?? Now)();
                if (RunningCommands.Why(folder, [.. all.Where(e => !e.IsOurs)]) is { } why) return why;
                if (RunningCommands.Why(folder, all) is null) return null;
                if (began.Elapsed > OursEnd) return Phrase.Of("OmniGraft still reads something for this account. Try again in a moment.");
                (wait ?? (() => Thread.Sleep(300)))();
            }
        }
    }

    /// Older ones run in Node or Bun, and so does Kimi from npm. Newer ones of Grok come with an agent-host, which may stay after it. Not tried.
    private static readonly string[] Names = ["claude", "codex", "agy", "agent-host", "node", "bun"];
    /// Others have programs called kimi, grok or agent, so of those the file decides. What Windows doesn't say may be one.
    internal static bool IsOne(Process process) => Names.Contains(process.ProcessName, StringComparer.OrdinalIgnoreCase)
        || CommandInUse.Named(process.ProcessName) is { } app && ProcessFile.Of(process) is { } file && CommandInUse.IsOf(app, file) != false;
    /// Those that Launcher sets.
    private static readonly string[] Variables = ["CLAUDE_CONFIG_DIR", "CODEX_HOME", "KIMI_CODE_HOME", "GROK_HOME", "USERPROFILE", "HOME"];

    /// Only of the person who is signed in here, as another one can't be at work in these folders.
    public static IReadOnlyList<Entry> Now()
    {
        using var own = Process.GetCurrentProcess();
        var found = new List<Entry>();
        foreach (var process in Process.GetProcesses())
            using (process)
            {
                bool isLinux;
                try { if (process.SessionId != own.SessionId || !(isLinux = process.ProcessName.Equals("wsl", StringComparison.OrdinalIgnoreCase)) && !IsOne(process)) continue; }
                catch (InvalidOperationException) { continue; }
                var (hasEnded, text) = VariablesOf(process.Id);
                // Of Linux only what we started as an account.
                if (isLinux && text?.Split('\0').Contains($"{Linux.Mark}=1") != true) continue;
                if (!hasEnded) found.Add(new(process.ProcessName, text is null ? null : FoldersIn(text)) { IsOurs = text?.Split('\0').Contains($"{Mark}=1") == true });
            }
        return found;
    }

    /// Why a folder can't be moved now, or null.
    public static string? Why(string folder, IReadOnlyList<Entry> all)
    {
        string[] names = [Files.Full(folder), Files.Real(folder)];
        if (all.FirstOrDefault(e => e.Folders?.Any(f => names.Any(n => Files.Same(f, n) || Files.IsInside(f, n))) == true) is { } its) return its.Name.ToLowerInvariant() switch
        {
            "kimi" => Phrase.Of($"{Called(its.Name)} runs as this account, such as in a terminal or as Kimi’s web page. Close it first."),
            // Kimi’s agent can have started it, and it has no window to close.
            "node" or "bun" => Phrase.Of($"{Called(its.Name)} runs as this account, such as in a terminal or as Kimi’s web page. It can also be left over from Kimi. Close it first, or end it in Task Manager."),
            _ => Phrase.Of($"{Called(its.Name)} runs as this account, such as in a terminal. Close it first."),
        };
        return all.FirstOrDefault(e => e.Folders is null) is { } unclear ? Phrase.Of($"{Called(unclear.Name)} runs as administrator, and Windows doesn’t say as which account. Close it first.") : null;
    }

    private static string Called(string name) => name.ToLowerInvariant() switch { "claude" => "Claude Code", "codex" => "Codex", "agy" => Phrase.Of("The command of Antigravity"), "agent-host" => "Grok Build", "wsl" => Phrase.Of("A command in Linux"),
        _ => CommandInUse.Named(name) switch { Provider.Kimi => "Kimi Code", Provider.Grok => "Grok Build", _ => Phrase.Of($"The program {name}") } };

    internal static IReadOnlyList<string> FoldersIn(string block) => [.. block.Split('\0').Select(v => v.Split('=', 2))
        .Where(v => v.Length == 2 && Variables.Contains(v[0], StringComparer.OrdinalIgnoreCase) && Path.IsPathFullyQualified(v[1])).Select(v => Files.Full(v[1]))];

    /// What a program was started with, each as NAME=value with a zero behind it.
    internal static (bool HasEnded, string? Text) VariablesOf(int process)
    {
        const uint queryAndRead = 0x0410;
        const int noSuchProcess = 87;
        var handle = OpenProcess(queryAndRead, false, process);
        if (handle == 0) return (Marshal.GetLastPInvokeError() == noSuchProcess, null);
        try
        {
            // The places are those of a 64-bit Windows, the only one OmniGraft is made for. A 32-bit program has them too.
            var basic = new nint[6];
            string? text = null;
            if (NtQueryInformationProcess(handle, 0, basic, basic.Length * nint.Size, out _) == 0
                && Pointer(handle, basic[1] + 0x20) is { } parameters && Pointer(handle, parameters + 0x80) is { } block && Pointer(handle, parameters + 0x3F0) is { } size && size is > 0 and < 1 << 22)
            {
                var bytes = new byte[size];
                if (ReadProcessMemory(handle, block, bytes, size, out var read) && read == size) text = Encoding.Unicode.GetString(bytes);
            }
            return (text is null && GetExitCodeProcess(handle, out var code) && code != 259, text); // STILL_ACTIVE
        }
        finally { CloseHandle(handle); }
    }

    /// The folder a program works in now, or "" when Windows doesn't say.
    internal static string FolderOf(int process)
    {
        var handle = OpenProcess(0x0410, false, process);
        if (handle == 0) return "";
        try
        {
            var (basic, length) = (new nint[6], new byte[2]);
            if (NtQueryInformationProcess(handle, 0, basic, basic.Length * nint.Size, out _) != 0 || Pointer(handle, basic[1] + 0x20) is not { } parameters
                || !ReadProcessMemory(handle, parameters + 0x38, length, length.Length, out _) || Pointer(handle, parameters + 0x40) is not { } letters) return "";
            var text = new byte[BitConverter.ToUInt16(length)];
            if (text.Length == 0 || !ReadProcessMemory(handle, letters, text, text.Length, out var read) || read != text.Length) return "";
            return Encoding.Unicode.GetString(text) is var folder && Path.IsPathFullyQualified(folder) ? Path.TrimEndingDirectorySeparator(folder) : "";
        }
        finally { CloseHandle(handle); }
    }

    private static nint? Pointer(nint process, nint at)
    {
        var bytes = new byte[nint.Size];
        return ReadProcessMemory(process, at, bytes, bytes.Length, out _) && BitConverter.ToInt64(bytes) is var its and not 0 ? (nint)its : null;
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint OpenProcess(uint rights, bool inherit, int process);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll")] private static extern bool GetExitCodeProcess(nint process, out uint code);
    [DllImport("kernel32.dll")] private static extern bool ReadProcessMemory(nint process, nint from, [Out] byte[] to, nint size, out nint read);
    [DllImport("ntdll.dll")] private static extern int NtQueryInformationProcess(nint process, int kind, [Out] nint[] basic, int size, out int needed);
}
