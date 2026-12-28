using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace OmniGraft.Core;

/// <param name="HasLine">Our line is in its profile.</param>
/// <param name="Problem">Why nothing is added there, or null. It has a small first letter, as it stands behind the name of the shell.</param>
public sealed record TabShell(string Name, bool HasLine, string? Problem);

/// <param name="CanSet">Not for an OmniGraft with a folder of its own, such as one on trial.</param>
public sealed record TabLook(IReadOnlyList<TabShell> Shells, bool CanSet)
{
    public bool IsOn => Shells.Any(s => s.HasLine);
    /// OmniGraft added it, and not the person by hand.
    public bool IsOurs { get; init; }
}

/// <summary>Puts the line for Tab into the profiles of PowerShell, and takes it out again. Nothing else in a profile is ever changed. Where PowerShell would refuse the profile and show an error
/// in each new window, nothing is added, and OmniGraft never changes what PowerShell may run.</summary>
/// <param name="documents">The person's Documents, where PowerShell keeps its profiles.</param>
/// <param name="newer">The folder of PowerShell 7, or null without it.</param>
/// <param name="registry">A value for the whole PC (true) or for the person, by its key and name.</param>
public sealed class TabProfiles(string documents, string? newer, Func<bool, string, string, object?> registry)
{
    private const string Seven = "PowerShell 7", Five = "Windows PowerShell 5.1";

