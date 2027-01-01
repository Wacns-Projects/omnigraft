using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>Assistants that run by themselves on this PC and have no account here.</summary>
public enum OtherAssistant { OpenClaw, Hermes }

public enum AssistantFileKind { Work, Character, Person, Look, Memory, Day, Skill }

/// <summary>One text that such an assistant works with. Name is where it is below Root, its folder.</summary>
public sealed record AssistantFile(OtherAssistant Of, AssistantFileKind Kind, string Name, string Root)
{
    public string Path => System.IO.Path.Combine(Root, Name);
    /// How many letters Hermes takes in, or 0. Its settings can have another number, which isn't read.
    public int Most => Of != OtherAssistant.Hermes ? 0 : Kind switch { AssistantFileKind.Memory => 2200, AssistantFileKind.Person => 1375, _ => 0 };
}

/// <summary>What is there of one. With a problem, its files couldn't be looked for.</summary>
public sealed record AssistantFolder(OtherAssistant Of, IReadOnlyList<AssistantFile> Files, string? Problem = null);

/// <summary>A text as it was read. Hash tells whether the file is still the same when it is saved.</summary>
public sealed record AssistantText(string Text, string Hash);

/// <summary>The file is another one than was shown. Now is what it holds.</summary>
public sealed class AssistantFileChangedException(AssistantText now) : GraftException(Phrase.Of("The file was changed meanwhile, probably by the assistant itself. Nothing was saved."))
{
    public AssistantText Now => now;
}

/// <summary>Where to look. Tests have folders of their own.</summary>
public sealed record AssistantPlaces(string Home, string Local, Func<string, string?> Variable)
{
    public static AssistantPlaces OfThisPc() => new(Launcher.RealHome, Apps.Local, Environment.GetEnvironmentVariable);
}

/// <summary>Shows and saves the texts of OpenClaw and Hermes: only those with the names below, never a sign-in, an .env file, a database or a conversation. Of OpenClaw's settings, one path is read.
/// As on docs.openclaw.ai and in the source of both, seen on 1 January 2027.</summary>
/// <param name="backups">A folder of OmniGraft for what was there before.</param>
public sealed partial class OtherAssistants(AssistantPlaces places, string backups)
{
    public const string BackupName = "assistant-files";
    public const int Longest = 2 << 20;
    private const int MostFiles = 1000, KeptEach = 10;
    private static readonly (string Name, AssistantFileKind Kind)[] OfOpenClaw =
        [("AGENTS.md", AssistantFileKind.Work), ("SOUL.md", AssistantFileKind.Character), ("USER.md", AssistantFileKind.Person), ("IDENTITY.md", AssistantFileKind.Look), ("MEMORY.md", AssistantFileKind.Memory)];
    private static readonly (string Name, AssistantFileKind Kind)[] OfHermes =
        [("SOUL.md", AssistantFileKind.Character), (@"memories\MEMORY.md", AssistantFileKind.Memory), (@"memories\USER.md", AssistantFileKind.Person)];

    public static string NameOf(OtherAssistant its) => its == OtherAssistant.OpenClaw ? "OpenClaw" : "Hermes";

    /// Those with a folder here. It can be left from one that was removed.
    public IReadOnlyList<OtherAssistant> Found() => [.. Enum.GetValues<OtherAssistant>().Where(a => StateOf(a) is { } folder && StartFolder.IsOnDrive(folder) && Directory.Exists(folder))];

    public IReadOnlyList<AssistantFolder> Look() => [.. Found().Select(Look)];

