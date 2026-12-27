using System.Text.Json.Nodes;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// <summary>What an erase that ended must not leave behind, and who waits for whom while accounts are opened, removed and erased.</summary>
public sealed partial class BackupTests
{
    private string NoteFile => Path.Combine(store.Root, "backups", "erasing.json");

    /// Such as a scanner, or a command that looks whether OmniGraft erases.
    [Fact]
    public void A_note_that_another_program_reads_holds_no_account_back()
    {
        Fill();
        var work = Work();
        using (File.Open(NoteFile, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            work.Over();
            store.RefuseToOpen(The("team"));
        }
        store.RefuseToOpen(The("team"));
        Assert.False(File.Exists(NoteFile));
        Assert.Empty(Erase.Look(store, Ask()).Blocks);
        // A new erase counts again.
        work = Work();
        Assert.Throws<GraftException>(() => store.RefuseToOpen(The("team")));
        work.Over();
    }

    [Fact]
    public void A_note_that_a_start_cannot_open_holds_no_account_back()
    {
        Fill();
        Work();
        using (File.Open(NoteFile, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Contains("can’t be opened now", EraseWork.Mend(store)!.Problem);
            store.RefuseToOpen(The("team"));
        }
        // Nobody knows yet what is in it, so it stays for the next start.
        store.RefuseToOpen(The("team"));
        Assert.True(File.Exists(NoteFile));
        Assert.NotEmpty(Erase.Look(store, Ask()).Blocks);
    }

    /// Both must have a name of their own, or no command reaches the second one and no backup can be made.
    [Fact]
    public void An_account_that_is_put_back_beside_a_new_one_of_its_name_gets_another()
    {
        Fill();
        var its = The("work");
        FileStream? held = null;
        var work = Work(bin: f => { held = new(Path.Combine(f, "home", "a.txt"), FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete); throw new GraftException("no"); });
        Assert.Throws<GraftException>(() => work.One(its));
        work.Over();
        held!.Dispose();
        var added = store.Add(Provider.Claude, "work");
        var cut = EraseWork.Mend(store)!;
        Assert.Equal((null, "work-2"), (cut.Problem, cut.Renamed!.Name));
        Assert.Equal(added.Created, The("work").Created);
        Assert.Equal(its.Created, The("work-2").Created);
        Assert.True(File.Exists(Path.Combine(The("work-2").HomeDir!, "a.txt")));
        BackupFile.Save(temp.At("a.omnigraft-backup"), With(store.ForBackup()));
    }

    /// They are found by the folder of the account, which is another one then.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Project_folders_and_short_commands_follow_an_account_to_its_free_folder(bool wasCutOff)
    {
        Fill();
        var (its, project) = (The("work"), temp.Folder("project"));
        new ProjectFolders(store).Tie(its, project);
        File.WriteAllText(Path.Combine(store.Root, "short-commands.json"), new JsonObject { ["Commands"] = new JsonArray(new JsonObject
            { ["App"] = "claude", ["Account"] = its.DataDir, ["Created"] = its.Created, ["Word"] = "claude-work", ["File"] = "1-2" }) }.ToJsonString());
        FileStream? held = null;
        var work = Work(bin: f => { held = new(Path.Combine(f, "home", "a.txt"), FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete); throw new GraftException("no"); });
        Assert.Throws<GraftException>(() => work.One(its));
        work.Over();
        store.Add(Provider.Claude, "work");
        // The start gets as far as the free name, and no further while the folder is held.
        if (wasCutOff) Assert.NotNull(EraseWork.Mend(store)!.Problem);
        held!.Dispose();
        Assert.Null(EraseWork.Mend(store)!.Problem);
        var back = The("work-2");
        Assert.Equal(("work-2", back.DataDir), (new ProjectFolders(store).At(Provider.Claude, project)!.Account?.Name, new ProjectFolders(store).At(Provider.Claude, project)!.Account?.DataDir));
        Assert.Equal(("claude-work", "work-2"), (Assert.Single(new ShortCommands(store).All()).Word, new ShortCommands(store).All()[0].Account?.Name));
    }

    /// Its folder went, and the one that has its name by now is of somebody else.
    [Fact]
    public void An_account_that_went_is_not_listed_on_the_folder_of_a_new_one()
    {
        Fill();
        var its = The("work");
        var work = Work(bin: f => { Bin(f); // Nothing here catches it, as when the power goes.
            throw new OutOfMemoryException(); });
        Assert.Throws<OutOfMemoryException>(() => work.One(its));
        var added = store.Add(Provider.Claude, "work");
        EraseWork.Mend(store);
        Assert.Equal(added.Created, Assert.Single(store.Saved(), a => a.Provider == Provider.Claude).Created);
    }

    [Fact]
    public void What_an_earlier_start_had_moved_goes_back_when_an_account_was_added_since()
    {
        temp.File("mine", "own", Erase.Aside, "settings.json");
        temp.File("1234", "own", Erase.Aside, "kept", $"claude-{Hex}", "a.txt");
        store.Add(Provider.Claude, "new");
        Assert.Contains("still accounts", Assert.Throws<GraftException>(() => Rest()).Message);
        Assert.Equal("mine", File.ReadAllText(temp.At("own", "settings.json")));
        Assert.True(File.Exists(temp.At("own", "kept", $"claude-{Hex}", "a.txt")));
        Assert.False(Directory.Exists(temp.At("own", Erase.Aside)));
    }

    /// Deleting the files of a removed account can take minutes, and the list is held for as long.
    [Fact]
    public async Task Another_account_opens_while_one_is_deleted()
    {
        Fill();
        using var ends = new ManualResetEventSlim();
        using var began = new ManualResetEventSlim();
        var removing = Task.Run(() => store.Alone(() => { began.Set(); return ends.Wait(TimeSpan.FromSeconds(30)); }));
        began.Wait();
        try { await Task.Run(() => Launcher.Prepare(The("team"), store)).WaitAsync(TimeSpan.FromSeconds(8)); }
        finally { ends.Set(); await removing; }
    }

    /// Or its folder would be made anew under the hands of whoever moves it away.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_account_that_is_just_being_opened_keeps_its_folder_until_then(bool isErase)
    {
        Fill();
        var (its, isThere) = (The("work"), false);
        using var began = new ManualResetEventSlim();
        var opening = Task.Run(() => store.Opening(its, () => { began.Set(); Thread.Sleep(1000); isThere = Directory.Exists(its.HomeDir); }));
        began.Wait();
        if (isErase) EraseOne(its); else store.Remove(Provider.Claude, "work", deleteData: true);
        await opening;
        Assert.True(isThere);
        Assert.False(Directory.Exists(FolderOf(its)));
        Assert.Throws<GraftException>(() => Launcher.Prepare(its, store));
        Assert.False(Directory.Exists(FolderOf(its)));
    }
}
