using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace OmniGraft.Core;

/// <summary>A folder of its own for an agent, made by Git beside the project with a branch of its own. What isn't committed in the project isn't in it. Git itself refuses to remove one
/// with changes that aren't committed, and the branch always stays, so no work is lost here. See git-scm.com/docs/git-worktree.</summary>
public static class WorkCopy
{
    public sealed record Made(string Folder, string Branch);

    /// Git can be away. Only from a folder that is named in PATH, never from the one it works in.
    public static string? FindGit() => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(f => f.Trim('"'))
        .Where(f => Path.IsPathFullyQualified(f)).Select(f => Path.Combine(f, "git.exe")).FirstOrDefault(File.Exists);

    public static async Task<Made> MakeAsync(string project, string title, CancellationToken cancel)
    {
        if (StartFolder.Problem(project) is { } wrong) throw new GraftException(wrong);
        var top = (await GitAsync(project, cancel, "rev-parse", "--show-toplevel")).Trim().Replace('/', '\\');
        if (top.Length == 0 || !Directory.Exists(top)) throw new GraftException(Phrase.Of("This folder isn’t in a Git project, so there can be no copy of it."));
        var name = NameOf(title) + "-" + Guid.NewGuid().ToString("N")[..4];
        var (place, branch) = (Path.Combine(Path.GetDirectoryName(top) ?? throw new GraftException(Phrase.Of("A project that is a whole drive can’t be copied.")), Path.GetFileName(top) + "-copies", name), "omnigraft/" + name);
        await GitAsync(top, cancel, "worktree", "add", "-b", branch, place);
        // The agent works in the same part of the project.
        var part = Path.GetRelativePath(top, Path.GetFullPath(project));
        return new(part is "." || part.StartsWith("..", StringComparison.Ordinal) || !Directory.Exists(Path.Combine(place, part)) ? place : Path.Combine(place, part), branch);
    }

    /// What Git leaves out of everything, such as what was built or a file with keys. It goes along when the copy is removed, and Git says nothing about it.
    public static async Task<IReadOnlyList<string>> LeftOutAsync(string copy, CancellationToken cancel) =>
        !Directory.Exists(copy) ? [] : (await GitAsync(copy, cancel, "status", "--porcelain", "--ignored", "-z")).Split('\0').Where(l => l.StartsWith("!! ", StringComparison.Ordinal)).Select(l => l[3..]).ToList();

    /// Refused by Git while something in it isn't committed.
    public static async Task RemoveAsync(string project, string copy, CancellationToken cancel)
    {
        if (!Directory.Exists(copy)) return;
        var top = (await GitAsync(copy, cancel, "rev-parse", "--show-toplevel")).Trim().Replace('/', '\\');
        // Only one that was made here.
        if (Path.GetDirectoryName(top) is not { } above || !above.EndsWith("-copies", StringComparison.OrdinalIgnoreCase)) throw new GraftException(Phrase.Of("This folder isn’t a copy that OmniGraft made."));
        await GitAsync(project, cancel, "worktree", "remove", top);
        try { Directory.Delete(above); }
        // Others are in it.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// Letters that a folder and a branch can both have.
    internal static string NameOf(string title)
    {
        var name = new StringBuilder();
        foreach (var letter in title.ToLowerInvariant()) if (char.IsAsciiLetterOrDigit(letter)) name.Append(letter); else if (name.Length > 0 && name[^1] != '-') name.Append('-');
        var its = name.ToString().Trim('-');
        return (its.Length > 32 ? its[..32].Trim('-') : its) is { Length: > 0 } short_ ? short_ : "task";
    }

    private static async Task<string> GitAsync(string folder, CancellationToken cancel, params string[] arguments)
    {
        var git = FindGit() ?? throw new GraftException(Phrase.Of("Git isn’t installed, and a copy of a project needs it. It is at https://git-scm.com"));
        var utf8 = new UTF8Encoding(false);
        // No program that the project names is started for this.
        var start = new ProcessStartInfo(git, ["-c", "core.hooksPath=NUL", "-c", "core.fsmonitor=false", .. arguments])
        {
            WorkingDirectory = folder, UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = utf8, StandardErrorEncoding = utf8,
        };
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromMinutes(5));
        try
        {
            using var process = Process.Start(start) ?? throw new GraftException(Phrase.Of("Git didn’t start."));
            process.StandardInput.Close();
            var (output, errors) = (process.StandardOutput.ReadToEndAsync(limit.Token), process.StandardError.ReadToEndAsync(limit.Token));
            try { await process.WaitForExitAsync(limit.Token); }
            catch (OperationCanceledException) { try { process.Kill(entireProcessTree: true); } catch (Exception e) when (e is Win32Exception or InvalidOperationException) { } throw; }
            if (process.ExitCode == 0) return await output;
            var why = AgentRun.LastLine(await errors);
            throw new GraftException(Phrase.Of($"Git said: {why}"));
        }
        catch (Win32Exception e) { throw new GraftException(Phrase.Of("Git didn’t start.") + " " + Files.Reason(e)); }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { throw new GraftException(Phrase.Of("Git wasn’t done in the time it had, and was stopped.")); }
    }
}
