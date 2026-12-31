using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>Folders of accounts that a restore finds again: under the name they have in the Recycle Bin, after an undo, and without a list that still names them.</summary>
public sealed partial class AccountStore
{
    /// An account that an undo took off the list, as it was there. Id is the one in the backup.
    private sealed record Taken(string Id, Account Account);
    private string TakenFile => Path.Combine(Root, Erase.Backups, "taken back.json");

    /// Only helps to find an account again, so a note that can't be read is none.
    private IReadOnlyList<Taken> TakenBack()
    {
        try { return Files.ReadIfThere(TakenFile) is { } text && JsonSerializer.Deserialize<List<Taken>>(text) is { } all ? [.. all.Where(t => t is { Id: not null } && IsUsable(t.Account))] : []; }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return []; }
    }

    private void NoteTaken(Account account)
    {
        Taken its = new(AccountFile.IdOf(account), account);
        // Those whose folder is gone can't come back.
        Files.WriteAtomic(TakenFile, JsonSerializer.Serialize(TakenBack().Where(t => t.Id != its.Id && Directory.Exists(t.Account.HomeDir)).Append(its)));
    }

    /// Whether anything was counted or chosen for it, which would be deleted when a new account is made in its place.
    private bool HasRecords(Account account)
    {
        if (File.Exists(new LimitHistory(Root).PathOf(account)) || new TokenLog(Root).Has(account)) return true;
        try { return new AccountStarts(Root).Has(account) || new ApiServices(Root).Has(account) || new ShortCommands(this).Has(account); }
        catch (GraftException) { return true; }
    }

    /// The name without what RecycleLeft puts behind it, as in work.1.
    private static string WithoutNumber(string name) => Path.GetExtension(name) is { Length: > 1 } end && end[1..].All(char.IsAsciiDigit) ? Path.GetFileNameWithoutExtension(name) : name;

    /// A name with what is put behind it when there is such a folder already, or in the Recycle Bin. One word, so that no file can lead elsewhere.
    internal static bool IsFolderName(string folder) => WithoutNumber(folder) is { Length: > 0 and <= 100 } name && folder.Length <= 110 && name.All(IsWordCharacter) && name[0] != '-' && !IsReserved(name);

    /// Where the folder of an account belongs that has another name since it was in the bin.
    private static string PlaceFor(string folder)
    {
        var place = Path.Combine(Path.GetDirectoryName(folder)!, WithoutNumber(Path.GetFileName(folder)));
        if (Files.Same(place, folder)) return folder;
        var (free, n) = (place, 1);
        while (Path.Exists(free)) free = $"{place}-{++n}";
        return free;
    }

    /// The one of NewerApps is made with their first account, so without a folder of one it isn't missing.
    private bool IsListMissing => !File.Exists(ListFile) || IsLost(true, []);
    /// Folders of accounts are here, and no list that names them.
    public bool HasLostList => IsListLost(false) || IsListLost(true);
    public bool IsListLost(bool isNewer) => !File.Exists(ListFor(isNewer)) && HasFolders(isNewer);
    private bool IsLost(bool isNewer, IReadOnlyList<string> damaged) => damaged.Contains(NewerApps.FileFor(ListName, isNewer)) || !File.Exists(ListFor(isNewer)) && (!isNewer || HasFolders(true));

    private string LostFile(bool isNewer) => Path.Combine(Root, Erase.Backups, NewerApps.FileFor("list was missing.txt", isNewer));

    /// The lists that aren't here before a change, and whether folders of their accounts are. The change itself can make a folder.
    private IReadOnlyList<(bool IsNewer, bool HadFolders)> MissingLists() => [.. new[] { false, true }.Where(n => !File.Exists(ListFor(n))).Select(n => (n, HasFolders(n)))];

    /// A missing list counts as an empty one, and the change writes it anew. Afterwards nothing would show that there was another one.
    private void NoteLostLists(IReadOnlyList<(bool IsNewer, bool HadFolders)> missing, bool hasNewer)
    {
        foreach (var (isNewer, hadFolders) in missing)
        {
            // Nothing was lost before the first account and the first backup. The one of NewerApps isn't written without folders or accounts, see WriteList.
            if (!hadFolders && (isNewer && !hasNewer || !Directory.Exists(Path.Combine(Root, Erase.Backups)))) continue;
            try { Files.WriteAtomic(LostFile(isNewer), hadFolders ? "folders" : ""); }
            // It only helps to notice it.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// Whether this list had accounts and was missing when a change wrote it anew.
    /// <param name="hadAccounts">Whether the last backup has any of its accounts.</param>
    public bool WasListLost(bool isNewer, bool hadAccounts)
    {
        try { return Files.ReadIfThere(LostFile(isNewer)) is { } text && (hadAccounts || text.Length > 0); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    public void ForgetLostList()
    {
        foreach (var file in new[] { LostFile(false), LostFile(true) })
            try { if (File.Exists(file)) File.Delete(file); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// Folders of accounts here that no account of the backup claims, while the list that named them can't be read any more. Each gets its folder's name, and is paused, as its login may be in use elsewhere.
    /// Only of the apps whose list it is, as the other one still names its own.
    private IReadOnlyList<Account> Unclaimed(IReadOnlyList<BackupAccount> saved, IReadOnlyList<string> damaged)
    {
        var (found, taken) = (new List<Account>(), TakenBack());
        try
        {
            foreach (var app in Enum.GetValues<Provider>().Where(p => IsLost(NewerApps.Has(p), damaged)))
            {
                var place = Path.Combine(Profiles, Providers.Key(app));
                if (!AppCaches.IsFolder(place)) continue;
                foreach (var folder in Directory.GetDirectories(place).Order(StringComparer.OrdinalIgnoreCase))
                {
                    var home = Path.Combine(folder, "home");
                    if (Files.IsLink(folder) || !Directory.Exists(home) || saved.Any(s => !s.IsDefault && IsFolderOf(folder, s, taken))) continue;
                    var word = new string([.. Path.GetFileName(folder).Select(c => IsWordCharacter(c) ? c : '-')]).TrimStart('-');
                    if (word.Length > 36) word = word[..36];
                    if (!IsName(word)) word = "found";
                    var name = word;
                    for (var n = 2; found.Any(a => a.Provider == app && Named(a, name)); n++) name = $"{word}-{n}";
                    found.Add(new() { Provider = app, Name = name, Created = new(Directory.GetCreationTimeUtc(folder), TimeSpan.Zero), DataDir = Path.Combine(folder, "data"), HomeDir = home, Paused = true });
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of($"The folders of the accounts can’t be listed, so nothing was changed. {e.Message}")); }
        return found;
    }

    /// What an undo needs. Unlike for a backup, damaged tags or marks don't matter, as KeepNow leaves those alone then. Null without a list that can be read.
    /// <param name="next">What the restore brings, which can be a note about an account that nothing is noted about now.</param>
    public IReadOnlyList<BackupAccount>? ForUndo(IReadOnlyList<BackupAccount>? next = null)
    {
        if (Damaged().Intersect(NewerApps.Both(ListName)).Any() || HasLostList) return null;
        var saved = Saved();
        return [.. UsualForBackup(p => next?.Any(a => a.IsDefault && a.App == p) == true), .. saved.Select(For)];
    }

    /// Leaves what couldn't be read then as it is now.
    private IReadOnlyList<BackupAccount> KeepNow(IReadOnlyList<Account> list, IReadOnlyList<BackupAccount> saved, IReadOnlyList<string>? unread)
    {
        if (unread is not { Count: > 0 }) return saved;
        var defaults = Defaults();
        return [.. saved.Where(s => !(s.IsDefault && unread.Contains(NewerApps.FileFor(DefaultsName, NewerApps.Has(s.App))))).Select(s =>
        {
            var now = s.IsDefault ? defaults.GetValueOrDefault(s.App) ?? Account.Default(s.App) : list.FirstOrDefault(a => a.Provider == s.App && AccountFile.IdOf(a) == s.Id);
            if (now is null) return s;
            if (unread.Contains("tags.json")) s = s with { Group = now.Group, MoreTags = now.MoreTags };
            return unread.Contains("marks.json") ? s with { Initials = now.Initials, Colour = now.Colour } : s;
        })];
    }
}
