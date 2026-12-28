namespace OmniGraft.Core;

/// <summary>Whether a session of Kimi Code or Grok Build is surely closed, so that its files may be removed, put back or copied. Only that no program runs which could have it open proves it:
/// not every way to open one leaves a mark, and a mark can be left behind. For noticing sessions that stopped, StoppedWatch has a rule of its own, which may be wrong at times.</summary>
internal sealed class OpenSessions(Func<IReadOnlyList<(int Id, string Name, bool IsHere)>> programs, Func<int, string?> fileOf, Func<int, string[]?> wordsOf, Func<int, string[]?> variablesOf, Func<int, DateTimeOffset?> startOf)
{
    /// Kimi's extension runs inside these.
    private static readonly HashSet<string> Editors = new(["code", "code - insiders", "code-insiders", "code - oss", "codium", "vscodium", "cursor", "windsurf", "antigravity", "kiro", "trae", "positron", "void"], StringComparer.OrdinalIgnoreCase);
    /// In the person's folder, where these keep their extensions.
    private static readonly Dictionary<string, string> Extensions = new(StringComparer.OrdinalIgnoreCase) { ["code"] = ".vscode", ["code - insiders"] = ".vscode-insiders", ["cursor"] = ".cursor", ["windsurf"] = ".windsurf", ["vscodium"] = ".vscode-oss", ["codium"] = ".vscode-oss" };

    public OpenSessions() : this(Programs, FileOf, CommandLine.Of, id => RunningCommands.VariablesOf(id).Text?.Split('\0'), StoppedWatch.StartOf) { }

    /// Null when it is sure. Otherwise what the person can do. The IDs are the session's and those of its helpers.
    public string? WhyNotClosed(Provider app, string home, IReadOnlyList<string> ids)
    {
        if (!SessionFiles.Are(app)) return Phrase.Of("OmniGraft can't tell it for this app.");
        var label = Providers.Label(app);
        if ((app == Provider.Kimi ? ByLock(home, ids) : ByList(home, ids)) is { } marked) return marked;
        var all = programs();
        if (all.Count == 0) return Phrase.Of("Windows doesn't say which programs run.");
        var found = all.Where(p => app == Provider.Kimi ? MayBeKimi(p) : MayBeGrok(p)).ToList();
        if (found.Count == 0) return null;
        var why = Phrase.Of($"Close {label} everywhere first. What runs now and may have it open: {string.Join(Phrase.Comma, found.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Take(5))}.");
        if (app == Provider.Kimi) why += " " + Phrase.Of("It can also be Kimi’s web page, which Stop web page… in the menu of its account ends.");
        if (found.Any(p => Editors.Contains(p.Name))) why += " " + Phrase.Of("An editor can have it open with Kimi's extension.");
        if (app == Provider.Grok && found.Any(p => wordsOf(p.Id) is [_, "agent", "leader", ..]))
            why += " " + Phrase.Of("Grok stays in the background without a window until you run this in a terminal: grok leader kill. For an account that you added, use a terminal of that account.");
        return why;
    }

    private string? ByLock(string home, IReadOnlyList<string> ids)
    {
        foreach (var held in ids.Select(id => Path.Combine(home, "locks", "sessions", id + ".lock")).Where(File.Exists))
        {
            var holder = JsonFields.ReadFile(held);
            if (holder.Field("pid").Number() is not (> 0 and < int.MaxValue) || holder.Field("hostname").Text() is { } pc && !IsThis(pc))
                return Phrase.Of("Kimi noted that it is open, and OmniGraft can't tell in which program. Open it in Kimi and close it there first.");
            if (Runs(holder.Field("pid").Number(), holder.Field("startedAt").Number() is > 0 and < 1e14 and var ms ? DateTimeOffset.FromUnixTimeMilliseconds((long)ms) : null)) return Phrase.Of("Kimi noted that it is open. Close it there first.");
        }
        return null;
    }

    private string? ByList(string home, IReadOnlyList<string> ids)
    {
        var file = Path.Combine(home, "active_sessions.json");
        if (!File.Exists(file)) return null;
        if (JsonFields.ReadFile(file) is not { ValueKind: System.Text.Json.JsonValueKind.Array } list) return Phrase.Of("Grok's list of open sessions can't be read. Open Grok and close it first.");
        return ((System.Text.Json.JsonElement?)list).Items().Any(s => ids.Contains(s.Field("session_id").Text(), StringComparer.OrdinalIgnoreCase) && Runs(s.Field("pid").Number(), s.Field("opened_at").Date())) ? Phrase.Of("Grok noted that it is open. Close it there first.") : null;
    }

