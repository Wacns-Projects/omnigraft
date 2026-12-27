using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>What an erase that was cut off had done. Problem says why the account in hand couldn't be put back yet.</summary>
public sealed record EraseCut(int Accounts, int GoneAccounts, int Folders, int GoneFolders, string? Problem)
{
    /// The rest was said when erasing stopped, and only the one in hand was still to be put back.
    public bool WasOver { get; init; }
}

/// <summary>Puts the accounts and the folders of removed ones into the Recycle Bin, one after another. Each step is noted down before it is done, so that after a cut the next
/// start can put back the one in hand and say what went. It never goes on by itself.</summary>
public sealed class EraseWork
{
    private sealed record Link(string From, string To);
    /// Account is null for the folder of a removed one, and Folder for an account without a folder of ours. The list doesn't save the last three with the account.
    private sealed record Hand(Account? Account, string? MoreTags, string? Initials, string? Colour, int At, string? Folder, string? Aside, IReadOnlyList<Link> Links);
    private sealed record Note(int Accounts, int GoneAccounts, int Folders, int GoneFolders, Hand? InHand)
    {
        /// Nothing goes any more, and only the one in hand is still to be put back.
        public bool IsOver { get; init; }
    }

    private readonly AccountStore store;
    private readonly Action<string> recycle;
    private readonly Func<Erase.Asks> asks;
    private readonly BinWatch watch;
    private Note note;

    public EraseWork(AccountStore store, int accounts, int folders) : this(store, accounts, folders, RecycleBin.PutWhole, Erase.Asks.Windows) { }

    internal EraseWork(AccountStore store, int accounts, int folders, Action<string> recycle, Func<Erase.Asks> asks)
    {
        (this.store, this.recycle, this.asks, note) = (store, recycle, asks, new(accounts, 0, folders, 0, null));
        watch = new(asks().Room);
        Erase.KeepList(store);
        Write();
    }

    private static string FileIn(string root) => Path.Combine(root, Erase.Backups, "erasing.json");