    private AssistantFolder Look(OtherAssistant its)
    {
        try
        {
            var place = its == OtherAssistant.Hermes ? StateOf(its)! : Workspace(StateOf(its)!);
            if (!StartFolder.IsOnDrive(place)) throw new GraftException(Phrase.Of("Its folder is on the network, where OmniGraft doesn’t look."));
            if (!Directory.Exists(place)) throw new GraftException(Phrase.Of($"{place} isn’t there."));
            var files = (its == OtherAssistant.Hermes ? OfHermes : OfOpenClaw).Select(f => new AssistantFile(its, f.Kind, f.Name, place)).ToList();
            if (its == OtherAssistant.OpenClaw && Goes(place, "memory"))
                files.AddRange(new DirectoryInfo(Path.Combine(place, "memory")).EnumerateFiles("*.md").Where(f => f.Name.EndsWith(".md", StringComparison.OrdinalIgnoreCase)).OrderByDescending(f => f.Name, StringComparer.OrdinalIgnoreCase)
                    .Take(MostFiles).Select(f => new AssistantFile(its, AssistantFileKind.Day, Path.Combine("memory", f.Name), place)));
            // Hermes sorts its skills into folders.
            files.AddRange(Skills(place, "skills", its == OtherAssistant.Hermes ? 3 : 1).Take(MostFiles).Select(n => new AssistantFile(its, AssistantFileKind.Skill, n, place)));
            return new(its, [.. files.Where(f => File.Exists(f.Path) && IsItself(f.Root, f.Name))]);
        }
        catch (GraftException e) { return new(its, [], e.Message); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new(its, [], Phrase.Of("Windows couldn’t read its folder.")); }
    }

    private static IEnumerable<string> Skills(string place, string below, int depth)
    {
        if (!Goes(place, below)) yield break;
        foreach (var name in new DirectoryInfo(Path.Combine(place, below)).EnumerateDirectories().Select(d => d.Name).Where(n => !n.StartsWith('.')).Order(StringComparer.OrdinalIgnoreCase).ToList())
        {
            var folder = Path.Combine(below, name);
            if (File.Exists(Path.Combine(place, folder, "SKILL.md"))) yield return Path.Combine(folder, "SKILL.md");
            else if (depth > 1) foreach (var its in Skills(place, folder, depth - 1)) yield return its;
        }
    }

    private static bool Goes(string root, string name) => Directory.Exists(Path.Combine(root, name)) && IsItself(root, name);

    /// Whether no link stands on the way below the folder. One could lead to a sign-in, also to one in the same folder.
    private static bool IsItself(string root, string name) => new FileInfo(Path.Combine(root, name)).LinkTarget is null && Files.Same(Files.Real(Path.Combine(root, name)), Path.Combine(Files.Real(root), name));

    /// Once more at each reading and saving, whatever it is given.
    private static bool IsOurs(AssistantFile its)
    {
        var parts = its.Name.Split('\\');
        if (parts.Any(p => p.Length == 0 || p.StartsWith('.') || p.AsSpan().IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)) return false;
        return (its.Of == OtherAssistant.Hermes ? OfHermes : OfOpenClaw).Contains((its.Name, its.Kind))
            || its is { Of: OtherAssistant.OpenClaw, Kind: AssistantFileKind.Day } && parts is ["memory", var day] && day.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
            || its.Kind == AssistantFileKind.Skill && parts[0] == "skills" && parts[^1] == "SKILL.md" && parts.Length >= 3 && parts.Length <= (its.Of == OtherAssistant.Hermes ? 5 : 3);
    }

    // Where they are.

    private string? StateOf(OtherAssistant its)
    {
        if (its == OtherAssistant.Hermes) return Value("HERMES_HOME") is { } own ? Whole(own, places.Home) : Path.Combine(places.Local, "hermes");
        if (Value("OPENCLAW_STATE_DIR") is { } state) return Whole(state, OpenClawHome);
        if (OpenClawHome is not { } home) return null;
        return Value("OPENCLAW_PROFILE") is not { } profile || profile.Equals("default", StringComparison.OrdinalIgnoreCase) ? Path.Combine(home, ".openclaw")
            : ProfileName().IsMatch(profile) ? Path.Combine(home, ".openclaw-" + profile) : null;
    }

    /// Git Bash writes HOME in a way that Windows doesn't know, and then the next one counts.
    private string? OpenClawHome => Value("OPENCLAW_HOME") is { } own ? Whole(own, places.Home) : Value("HOME") is { } home && Whole(home, null) is { } its ? its : places.Home;
    private string? Value(string name) => places.Variable(name)?.Trim() is { Length: > 0 } value ? value : null;

