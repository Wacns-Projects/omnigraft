using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// <summary>What must not happen while accounts go, and what is put back when one can't.</summary>
public sealed partial class BackupTests
{
    private string FolderOf(Account account) => Path.GetDirectoryName(account.HomeDir!)!;

    [Fact]
    public void Nothing_is_opened_while_erasing_and_no_folder_is_made_again()
    {
        Fill();
        var (gone, stays) = (The("work"), The("team"));
        Launcher.Prepare(stays, store);
        var work = Work();
        work.One(gone);
        Assert.Contains("erasing", Assert.Throws<GraftException>(() => Launcher.Prepare(stays, store)).Message);
        Assert.Contains("open it again", Assert.Throws<GraftException>(() => Launcher.Prepare(gone, store)).Message);
        Assert.False(Directory.Exists(FolderOf(gone)));
        work.Over();
        Launcher.Prepare(stays, store);
        Assert.Contains("isn’t in the list", Assert.Throws<GraftException>(() => Launcher.Prepare(gone, store)).Message);
        Assert.False(Directory.Exists(FolderOf(gone)));
        Launcher.Prepare(Account.Default(Provider.Claude), store);
    }

    /// Looking at how large it is can take long.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_account_that_was_opened_while_it_was_measured_stays(bool isApp)
    {
        Fill();
        var isMeasured = false;
        BinState Measured(string path) { isMeasured = isMeasured || path.EndsWith("work"); return Room(path); }
        var asks = Ask(runs: _ => isApp && isMeasured, works: _ => !isApp && isMeasured ? "A command runs in it." : null, room: Measured);
        Assert.Contains(isApp ? "open" : "command", Assert.Throws<GraftException>(() => EraseOne(The("work"), asks)).Message);
        Assert.Empty(binned);
        Assert.Equal(["work", "team"], store.Saved().Select(a => a.Name));
        Assert.True(Directory.Exists(The("work").HomeDir));
    }

    /// A program opened a file after the folder got its other name, so neither the bin nor its own name takes it.
    [Fact]
    public void An_account_that_can_neither_go_nor_come_back_is_put_back_by_the_next_start()
    {
        Fill();
        var its = The("work");
        FileStream? held = null;
        // Shared with all, so Windows says that access is denied and not that it is in use.
        var work = Work(bin: f => { held = new(Path.Combine(f, "home", "a.txt"), FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete); throw new GraftException("no"); });
        var said = Assert.Throws<GraftException>(() => work.One(its)).Message;
        work.Over();
        Assert.Contains("open it again", said);
        // An empty folder under its name would stand in the way.
        Assert.Throws<GraftException>(() => Launcher.Prepare(its, store));
        Assert.False(Directory.Exists(FolderOf(its)));
        Launcher.Prepare(The("team"), store);
        Assert.Contains(Erase.Look(store, Ask()).Blocks, b => b.Why.Contains("open it again"));
        held!.Dispose();
        Assert.Null(EraseWork.Mend(store)!.Problem);
        Assert.Equal(("The big one", "Paid", "WB"), (The("work").Note, The("work").MoreTags, The("work").Initials));
        Assert.True(File.Exists(Path.Combine(The("work").HomeDir!, "a.txt")));
        Assert.Null(EraseWork.Mend(store));
        Assert.Empty(Erase.Look(store, Ask()).Blocks);
    }

    [Fact]
    public void An_account_that_cannot_be_listed_again_is_put_back_by_the_next_start()
    {
        Fill();
        var (its, list) = (The("work"), Path.Combine(store.Root, "accounts.json"));
        FileStream? held = null;
        var work = Work(bin: _ => { held = new(list, FileMode.Open, FileAccess.Read, FileShare.Read); throw new GraftException("no"); });
        Assert.Contains("open it again", Assert.Throws<GraftException>(() => work.One(its)).Message);
        work.Over();
        held!.Dispose();
        Assert.Null(EraseWork.Mend(store)!.Problem);
        Assert.Equal(["work", "team"], store.Saved().Select(a => a.Name));
        Assert.True(Directory.Exists(The("work").HomeDir));
    }

    /// Whatever started it anew there, its own folder is the one with the sign-in.
    [Fact]
    public void A_folder_that_was_made_meanwhile_stands_in_nobodys_way()
    {
        Fill();
        var its = The("work");
        File.WriteAllText(Path.Combine(its.HomeDir!, "mine.txt"), "x");
        var work = Work(bin: _ => { Directory.CreateDirectory(its.HomeDir!); throw new GraftException("no"); });
        Assert.Throws<GraftException>(() => work.One(its));
        work.Over();
        Assert.Null(EraseWork.Mend(store)!.Problem);
        Assert.True(File.Exists(Path.Combine(The("work").HomeDir!, "mine.txt")));
        Assert.True(Directory.Exists(The("work").DataDir));
    }

