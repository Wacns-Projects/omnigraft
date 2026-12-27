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
        try { return new AccountStarts(Root).Has(account) || new ShortCommands(this).Has(account); }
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

    private bool IsListMissing => !File.Exists(ListFile);
    /// Folders of accounts are here, and no list that names them.
    public bool HasLostList => IsListMissing && HasFolders();

    internal const string LostName = "list was missing.txt";
    private string LostFile => Path.Combine(Root, Erase.Backups, LostName);

    /// A missing list counts as an empty one, and the change writes it anew. Afterwards nothing would show that there was another one.
    private void NoteLostList(bool hadFolders)
    {
        // Nothing was lost before the first account and the first backup.
        if (!IsListMissing || !hadFolders && !Directory.Exists(Path.GetDirectoryName(LostFile))) return;
        try { Files.WriteAtomic(LostFile, hadFolders ? "folders" : ""); }
        // It only helps to notice it.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// Whether a list with accounts was missing when a change wrote it anew.
    /// <param name="hadAccounts">Whether the last backup has any that were added.</param>
    public bool WasListLost(bool hadAccounts)
    {
        try { return Files.ReadIfThere(LostFile) is { } text && (hadAccounts || text.Length > 0); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    public void ForgetLostList() { try { if (File.Exists(LostFile)) File.Delete(LostFile); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }

    /// Folders of accounts here that no account of the backup claims, while the list that named them can't be read any more. Each gets its folder's name, and is paused, as its login may be in use elsewhere.
    private IReadOnlyList<Account> Unclaimed(IReadOnlyList<BackupAccount> saved)
    {
        var (found, taken) = (new List<Account>(), TakenBack());
        try
        {
            foreach (var app in Enum.GetValues<Provider>())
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
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException($"The folders of the accounts can’t be listed, so nothing was changed. {e.Message}"); }
        return found;
    }

    /// What an undo needs. Unlike for a backup, damaged tags or marks don't matter, as KeepNow leaves those alone then. Null without a list that can be read.
    public IReadOnlyList<BackupAccount>? ForUndo()
    {
        if (Damaged().Contains("accounts.json") || IsListMissing && HasFolders()) return null;
        var (saved, defaults) = (Saved(), Defaults());
        return [.. Enum.GetValues<Provider>().Select(p => For(defaults.GetValueOrDefault(p) ?? Account.Default(p))), .. saved.Select(For)];
    }

    /// Leaves what couldn't be read then as it is now.
    private IReadOnlyList<BackupAccount> KeepNow(IReadOnlyList<Account> list, IReadOnlyList<BackupAccount> saved, IReadOnlyList<string>? unread)
    {
        if (unread is not { Count: > 0 }) return saved;
        var defaults = Defaults();
        return [.. saved.Where(s => !(s.IsDefault && unread.Contains("defaults.json"))).Select(s =>
        {
            var now = s.IsDefault ? defaults.GetValueOrDefault(s.App) ?? Account.Default(s.App) : list.FirstOrDefault(a => a.Provider == s.App && AccountFile.IdOf(a) == s.Id);
            if (now is null) return s;
            if (unread.Contains("tags.json")) s = s with { Group = now.Group, MoreTags = now.MoreTags };
            return unread.Contains("marks.json") ? s with { Initials = now.Initials, Colour = now.Colour } : s;
        })];
    }
}