    /// Null for an OmniGraft that has a folder of its own.
    public static TabProfiles? For(AccountStore store) => store.UserPath is null || Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) is not { Length: > 0 } documents ? null
        : new(documents, FindNewer(store.UserPath.Searched), (machine, key, name) =>
        {
            using var place = (machine ? Registry.LocalMachine : Registry.CurrentUser).OpenSubKey(key);
            return place?.GetValue(name);
        });

    private static string? FindNewer(string path) => path.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Prepend(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps"))
        .Prepend(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PowerShell", "7"))
        .Select(Environment.ExpandEnvironmentVariables).FirstOrDefault(f => Path.IsPathFullyQualified(f) && File.Exists(Path.Combine(f, "pwsh.exe")));

    /// The profile for the usual window, and the one for all of them, where a person may have put the line.
    private string[] FilesOf(string shell) => [.. new[] { "Microsoft.PowerShell_profile.ps1", "profile.ps1" }.Select(f => Path.Combine(FolderOf(shell), f))];
    private string FolderOf(string shell) => Path.Combine(documents, shell == Seven ? "PowerShell" : "WindowsPowerShell");

    /// One that was removed counts while its profile still has the line.
    public TabLook Look() => new([.. new[] { Seven, Five }.Select(s => (Name: s, HasLine: FilesOf(s).Any(f => HasLine(f) == true))).Where(s => s.Name == Five || newer is not null || s.HasLine)
        .Select(s => new TabShell(s.Name, s.HasLine, WhyNot(s.Name) ?? WhyNotIn(FilesOf(s.Name)[0])))], true);

    /// Adds the line wherever it can be. Says so when that failed somewhere, after the others.
    public void Add()
    {
        var shells = Look().Shells;
        if (shells.All(s => s.Problem is not null && !s.HasLine)) throw new GraftException(Phrase.Of("The line can’t be added on this PC.") + " " + string.Join(" ", shells.Select(s => Phrase.Of($"{s.Name}: {s.Problem}."))));
        ForAll(shells.Where(s => !s.HasLine && s.Problem is null).Select(s => FilesOf(s.Name)[0]), Add);
    }

    /// Takes the line out of every profile, also where a person put it.
    public void Remove() => ForAll(new[] { Seven, Five }.SelectMany(FilesOf), Remove);

    private static void ForAll(IEnumerable<string> files, Action<string> change)
    {
        Exception? first = null;
        foreach (var file in files)
            try { change(file); }
            catch (Exception e) when (e is GraftException or IOException or UnauthorizedAccessException) { first ??= e; }
        if (first is GraftException) throw first;
        if (first is not null) throw new GraftException(Phrase.Of($"The profile of PowerShell couldn’t be changed: {first.Message}"));
    }

    /// Null when it can't be read now.
    private static bool? HasLine(string file)
    {
        try { return Profile.Read(file) is { } profile && profile.Lines().Any(l => IsOurs(l.Text)); }
        catch (Exception e) when (e is GraftException or IOException or UnauthorizedAccessException) { return null; }
    }

    private static string? WhyNotIn(string file)
    {
        try { return Profile.Read(file) is not { } profile ? null : profile.IsSigned ? Phrase.Of("its profile is signed", "PowerShell") : new FileInfo(new FileInfo(file).ResolveLinkTarget(true)?.FullName ?? file).IsReadOnly ? Phrase.Of("its profile is read-only", "PowerShell") : null; }
        catch (GraftException) { return Phrase.Of("its profile is written in a way that OmniGraft doesn’t know", "PowerShell"); }
        // For a moment, most likely.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// Also one of an older version. Not one that a person made into a comment.
    private static bool IsOurs(string line) => line.Trim() is var text && text.StartsWith("Register-ArgumentCompleter -Native -CommandName omnigraft ", StringComparison.Ordinal) && text.EndsWith("# OmniGraft", StringComparison.Ordinal);

    /// Changes the file where it is, from the first letter that differs, so that links, rights and all that was there stay. Nobody else can write it meanwhile.
    private static void Change(string file, bool makes, Func<Profile, string?> change)
    {
        if (!makes && !File.Exists(file)) return;
        if (makes) Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using var stream = Files.Retry(() => new FileStream(file, makes ? FileMode.OpenOrCreate : FileMode.Open, FileAccess.ReadWrite, FileShare.Read));
        var old = new byte[stream.Length];
        stream.ReadExactly(old);
        var profile = Profile.Of(old, file);
        if (change(profile) is not { } text) return;
        if (profile.IsSigned) throw new GraftException(Phrase.Of($"The profile is signed, so nothing was changed: {file}"));
        byte[] left = [.. profile.Mark, .. profile.Letters.GetBytes(text)];
        var same = old.AsSpan().CommonPrefixLength(left);
        // What comes after the line moves up. Should the PC go off in the middle of that, the profile as it was is beside it.
        var kept = same < left.Length && same < old.Length ? file + ".before-omnigraft" : null;
        // One that is there already is from such a time, and the only good one.
        if (kept is not null && File.Exists(kept)) kept = null;
        if (kept is not null)
            using (var copy = new FileStream(kept, FileMode.CreateNew, FileAccess.Write)) { copy.Write(old); copy.Flush(flushToDisk: true); }
        try { Write(left); }
        catch { Write(old); throw; }
        if (kept is not null)
            try { File.Delete(kept); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }

        void Write(byte[] bytes)
        {
            stream.Position = same;
            stream.Write(bytes.AsSpan(same));
            stream.SetLength(bytes.Length);
            stream.Flush(flushToDisk: true);
        }
    }

    private static void Add(string file) => Change(file, makes: true, profile =>
    {
        var text = profile.Text;
        if (profile.Lines().Any(l => IsOurs(l.Text))) return null;
        var end = text.Contains('\n') && !text.Contains("\r\n") ? "\n" : "\r\n";
        return text + (text.Length > 0 && !text.EndsWith('\n') ? end : "") + TabCompletion.Line(TabCompletion.PowerShell) + end;
    });

    private static void Remove(string file)
    {
        var isEmpty = false;
        Change(file, makes: false, profile =>
        {
            var lines = profile.Lines();
            if (!lines.Any(l => IsOurs(l.Text))) return null;
            var left = string.Concat(lines.Where(l => !IsOurs(l.Text)).Select(l => l.Text + l.End));
            isEmpty = left.Length == 0;
            return left;
        });
        // One in which nothing else was, most likely made by us.
        if (isEmpty && new FileInfo(file) is { LinkTarget: null, Length: <= 3 }) File.Delete(file);
    }

    /// Why PowerShell wouldn't read a profile that was made on this PC.
    private string? WhyNot(string shell)
    {
        var policy = shell == Seven ? PolicyOfSeven() : PolicyOfFive();
        if (policy is not ("RemoteSigned" or "Unrestricted" or "Bypass")) return Phrase.Of("it isn’t allowed to run scripts", "PowerShell");
        // A file on another PC counts as downloaded.
        return policy == "Bypass" || !IsElsewhere() ? null : Phrase.Of("your Documents folder is on another PC", "PowerShell");
    }

    private bool IsElsewhere()
    {
        try { return Files.Real(documents) is var real && (real.StartsWith(@"\\", StringComparison.Ordinal) || new DriveInfo(Path.GetPathRoot(real)!).DriveType == DriveType.Network); }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException) { return true; }
    }

    private const string Own = @"Software\Microsoft\PowerShell\1\ShellIds\Microsoft.PowerShell", Ruled = @"Software\Policies\Microsoft\Windows\PowerShell", RuledSeven = @"Software\Policies\Microsoft\PowerShellCore";

    /// What an administrator rules comes first, then what the person chose, then the PC.
    private string PolicyOfFive() => Rule(Ruled) ?? Chosen(false) ?? Chosen(true) ?? "Restricted";
    private string? Chosen(bool machine) => Known(registry(machine, Own, "ExecutionPolicy") as string);

    /// The rules in its own file come after those of Windows, the PC's before the person's. Without any choice it runs no scripts, but each comes with one. That of the Store, or of one that is started through another folder, isn't found.
    private string PolicyOfSeven()
    {
        if (new[] { true, false }.Any(m => registry(m, RuledSeven, "UseWindowsPowerShellPolicySetting") is 1) && Rule(Ruled) is { } windows) return windows;
        var (own, its) = (Configured(FolderOf(Seven)), Configured(newer ?? ""));
        return Rule(RuledSeven) ?? its.Rule ?? own.Rule ?? own.Chosen ?? its.Chosen ?? (its.IsThere ? "Restricted" : "RemoteSigned");
    }

    private string? Rule(string key)
    {
        foreach (var machine in new[] { true, false })
            if (registry(machine, key, "EnableScripts") is int scripts) return scripts == 0 ? "Restricted" : Known(registry(machine, key, "ExecutionPolicy") as string) ?? "Restricted";
        return null;
    }

    private static string? Known(string? policy) => new[] { "Restricted", "AllSigned", "RemoteSigned", "Unrestricted", "Bypass" }.FirstOrDefault(p => p.Equals(policy, StringComparison.OrdinalIgnoreCase))
        ?? (policy is null or "" || policy.Equals("Undefined", StringComparison.OrdinalIgnoreCase) ? null : policy);

    private (string? Rule, string? Chosen, bool IsThere) Configured(string folder)
    {
        if (folder.Length == 0) return default;
        try
        {
            if (Files.ReadIfThere(Path.Combine(folder, "powershell.config.json")) is not { } text) return default;
            using var read = JsonDocument.Parse(text, new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            JsonElement? In(JsonElement? of, string name) => of is { ValueKind: JsonValueKind.Object } its && its.TryGetProperty(name, out var value) ? value : null;
            string? Policy(JsonElement? of) => of is { ValueKind: JsonValueKind.String } its ? Known(its.GetString()) : null;
            var ruled = In(In(read.RootElement, "PowerShellPolicies"), "ScriptExecution");
            var rule = In(ruled, "UseWindowsPowerShellPolicySetting") is { ValueKind: JsonValueKind.True } ? Rule(Ruled) : In(ruled, "EnableScripts") switch
            {
                { ValueKind: JsonValueKind.False } => "Restricted",
                { ValueKind: JsonValueKind.True } => Policy(In(ruled, "ExecutionPolicy")) ?? "Restricted",
                _ => null,
            };
            return (rule, Policy(In(read.RootElement, "Microsoft.PowerShell:ExecutionPolicy")), true);
        }
        // PowerShell doesn't start with one that it can't read.
        catch (JsonException) { return ("Restricted", null, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return default; }
    }

    /// By the installer. Says whether Tab works now.
    public bool SetUp(ShortCommands shorts)
    {
        // Taken away before, so it isn't wanted.
        if (shorts.Tab == false) return false;
        // Already there from the person, or nowhere to put it.
        if (Look() is var look && look.Shells.All(s => s.HasLine || s.Problem is not null)) return look.IsOn;
        AddAndNote(shorts);
        return true;
    }

    public void Set(ShortCommands shorts, bool on)
    {
        if (on) { AddAndNote(shorts); return; }
        // First, so that no installation adds it again wherever it could be taken out.
        try { shorts.Tab = false; }
        finally { Remove(); }
    }

    /// Also when it failed in one of two places.
    private void AddAndNote(ShortCommands shorts)
    {
        try { Add(); }
        finally { if (Look().IsOn) shorts.Tab = true; }
    }

    /// Before OmniGraft is uninstalled, after its words are gone. Where terminals still find another omnigraft, the line belongs to that one.
    public void Uninstall(ShortCommands shorts)
    {
        if (shorts.IsStillFound) return;
        // Taken out by hand, which is as good as the switch. Not when a profile can't be read now.
        if (shorts.CanRead && shorts.Tab == true && new[] { Seven, Five }.SelectMany(FilesOf).All(f => HasLine(f) == false)) shorts.Tab = false;
        Remove();
    }

    /// The same for the folder that OmniGraft usually has, for one that is uninstalled with a folder of its own. See ShortCommands.RemoveFromUsualFolder.
    public static void UninstallFromUsualFolder()
    {
        if (Files.Same(AccountStore.DefaultRoot, AccountStore.UsualRoot)) return;
        var store = new AccountStore(AccountStore.UsualRoot) { UserPath = WindowsPath.For(null) };
        For(store)?.Uninstall(new(store));
    }

    /// A profile as it is, letter for letter: also one whose letters aren't UTF-8 is written back unchanged.
    private sealed record Profile(string Text, Encoding Letters, byte[] Mark)
    {
        public bool IsSigned => Text.Contains("# SIG # Begin signature block", StringComparison.OrdinalIgnoreCase);

        public static Profile? Read(string file)
        {
            try { return Of(File.ReadAllBytes(file), file); }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }
        }

        public static Profile Of(byte[] bytes, string file)
        {
            var (letters, mark) = bytes switch
            {
                [0xFF, 0xFE, 0, 0, ..] => (null, 0),
                [0xFF, 0xFE, ..] => (Encoding.Unicode, 2),
                [0xFE, 0xFF, ..] => (Encoding.BigEndianUnicode, 2),
                [0xEF, 0xBB, 0xBF, ..] => (Encoding.Latin1, 3),
                _ => (Encoding.Latin1, 0),
            };
            var text = letters?.GetString(bytes, mark, bytes.Length - mark);
            if (letters is null || text is null || text.Contains('\0') || !letters.GetBytes(text).AsSpan().SequenceEqual(bytes.AsSpan(mark))) throw new GraftException(Phrase.Of($"The profile can’t be read, so nothing was changed: {file}"));
            return new(text, letters, bytes[..mark]);
        }

        public List<(string Text, string End)> Lines()
        {
            List<(string, string)> lines = [];
            for (var at = 0; at < Text.Length;)
            {
                var end = Text.IndexOf('\n', at);
                if (end < 0) { lines.Add((Text[at..], "")); break; }
                var stop = end > at && Text[end - 1] == '\r' ? end - 1 : end;
                lines.Add((Text[at..stop], Text[stop..(end + 1)]));
                at = end + 1;
            }
            return lines;
        }
    }
}