    /// Windows says that access is denied for a file that is only read in it.
    [Fact]
    public void A_file_that_is_open_for_a_moment_stops_nothing()
    {
        Fill();
        var held = new FileStream(Path.Combine(The("work").HomeDir!, "a.txt"), FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
        // A thread of its own, as one of the pool can come too late while other tests are busy.
        Thread ends = new(() => { Thread.Sleep(400); held.Dispose(); });
        ends.Start();
        EraseOne(The("work"));
        ends.Join();
        Assert.Equal(["team"], store.Saved().Select(a => a.Name));
    }

    [Fact]
    public void A_folder_with_a_longer_name_than_an_account_can_be_read_back()
    {
        var name = new string('a', 40);
        store.Add(Provider.Claude, name);
        store.Remove(Provider.Claude, name, deleteData: false);
        store.Add(Provider.Claude, name);
        Assert.EndsWith("a-2", FolderOf(The(name)));
        BackupFile.Save(temp.At("a.omnigraft-backup"), With(store.ForBackup()));
        Assert.EndsWith("a-2", BackupFile.Read(temp.At("a.omnigraft-backup")).Accounts!.Single(a => !a.IsDefault).Folder);
    }

    /// A start before this one had been cut off with some of it moved.
    [Fact]
    public void Files_that_an_earlier_start_had_moved_go_back_too_and_are_counted()
    {
        temp.File("[]", "own", "accounts.json");
        temp.File("mine", "own", Erase.Aside, "settings.json");
        temp.File("1234", "own", Erase.Aside, "kept", $"claude-{Hex}", "a.txt");
        temp.File("x", "own", Erase.Aside, "history", $"claude-{Hex}.jsonl");
        temp.File("y", "own", "history", $"chatgpt-{Hex}.jsonl");
        var look = Erase.Look(store, Ask());
        Assert.Equal(1, look.Conversations);
        Assert.True(look.Bytes > 5 * 4096);
        Assert.Throws<GraftException>(() => Rest(_ => throw new IOException("no")));
        Assert.Equal("mine", File.ReadAllText(temp.At("own", "settings.json")));
        Assert.True(File.Exists(temp.At("own", "kept", $"claude-{Hex}", "a.txt")));
        Assert.Equal(2, Directory.GetFiles(temp.At("own", "history")).Length);
        Assert.False(Directory.Exists(temp.At("own", Erase.Aside)));
        using (File.Open(temp.File("x", "own", Erase.Aside, "kept", "b.txt"), FileMode.Open, FileAccess.Read, FileShare.Read)) Assert.NotEmpty(Erase.Look(store, Ask()).Blocks);
    }

    /// The person can have led OmniGraft to a folder that isn't its alone.
    [Fact]
    public void Its_own_files_are_named_in_a_folder_that_the_person_chose()
    {
        foreach (var file in new[] { "projects.json", @"speech\ggml-large.bin", @"history\book.docx", "notes.txt" }) temp.File("x", ["own", .. file.Split('\\')]);
        Assert.Equal(["projects.json", @"speech\ggml-large.bin"], Erase.Look(store, Ask()).OwnNames.Order());
    }

    /// Without a list it would look as if it had been lost, and nothing could be erased again.
    [Fact]
    public void A_folder_that_stays_leaves_an_empty_list()
    {
        Fill();
        foreach (var account in store.Saved()) EraseOne(account);
        Files.CreateJunction(Path.Combine(store.Root, "profiles", "claude", "link"), temp.Folder("mine"));
        Assert.Equal(["profiles"], Rest());
        Assert.False(store.HasLostList);
        Assert.Empty(Erase.Look(store, Ask()).Blocks);
    }

    /// Such as those that turn the direction of writing. A backup is read without them, as it can come from anyone.
    [Fact]
    public void Characters_that_nobody_sees_are_no_change()
    {
        store.Add(Provider.Claude, "work");
        const string note = "a\u200E b", tag = "c\u200B";
        store.Describe(Provider.Claude, "work", "g\u200E", note, false, null, [tag]);
        var saved = BackupFile.Of(BackupFile.ToJson(With(store.ForBackup()))).Accounts!;
        Assert.Equal("a b", saved.Single(a => !a.IsDefault).Note);
        Assert.Equal(RestoreKind.Same, store.LookAtRestore(saved).Lines.Single(l => !l.IsDefault).Kind);
        store.Restore(saved);
        Assert.Equal((note, tag), (The("work").Note, The("work").MoreTags));
        // An undo brings back every character.
        var before = BackupFile.ToOwnJson(With(store.ForUndo()!));
        store.Describe(Provider.Claude, "work", null, "a b", false, null, []);
        store.Restore(BackupFile.Of(before, isOwn: true).Accounts!, isUndo: true);
        Assert.Equal((note, tag), (The("work").Note, The("work").MoreTags));
    }

    /// Such a fault would be seen only on the day the backup is needed.
    [Fact]
    public void What_could_not_be_read_again_is_not_saved_over_a_good_one()
    {
        Fill();
        var file = temp.At("a.omnigraft-backup");
        BackupFile.Save(file, With(store.ForBackup()));
        var good = File.ReadAllText(file);
        var odd = store.ForBackup().Select(a => a.IsDefault ? a : a with { Name = new string('x', 60) }).ToList();
        Assert.Contains("read again", Assert.Throws<GraftException>(() => BackupFile.Save(file, With(odd))).Message);
        Assert.Equal(good, File.ReadAllText(file));
    }
}
