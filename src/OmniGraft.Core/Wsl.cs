using System.Diagnostics;
using System.Text;
using Microsoft.Win32;

namespace OmniGraft.Core;

/// <summary>Folders inside Linux on Windows. Looking for a file there starts Linux, so whether it runs is always asked first.</summary>
internal static class Wsl
{
    private static readonly TimeSpan AnswersFor = TimeSpan.FromSeconds(3), Patience = TimeSpan.FromSeconds(5);
    private static readonly Lock gate = new();
    private static (long At, IReadOnlySet<string> Names)? last;

    /// Tests say what runs, for themselves only.
    internal static readonly AsyncLocal<Func<IEnumerable<string>>?> RunningForTests = new();

    /// By the text alone. Null for any other path, and for a whole distribution.
    internal static (string Name, string Path)? Split(string? path)
    {
        if (path is null || path.Contains('\0')) return null;
        var parts = path.Replace('/', '\\').Split('\\');
        // Two empty ones stand for the slashes it begins with.
        if (parts.Length < 5 || parts[0].Length + parts[1].Length > 0 || parts[2].ToLowerInvariant() is not (@"wsl$" or "wsl.localhost")) return null;
        var rest = parts[4..].Where(p => p.Length > 0).ToList();
        return parts[3].Trim() is { Length: > 0 } name && rest.Count > 0 && !rest.Any(p => p is "." or "..") ? (name, string.Join('\\', rest)) : null;
    }

    internal static bool IsPath(string? path) => Split(path) is not null;

    /// The one form that is saved. Older Windows knows no other.
    internal static string? Stored(string? path) => Split(path) is var (name, rest) ? $@"\\wsl$\{name}\{rest}" : null;

    /// A path as Linux writes it, seen from Windows, when it is named in this folder.
    internal static string Seen(string folder, string path) => path.StartsWith('/') && Split(folder) is var (name, _) ? $@"\\wsl$\{name}{path.Replace('/', '\\')}" : path;

    internal static bool Runs(string name)
    {
        if (RunningForTests.Value is { } told) return told().Contains(name, StringComparer.OrdinalIgnoreCase);
        // Of a name that isn't there, nothing has to be started to say so.
        if (!IsInstalled(name)) return false;
        lock (gate)
        {
            if (last is not { } known || Stopwatch.GetElapsedTime(known.At) > AnswersFor) last = known = (Stopwatch.GetTimestamp(), Ask());
            return known.Names.Contains(name);
        }
    }

    /// Throws for a folder in a Linux that doesn't run. Nothing happens for others.
    internal static void Require(string? path)
    {
        if (Split(path) is var (name, _) && !Runs(name)) throw new IOException(Phrase.Of($"Linux ({name}) isn't running. Start it, then try again."));
    }

    internal static bool AnyInstalled()
    {
        try
        {
            using var all = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Lxss");
            return all?.GetSubKeyNames().Any(id => { using var one = all.OpenSubKey(id); return one?.GetValue("DistributionName") is string { Length: > 0 }; }) == true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
    }

    private static bool IsInstalled(string name)
    {
        try
        {
            using var all = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Lxss");
            foreach (var id in all?.GetSubKeyNames() ?? [])
            {
                using var one = all!.OpenSubKey(id);
                if (name.Equals(one?.GetValue("DistributionName") as string, StringComparison.OrdinalIgnoreCase)) return true;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return false;
    }

    /// Nothing runs as long as that isn't known.
    private static HashSet<string> Ask()
    {
        try
        {
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "wsl.exe"), ["--list", "--running", "--quiet"])
            {
                CreateNoWindow = true, UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8,
            };
            start.Environment["WSL_UTF8"] = "1";
            using var process = Process.Start(start)!;
            process.StandardInput.Close();
            var (text, _) = (process.StandardOutput.ReadToEndAsync(), process.StandardError.ReadToEndAsync());
            if (!process.WaitForExit(Patience)) { process.Kill(); return []; }
            return process.ExitCode == 0 && text.Wait(Patience) ? Names(text.Result) : [];
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or AggregateException) { return []; }
    }

    /// The one that comes with Windows 10 doesn't know that variable and writes two bytes for each letter.
    internal static HashSet<string> Names(string listed) =>
        listed.Replace("\0", "").Split('\n').Select(l => l.Trim('\r', ' ', '\uFEFF')).Where(l => l.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
}