    /// Then nothing else may open an account or start a command for it.
    internal static bool IsUnderWay(string root)
    {
        try { return Files.ReadIfThere(FileIn(root)) is { } text && JsonSerializer.Deserialize<Note>(text) is not { IsOver: true }; }
        // Nobody knows then.
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return true; }
    }

    /// Why nothing can be erased while there is still a note, which a new one would replace.
    internal static string? WhyNot(string root) => File.Exists(FileIn(root)) ? "What couldn’t be erased last time isn’t back in its place yet. Quit OmniGraft and open it again, then try once more." : null;

    public int GoneAccounts => note.GoneAccounts;
    public int GoneFolders => note.GoneFolders;
    /// What is in the bins now, which has to be there still when the rest goes.
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Seen => watch.Seen;

    /// Takes one account off the list and puts its folder into the bin. When that fails, it is in the list again. Nothing is deleted for good.
    public void One(Account account)
    {
        var all = store.Saved();
        string? Why() => Erase.InUse(store, account, all, asks());
        // It can have been opened since the question.
        if (Why() is { } why) throw new GraftException(why);
        var folder = store.OwnFolderOf(account) is { } own && Directory.Exists(own) ? own : null;
        if (folder is not null) watch.Before(folder, SizeOf(folder));
        var its = all.FirstOrDefault(a => a.Provider == account.Provider && a.Created == account.Created && a.DataDir == account.DataDir) ?? account;
        InHand(new(its, its.MoreTags, its.Initials, its.Colour, all.ToList().IndexOf(its), folder, null, []), () =>
        {
            store.Unlist(account);
            // Measuring took a while, and it can have been opened meanwhile.
            if (folder is not null) Recycle(folder, Why);
        });
        Write(note with { InHand = null, GoneAccounts = note.GoneAccounts + 1 });
        if (folder is not null) watch.After(folder);
    }

    /// A folder that was left from a removed account.
    public void Left(string folder)
    {
        if (Erase.Works(folder, asks()) is { } why) throw new GraftException(why);
        watch.Before(folder, SizeOf(folder));
        InHand(new(null, null, null, null, 0, folder, null, []), () => Recycle(folder, () => Erase.Works(folder, asks())));
        Write(note with { InHand = null, GoneFolders = note.GoneFolders + 1 });
        watch.After(folder);
    }

    private void InHand(Hand its, Action goes)
    {
        try
        {
            Write(note with { InHand = its });
            goes();
        }
        catch (GraftException e)
        {
            // The note stays then, and the next start tries again.
            if (!IsBack(its)) throw new GraftException($"{e.Message} It isn’t back in its place yet: quit OmniGraft and open it again, which puts it there.");
            Write(note with { InHand = null });
            throw;
        }
    }

    /// Whether the folder has its name and the account is in the list, which it is put into here.
    private bool IsBack(Hand its)
    {
        if (note.InHand?.Aside is { } aside && Directory.Exists(aside)) return false;
        try
        {
            if (its.Account is { } account && !store.IsListed(account)) store.PutBack(account, its.At);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or GraftException) { return false; }
    }

    private void Recycle(string folder, Func<string?> last) => store.RecycleLeft(folder, recycle, (aside, links) => Write(note with { InHand = note.InHand! with { Aside = aside, Links = [.. links.Select(l => new Link(l.Link, l.Target))] } }), last);

    private static long SizeOf(string folder)
    {
        try { return BinWatch.SizeOf(folder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException($"OmniGraft can’t tell how much is in the folder. {e.Message}"); }
    }

    private void Write(Note its) { note = its; Write(); }
    private void Write()
    {
        try { Files.WriteAtomic(FileIn(store.Root), JsonSerializer.Serialize(note)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException($"OmniGraft couldn’t note down what it does, so it stopped. {e.Message}"); }
    }

    /// Whoever asked for it was told by now, or the next start knows from another note. Without this, that start tells.
    public void Over()
    {
        if (note.InHand is null) { Forget(store); return; }
        try { Write(note with { IsOver = true }); } catch (GraftException) { }
    }

    public static void Forget(AccountStore store) { try { File.Delete(FileIn(store.Root)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }

    /// At a start. Puts back the account in hand unless it went, and erases nothing. Null when nothing was cut off.
    public static EraseCut? Mend(AccountStore store)
    {
        var file = FileIn(store.Root);
        Note? its;
        try
        {
            if (Files.ReadIfThere(file) is not { } text) return null;
            its = JsonSerializer.Deserialize<Note>(text) ?? throw new JsonException();
        }
        // Said once. Nobody could open an account as long as it is there.
        catch (JsonException) { Forget(store); return new(0, 0, 0, 0, "OmniGraft’s own note about it is damaged. Look whether all accounts are in the list."); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new(0, 0, 0, 0, "OmniGraft’s own note about it can’t be opened now."); }
        string? problem = null;
        if (its.InHand is { } hand)
            try
            {
                var isBack = hand.Folder is null;
                if (hand.Aside is { } aside && hand.Folder is { } folder && Directory.Exists(aside))
                {
                    var free = folder;
                    // Something made one there meanwhile, which isn't the one with the sign-in.
                    for (var n = 2; Path.Exists(free); n++) free = $"{folder}-{n}";
                    if (free != folder)
                    {
                        string? Moved(string? place) => place is not null && Files.IsInside(place, folder) ? Path.Combine(free, Path.GetRelativePath(folder, place)) : place;
                        its = its with { InHand = hand = hand with { Folder = free, Account = hand.Account is { } old ? old with { DataDir = Moved(old.DataDir), HomeDir = Moved(old.HomeDir) } : null } };
                        Files.WriteAtomic(file, JsonSerializer.Serialize(its));
                    }
                    Files.Move(aside, free);
                }
                if (hand.Folder is { } place && Directory.Exists(place))
                {
                    isBack = true;
                    foreach (var link in hand.Links)
                        if (Path.Combine(place, Path.GetRelativePath(hand.Aside!, link.From)) is var from && !Path.Exists(from) && !Files.IsLink(from)) Files.CreateJunction(from, link.To);
                }
                var account = hand.Account is { } was ? was with { MoreTags = hand.MoreTags, Initials = hand.Initials, Colour = hand.Colour } : null;
                var isListed = account is not null && store.IsListed(account);
                if (isBack && account is not null && !isListed && hand.Folder is not null) store.PutBack(account, hand.At);
                else if (account is not null && !isListed) its = its with { GoneAccounts = its.GoneAccounts + 1 };
                else if (account is null && !isBack) its = its with { GoneFolders = its.GoneFolders + 1 };
                its = its with { InHand = null };
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or GraftException) { problem = "The account it was working on couldn’t be put back in the list yet. Quit OmniGraft and open it again to try once more."; }
        // The rest of it is said once.
        var wasOver = its.IsOver;
        if (problem is null) Forget(store);
        // The other accounts can be opened again.
        else if (!wasOver) try { Files.WriteAtomic(file, JsonSerializer.Serialize(its with { IsOver = true })); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return new(its.Accounts, its.GoneAccounts, its.Folders, its.GoneFolders, problem) { WasOver = wasOver };
    }
}
