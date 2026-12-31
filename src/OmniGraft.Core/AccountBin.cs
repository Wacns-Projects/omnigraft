using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>The Recycle Bin can't take it, but it can still be deleted for good. Nothing was changed.</summary>
public sealed class BinRefusedException(string message) : GraftException(message);

/// <summary>An account that was removed with its files, and can come back with them. IsOut when somebody took them out of the bin again.</summary>
public sealed record BinnedAccount(Account Account, DateTimeOffset At, bool IsOut);

/// <summary>Removes an account together with its files, which go into the Recycle Bin whole or not at all, and brings it back from there.
/// What it was called and where it stood is in removed.json, as the bin knows only the folder.</summary>
public sealed class AccountBin
{
    public const string FileName = "removed.json";

    private sealed record Link(string From, string To);
    /// The list doesn't save the three after the account with it, nor the picture. Aside is the name that the folder has in the bin.
    private sealed record Note(Account Account, string? MoreTags, string? Initials, string? Colour, int At, string Folder, string? Aside, IReadOnlyList<Link> Links, DateTimeOffset When)
    {
        public string? Picture { get; init; }
        /// Until then the folder can still be where it was.
        public bool Went { get; init; }
        /// Where the data was before the folder got a free name.
        public string? Was { get; init; }
    }

    /// <summary>What Windows does. Find hands back where the bin keeps what was at a path.</summary>
    internal sealed record Door(Action<string> Put, Func<string, string?> Find, Action<string, string> TakeOut, Func<Erase.Asks> Asks)
    {
        public static readonly Door Windows = new(RecycleBin.PutWhole, RecycleBin.Find, RecycleBin.TakeOut, Erase.Asks.Windows);
    }

    private static readonly Lock gate = new();
    private readonly AccountStore store;
    private readonly Door door;

    public AccountBin(AccountStore store) : this(store, Door.Windows) { }
    internal AccountBin(AccountStore store, Door door) => (this.store, this.door) = (store, door);

    /// Takes the account off the list and puts its folder into the bin. Whatever goes wrong, it is in the list again.
    public Account Put(Account shown)
    {
        lock (gate)
        {
            var (account, all, asks) = (store.Now(shown), store.Saved(), door.Asks());
            if (account.IsDefault || account.LimitsOnly) throw new GraftException(Account.OnlyRead);
            if (account.IsPersonsFolder) throw new GraftException(Account.FolderStays);
            if (store.OwnFolderOf(account) is not { } folder) throw new GraftException(Phrase.Of($"{account.HomeDir} isn't a folder OmniGraft made for this account alone, so nothing was deleted."));
            if (!Directory.Exists(folder)) return store.Remove(account, deleteData: false);
            if (EraseWork.IsUnderWay(store.Root)) throw new GraftException(Phrase.Of("OmniGraft is erasing its data, so nothing was changed. If it isn't, open OmniGraft once and try again."));
            string? InUse() => Erase.InUse(store, account, all, door.Asks());
            if (InUse() is { } busy) throw new GraftException($"{busy} {Phrase.Of("Nothing was deleted.")}");
            if ((store.WhyNotRecycled(folder, account) ?? asks.Bin(folder) ?? NoRoom(folder, asks)) is { } why) throw new BinRefusedException(why);

            var whose = AccountStore.WhoseLimits(account);
            // Claude Code would go on calling us for an account that isn't here any more.
            HookFile.Leave(store, account);
            var note = new Note(account, account.MoreTags, account.Initials, account.Colour, all.ToList().IndexOf(account), folder, null, [], DateTimeOffset.UtcNow) { Picture = account.Picture };
            var wasAsked = false;
            var (setup, had) = (new SetupShare(store.Root), ((Account? From, SetupParts Parts)?)null);
            // Before anything is done, so that after a cut the account can still come back.
            Keep(note);
            try
            {
                // Its own setup is in our folder while it uses another one's, and has to go along.
                had = setup.Of(account, store.All());
                if (had is not null) setup.Stop(account);
                store.Unlist(account);
                store.RecycleLeft(folder, f => { wasAsked = true; door.Put(f); }, (aside, links) => Keep(note = note with { Aside = aside, Links = [.. links.Select(l => new Link(l.Link, l.Target))] }), InUse);
            }
            catch (GraftException e)
            {
                // It is in the list of removed ones then, and can be brought back from there.
                if (note.Aside is { } aside && Directory.Exists(aside)) throw;
                if (!store.IsListed(account)) store.PutBack(account, note.At);
                Drop(note);
                if (had is { From: { } from } its) try { setup.Follow(account, from, its.Parts, store.All()); } catch (GraftException) { }
                if (wasAsked) throw new BinRefusedException(e.Message);
                throw;
            }
            Keep(note with { Went = true });
            store.ForgetRecords(account, whose);
            return account;
        }
    }

    private static string? NoRoom(string folder, Erase.Asks asks)
    {
        try { return new BinWatch(asks.Room).WhyNoRoom([(folder, BinWatch.SizeOf(folder))]); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return $"{Phrase.Of("OmniGraft can’t tell how much is in the folder.")} {e.Message}"; }
    }

    /// Those whose files are still there, the last removed first.
    public IReadOnlyList<BinnedAccount> All()
    {
        lock (gate) return [.. Notes().Select(n => (Note: n, Place: PlaceOf(n))).Where(n => n.Place is not null).OrderByDescending(n => n.Note.When).Select(n => new BinnedAccount(Whole(n.Note), n.Note.When, !n.Place!.Value.IsInBin))];
    }