    /// Any copy of the command, wherever it is, and Kimi Code Desktop. From npm, or in a program that somebody wrote with Kimi's parts, it runs in Node.
    private bool MayBeKimi((int Id, string Name, bool IsHere) program) => program.Name.StartsWith("kimi", StringComparison.OrdinalIgnoreCase) || Editors.Contains(program.Name) && MayHaveKimi(program)
        || program.Name.ToLowerInvariant() is "node" or "bun" or "deno" && (wordsOf(program.Id) is { Length: > 0 } words ? words.Any(w => w.Contains("kimi", StringComparison.OrdinalIgnoreCase)) : IsUnclear(program));

    /// Only a folder of extensions that is surely this editor's, and has none of Kimi in it, says no.
    private bool MayHaveKimi((int Id, string Name, bool IsHere) editor)
    {
        if (!Extensions.TryGetValue(editor.Name, out var name)) return true;
        if (fileOf(editor.Id) is not { } file) return false; // It has ended.
        if (file.Length == 0 || wordsOf(editor.Id) is not { Length: > 0 } words || variablesOf(editor.Id) is not { } variables) return IsUnclear(editor);
        string? Variable(string its) => variables.FirstOrDefault(v => v.StartsWith(its + "=", StringComparison.OrdinalIgnoreCase))?[(its.Length + 1)..];
        if (words.Any(w => w.StartsWith("--extension", StringComparison.OrdinalIgnoreCase)) || Variable("VSCODE_EXTENSIONS") is { Length: > 0 } || Variable("VSCODE_PORTABLE") is { Length: > 0 }) return true;
        // With this folder beside it, it keeps everything there.
        if (Directory.Exists(Path.Combine(Path.GetDirectoryName(file)!, "data")) || Variable("USERPROFILE") is not { } home || !Path.IsPathFullyQualified(home)) return true;
        try { return Directory.EnumerateFileSystemEntries(Path.Combine(home, name, "extensions")).Select(Path.GetFileName).Any(n => n!.Contains("kimi", StringComparison.OrdinalIgnoreCase) || n.StartsWith("moonshot", StringComparison.OrdinalIgnoreCase)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
    }

    /// Its installer also puts it there as agent and gork. Many others have an agent, so of that one the file decides.
    private bool MayBeGrok((int Id, string Name, bool IsHere) program) => program.Name.StartsWith("grok", StringComparison.OrdinalIgnoreCase) || program.Name.ToLowerInvariant() is "gork" or "agent-host"
        || program.Name.Equals("agent", StringComparison.OrdinalIgnoreCase) && fileOf(program.Id) is { } file && (file.Length > 0 ? IsOfGrok(file) : IsUnclear(program));

    /// One that Windows says nothing about. In another session of Windows it is of somebody else, whose conversations are elsewhere.
    private bool IsUnclear((int Id, string Name, bool IsHere) program) => program.IsHere && startOf(program.Id) is not null;

    private static bool IsOfGrok(string file)
    {
        try
        {
            return new[] { file, Files.Real(file) }.Any(f => f.Contains(@"\@xai-official", StringComparison.OrdinalIgnoreCase) || f.Contains(@"\" + Commands.WinGetId(Provider.Grok) + "_", StringComparison.OrdinalIgnoreCase)
                || Path.GetDirectoryName(f) is { } folder && Directory.EnumerateFiles(folder, "grok*.exe").Any());
        }
        // Then it is safer to take it for one.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
    }

    /// Windows cuts this name after 15 letters.
    private static bool IsThis(string pc) => (pc.Length > 15 ? pc[..15] : pc).Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase);

    /// Without a time, any program with that number may be it.
    private bool Runs(double? process, DateTimeOffset? noted) => process is > 0 and < int.MaxValue && startOf((int)process) is { } start && (noted is not { } at || start <= at + TimeSpan.FromSeconds(5));

    private static IReadOnlyList<(int Id, string Name, bool IsHere)> Programs()
    {
        using var own = System.Diagnostics.Process.GetCurrentProcess();
        var found = new List<(int, string, bool)>();
        foreach (var process in System.Diagnostics.Process.GetProcesses())
            using (process)
                try { found.Add((process.Id, process.ProcessName, process.SessionId == own.SessionId)); }
                catch (InvalidOperationException) { } // It has ended.
        return found;
    }

    private static string? FileOf(int id)
    {
        try { using var process = System.Diagnostics.Process.GetProcessById(id); return ProcessFile.Of(process); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return null; }
    }
}
