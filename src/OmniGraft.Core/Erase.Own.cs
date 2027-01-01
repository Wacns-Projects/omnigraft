using System.Text.RegularExpressions;

namespace OmniGraft.Core;

public static partial class Erase
{
    private const string App = "(claude|chatgpt|antigravity|kimi|grok)";

    /// What OmniGraft writes in each of its folders. Another program can have a folder of the same name when OMNIGRAFT_HOME leads to one that isn't OmniGraft's alone.
    private static readonly Dictionary<string, Regex> Inside = new Dictionary<string, string>
    {
        ["history"] = $@"{App}-[0-9a-f]{{16}}\.jsonl", ["tokens"] = $@"{App}-[0-9a-f]{{16}}\.bin(\.damaged)?", ["checks"] = $@"({App}|sign-in)-[0-9a-f]{{16}}(-second)?\.(txt|last\.json|since\.json)",
        ["hooks"] = @"[0-9a-f]{16}(\.codex|\.say)?\.(json|backup)", ["speech"] = @"ggml-[\w.-]+\.bin(\.part)?", ["icons"] = $@"{App}-[a-z0-9_-]{{1,60}}\.ico", [AccountPictures.FolderName] = @"[0-9a-f]{32}\.png", ["kept"] = $"{App}-[0-9a-f]{{16}}",
        ["deleted"] = @"[0-9a-f]{12}(\.tmp|\.zip)?", ["exports"] = @"[0-9a-f]{12}(\.tmp|\.zip)?", ["short-commands-old"] = @"[0-9a-f]{32}\.exe", [SessionProgram.FolderName] = "[0-9a-f]+-[0-9a-f]+", [TemporarySession.FolderName] = "[0-9a-f]{8}", [OnlinePages.FolderName] = App, [SetupShare.FolderName] = @"[0-9a-f]{16}", [WebFolder.MirrorName] = @"pc-[0-9a-f]{32}\.json", [WebFolder.PendingName] = @"pc-[0-9a-f]{32}\.json",
        [Backups] = @"\d{4}-\d\d-\d\d \d\d-\d\d-\d\d\.omnigraft-backup|undo\.json|choices\.json|sign-ins( found damaged)?\.bin|found damaged\.json|taken back\.json|erasing\.json|(more-)?list was missing\.txt|((more-)?(accounts|defaults)|tags|marks) before erasing \d{8}-\d{6}\.json",
    }.ToDictionary(p => p.Key, p => new Regex($"^({p.Value})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), StringComparer.OrdinalIgnoreCase);

    /// Not finished when OmniGraft was cut off while it wrote.
    [GeneratedRegex(@"\.[0-9a-f]{32}\.tmp$", RegexOptions.IgnoreCase)] private static partial Regex Unfinished();
    [GeneratedRegex(@"^(((more-)?(accounts|defaults)|settings|tags|marks)\.damaged(-\d+)?\.json|moving-[0-9a-f]{16}\.lock)$", RegexOptions.IgnoreCase)] private static partial Regex SetAside();

    /// <summary>Something directly in OmniGraft's folder. Takes is what goes: all of it at once, or what is known in it. Stays is what nobody here knows.</summary>
    private sealed record OwnPart(FileSystemInfo Item, IReadOnlyList<(FileSystemInfo Item, string To)> Takes, IReadOnlyList<string> Stays);

    /// The accounts are looked at on their own, and the gates stay.
    private static List<OwnPart> Own(AccountStore store)
    {
        var (aside, parts) = (Path.Combine(store.Root, Aside), new List<OwnPart>());
        IReadOnlySet<string>? words = null;
        foreach (var item in new DirectoryInfo(store.Root).GetFileSystemInfos())
        {
            if (item.Name.ToLowerInvariant() is ".lock" or AccountStore.OpeningLock || item is DirectoryInfo && item.Name.ToLowerInvariant() is "profiles" or "erased omnigraft files") continue;
            var isLink = item.Attributes.HasFlag(FileAttributes.ReparsePoint);
            if (item is DirectoryInfo folder && !isLink && (Inside.ContainsKey(item.Name) || item.Name.Equals(ShortCommands.FolderName, StringComparison.OrdinalIgnoreCase)))
            {
                var isBackups = item.Name.Equals(Backups, StringComparison.OrdinalIgnoreCase);
                // What is still to be done stands in there, and stays until it is.
                var all = folder.GetFileSystemInfos().Where(i => !(isBackups && i.Name.Equals("next.json", StringComparison.OrdinalIgnoreCase))).ToList();
                var known = all.Where(i => IsKnown(item.Name, i)).ToList();
                var stays = all.Except(known).Select(i => Path.Combine(item.Name, i.Name)).ToList();
                parts.Add(new(item, stays.Count == 0 && !isBackups ? [(item, aside)] : [.. known.Select(i => (i, Path.Combine(aside, item.Name)))], stays));
            }
            else if (!isLink && item is FileInfo && (Items.Contains(Unfinished().Replace(item.Name, "")) || SetAside().IsMatch(Unfinished().Replace(item.Name, "")))) parts.Add(new(item, [(item, aside)], []));
            else parts.Add(new(item, [], [item.Name]));
        }
        return parts;

        bool IsKnown(string folder, FileSystemInfo item)
        {
            if (item.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
            var name = Unfinished().Replace(item.Name, "");
            if (Inside.TryGetValue(folder, out var names)) return names.IsMatch(name) && (item is DirectoryInfo) == (folder.ToLowerInvariant() is "kept" or OnlinePages.FolderName or SessionProgram.FolderName or TemporarySession.FolderName || folder.ToLowerInvariant() is "deleted" or "exports" && !name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
            return item is FileInfo && (words ??= new ShortCommands(store).OwnFiles()).Contains(name);
        }
    }

    /// Folders that agents and terminals of an account of Antigravity find as the person's own, but which are really in the folder of the account.
    private static readonly HashSet<string> OfTheApp = new(StringComparer.OrdinalIgnoreCase) { ".gemini", ".antigravity", ".antigravity-ide", ".antigravity-server", ".cache", ".npm", ".local", "AppData" };

    /// What isn't known to be the app's, and would go with the account.
    internal static HomeFiles? OthersIn(string folder, Account? account)
    {
        var home = Path.Combine(folder, "home");
        if (!Path.GetFileName(Path.GetDirectoryName(folder))!.Equals(Providers.Key(Provider.Antigravity), StringComparison.OrdinalIgnoreCase) || !Directory.Exists(home)) return null;
        var (names, files, bytes) = (new List<string>(), 0, 0L);
        foreach (var item in new DirectoryInfo(home).GetFileSystemInfos().Where(i => !i.Attributes.HasFlag(FileAttributes.ReparsePoint) && !OfTheApp.Contains(i.Name)).OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase))
        {
            var its = item is DirectoryInfo sub ? sub.EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false }).ToList() : [(FileInfo)item];
            // An empty folder is no loss.
            if (its.Count == 0) continue;
            names.Add(item.Name);
            (files, bytes) = (files + its.Count, bytes + its.Sum(f => f.Length));
        }
        return names.Count == 0 ? null : new(account, names, files, bytes);
    }
}

/// <summary>Files in the home folder of an account that aren't the app's own, such as a project. Names are those directly in it, and Account is null for one that was removed.</summary>
public sealed record HomeFiles(Account? Account, IReadOnlyList<string> Names, int Files, long Bytes);