    private static Account Whole(Note note) => note.Account with { MoreTags = note.MoreTags, Initials = note.Initials, Colour = note.Colour, Picture = note.Picture };

    /// Where its files are now. Null when they are gone, or when nobody can tell.
    private (string Path, bool IsInBin)? PlaceOf(Note note)
    {
        try
        {
            // Put back in Explorer it has the name from the bin.
            if (note.Aside is { } aside && Directory.Exists(aside) && !Files.IsLink(aside)) return (aside, false);
            // Cut off before it went, or before the account was in the list again. A folder of another account isn't ours.
            if (!note.Went && Directory.Exists(note.Folder) && store.LeftFolders().Any(f => Files.Same(f, note.Folder))) return (note.Folder, false);
            return note.Aside is { } name && door.Find(name) is { } content ? (content, true) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or GraftException) { return null; }
    }

    /// Puts the folder back where it was, or beside it when there is another one by now, and the account into the list. Its name can have a number then.
    public Account BringBack(BinnedAccount its)
    {
        lock (gate)
        {
            if (EraseWork.IsUnderWay(store.Root)) throw new GraftException(Phrase.Of("OmniGraft is erasing its data, so nothing was changed. If it isn't, open OmniGraft once and try again."));
            if (Notes().FirstOrDefault(n => n.When == its.At && n.Account.Created == its.Account.Created && n.Account.Provider == its.Account.Provider) is not { } note || PlaceOf(note) is not var (from, _))
                throw new GraftException(Phrase.Of($"The files of “{its.Account.Name}” aren’t in the Recycle Bin any more, so it can’t come back."));
            try
            {
                var free = note.Folder;
                if (!Files.Same(from, free)) for (var n = 2; Path.Exists(free); n++) free = $"{note.Folder}-{n}";
                string Moved(string place) => Files.IsInside(place, note.Folder) ? Path.Combine(free, Path.GetRelativePath(note.Folder, place)) : place;
                if (!Files.Same(free, note.Folder))
                    note = note with { Account = note.Account with { DataDir = Moved(note.Account.DataDir!), HomeDir = Moved(note.Account.HomeDir!) }, Was = note.Was ?? note.Account.DataDir, Folder = free };
                // The folder can be back and the account not, when it ends here.
                Keep(note = note with { Went = false });
                if (!Files.Same(from, free))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(free)!);
                    if (Files.Same(from, note.Aside ?? "")) Files.Move(from, free); else door.TakeOut(from, free);
                }
                foreach (var link in note.Links)
                    if (Path.Combine(free, Path.GetRelativePath(note.Aside!, link.From)) is var place && !Path.Exists(place) && !Files.IsLink(place)) Files.CreateJunction(place, link.To);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException($"{Phrase.Of($"“{its.Account.Name}” couldn’t be brought back.")} {e.Message}"); }
            var back = store.PutBack(Whole(note), note.At, note.Was);
            Drop(note);
            return back;
        }
    }

    /// Those that left with their files, whether these are still there or not.
    internal IReadOnlyList<Account> Noted() { lock (gate) return [.. Notes().Select(n => n.Account)]; }

    private string Place => Path.Combine(store.Root, FileName);

    /// The names that folders have in the bin, so that no other one gets the same.
    internal static bool HasName(AccountStore store, string folder) => new AccountBin(store).Notes().Any(n => n.Aside is { } aside && Files.Same(aside, folder));

    /// The file can be changed by hand, so only a folder that OmniGraft would make for the account counts. One that is in the list again needs no note.
    private List<Note> Notes()
    {
        try
        {
            if (Files.ReadIfThere(Place) is not { } text || JsonSerializer.Deserialize<List<Note?>>(text) is not { } all) return [];
            return [.. all.OfType<Note>().Where(n => n.Links is not null && AccountStore.IsUsable(n.Account) && store.OwnFolderOf(n.Account) is { } folder && Files.Same(folder, n.Folder)
                && (n.Aside is null || n.Aside.StartsWith(n.Folder, StringComparison.OrdinalIgnoreCase) || n.Was is not null) && !store.IsListed(n.Account))];
        }
        // It only helps to bring an account back. The files stay in the bin.
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or NotSupportedException) { return []; }
    }

    private static bool IsOne(Note a, Note b) => a.When == b.When && a.Account.Created == b.Account.Created && a.Account.Provider == b.Account.Provider;

    private void Keep(Note note) => Save([.. Notes().Where(n => !IsOne(n, note) && !IsGone(n)), note]);
    private void Drop(Note note)
    {
        try { Save([.. Notes().Where(n => !IsOne(n, note))]); }
        // The account is in the list, so that it is passed over.
        catch (GraftException) { }
    }

    /// Only when the bin says so for certain.
    private bool IsGone(Note note)
    {
        if (!note.Went || note.Aside is not { } aside || Directory.Exists(aside)) return false;
        try { return door.Find(aside) is null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private void Save(IReadOnlyList<Note> all)
    {
        try { Files.WriteAtomic(Place, JsonSerializer.Serialize(all)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException($"{Phrase.Of("OmniGraft couldn’t note down what it does, so it stopped.")} {e.Message}"); }
    }
}