    /// Null for one that isn't sure, such as with a variable in it.
    private static string? Whole(string path, string? home)
    {
        if (home is not null && (path == "~" || path.StartsWith("~/", StringComparison.Ordinal) || path.StartsWith(@"~\", StringComparison.Ordinal))) path = home + path[1..];
        try { return path.AsSpan().IndexOfAny('$', '%') < 0 && Path.IsPathFullyQualified(path) ? Files.Full(path) : null; }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or IOException) { return null; }
    }

    private string Workspace(string state)
    {
        static GraftException Unsure() => new(Phrase.Of("OmniGraft can’t tell from openclaw.json where its files are."));
        var config = Value("OPENCLAW_CONFIG_PATH") is { } own ? Whole(own, OpenClawHome) ?? throw Unsure() : Path.Combine(state, "openclaw.json");
        if (!StartFolder.IsOnDrive(config)) throw Unsure();
        if (File.Exists(config))
        {
            if (new FileInfo(config) is var info && (info.LinkTarget is not null || info.Length > Longest)) throw Unsure();
            try
            {
                // The file can have keys in it. Nothing of it is kept but this path.
                var bytes = Files.Retry(() => File.ReadAllBytes(config));
                using var all = JsonDocument.Parse(bytes.AsMemory(bytes.AsSpan().StartsWith("\uFEFF"u8) ? 3 : 0), new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
                JsonElement? root = all.RootElement;
                var (agents, defaults) = (root.Field("agents"), root.Field("agents").Field("defaults"));
                if (defaults.Field("workspace") is { } its) return Whole(((JsonElement?)its).Text() ?? "", OpenClawHome) ?? throw Unsure();
                // It may stand in another file then.
                if (new[] { root, agents, defaults }.Any(p => p.Field("$include") is not null)) throw Unsure();
            }
            // OpenClaw also takes JSON with names that have no quotation marks.
            catch (JsonException) { throw Unsure(); }
        }
        return Value("OPENCLAW_WORKSPACE_DIR") is { } chosen ? Whole(chosen, null) ?? throw Unsure() : Path.Combine(state, "workspace");
    }

    // The texts.

    public AssistantText Read(AssistantFile its)
    {
        Refuse(its);
        return Made(Bytes(its));
    }

    private static void Refuse(AssistantFile its)
    {
        if (!IsOurs(its) || !StartFolder.IsOnDrive(its.Root)) throw new GraftException(Phrase.Of("OmniGraft doesn’t open this file."));
        if (!File.Exists(its.Path)) throw new GraftException(Phrase.Of("The file isn’t there any more."));
        if (!IsItself(its.Root, its.Name)) throw new GraftException(Phrase.Of("This is a link to another file, which OmniGraft doesn’t open."));
    }

    private static byte[] Bytes(AssistantFile its) => new FileInfo(its.Path).Length <= Longest ? Files.Retry(() => File.ReadAllBytes(its.Path)) : throw new GraftException(Phrase.Of("The file is too large to be shown here."));

    private static AssistantText Made(byte[] bytes)
    {
        string text;
        try { text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes.AsSpan().StartsWith("\uFEFF"u8) ? bytes.AsSpan(3) : bytes); }
        catch (DecoderFallbackException) { text = "\0"; }
        return text.Contains('\0') ? throw new GraftException(Phrase.Of("The file isn’t plain text, so it can’t be shown here.")) : new(text, Convert.ToHexString(SHA256.HashData(bytes)));
    }

    /// Hands back what the file holds now. What was there before is kept first.
    /// <param name="was">The hash of the text that was changed.</param>
    public AssistantText Save(AssistantFile its, string text, string was)
    {
        Refuse(its);
        if (text.Contains('\0')) throw new GraftException(Phrase.Of("The text has signs in it that can’t be saved."));
        using var held = Hold(its);
        var bytes = Bytes(its);
        var now = Made(bytes);
        if (now.Hash != was) throw new AssistantFileChangedException(now);
        if (Plain(text) == Plain(now.Text)) return now;
        // Hermes refuses its own changes when the separators aren't just so.
        var made = its.Most > 0 ? string.Join(Between, Entries(text)) : HasOnlyCrLf(now.Text) ? Plain(text).Replace("\n", "\r\n") : Plain(text);
        if (its.Most > 0 && Letters(made) is var letters && letters > its.Most && letters > Letters(now.Text))
            throw new GraftException(Phrase.Count(letters - its.Most, $"It is 1 letter too long for Hermes. Nothing was saved.", $"It is {MessageNumbers.Count(letters - its.Most):count} letters too long for Hermes. Nothing was saved."));
        byte[] written = [.. bytes.AsSpan().StartsWith("\uFEFF"u8) ? "\uFEFF"u8 : [], .. new UTF8Encoding(false).GetBytes(made)];
        if (written.Length > Longest) throw new GraftException(Phrase.Of("The text is too long to be saved."));
        Keep(its, bytes);
        // As late as possible, as OpenClaw takes no notice of anybody else.
        Refuse(its);
        if (Made(Bytes(its)) is var last && last.Hash != was) throw new AssistantFileChangedException(last);
        Files.WriteAtomic(its.Path, written, isChecked: true);
        return Made(written);
    }

    /// With both kinds, one of them alone says nothing about the file.
    private static bool HasOnlyCrLf(string text) => text.Contains("\r\n") && !text.Replace("\r\n", "").AsSpan().ContainsAny('\r', '\n');

    private const string Between = "\n§\n";

    /// With the line ends of a box or a file made alike. Other signs that end a line somewhere stay as they are.
    public static string Plain(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');

    /// The entries of Hermes' memory. A § within a line belongs to the text.
    internal static IReadOnlyList<string> Entries(string text) => [.. Line().Split(Plain(text)).Select(e => e.Trim()).Where(e => e.Length > 0)];

    /// As Hermes counts them: with the separators, and a sign outside the usual plane as one.
    public static int Letters(string text) => string.Join(Between, Entries(text)).EnumerateRunes().Count();

    /// Hermes locks the first byte of a file beside it while it saves. Where there is none it was never at work, and none is made.
    private static FileStream? Hold(AssistantFile its)
    {
        var place = its.Path + ".lock";
        if (its.Most == 0 || !File.Exists(place) || !IsItself(its.Root, its.Name + ".lock")) return null;
        for (var attempt = 0; ; attempt++)
        {
            FileStream? file = null;
            try
            {
                file = new(place, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
                file.Lock(0, 1);
                return file;
            }
            catch (IOException) when (attempt < 20) { file?.Dispose(); Thread.Sleep(100); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { file?.Dispose(); throw new GraftException(Phrase.Of("Hermes is saving its memory now. Nothing was saved. Try again in a moment.")); }
        }
    }

    // What was there before.

    private string KeyOf(AssistantFile its) => $"{NameOf(its.Of)}-{Odd().Replace(its.Name, "-")}-{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Files.Full(its.Path).ToUpperInvariant())))[..8]}";
    private IReadOnlyList<string> KeptOf(AssistantFile its) => !Directory.Exists(backups) ? [] : [.. Directory.EnumerateFiles(backups, KeyOf(its) + ".*.md").Order(StringComparer.Ordinal)];

    private void Keep(AssistantFile its, byte[] bytes)
    {
        Files.WriteAtomic(Path.Combine(backups, $"{KeyOf(its)}.{DateTime.UtcNow.Ticks:D19}.md"), bytes, replace: false, isPrivate: true, isChecked: true);
        foreach (var old in KeptOf(its).SkipLast(KeptEach))
            try { File.Delete(old); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// What the file held before it was last saved here, or null.
    public string? Earlier(AssistantFile its) => KeptOf(its) is [.., var last] ? Made(Files.Retry(() => File.ReadAllBytes(last))).Text : null;

    [GeneratedRegex(@"(?:\A|(?<=\n))[ \t]*§[ \t]*(?:\n|\z)")] private static partial Regex Line();
    [GeneratedRegex("[^A-Za-z0-9]+")] private static partial Regex Odd();
    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9_-]{0,63}\z")] private static partial Regex ProfileName();
}
