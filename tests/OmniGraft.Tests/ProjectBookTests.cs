using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

[Collection("Language")]
public sealed class ProjectBookTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    private readonly AccountStore store;
    private readonly ProjectFolders ties;
    private readonly ProjectNotes notes;
    private readonly Account work, home;
    private static readonly DateTimeOffset Now = new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);

    public ProjectBookTests()
    {
        store = new(temp.Folder("store"));
        (ties, notes) = (new(store), new(store.Root));
        (work, home) = (store.Add(Provider.Claude, "work"), store.Add(Provider.Claude, "home"));
    }
    public void Dispose() => temp.Dispose();

    private static Chat Talk(Account account, string folder, int days = 0) => new(account, Guid.NewGuid().ToString(), "x.jsonl", "a talk", folder, Now.AddDays(-days));

    [Fact]
    public void Folders_of_conversations_ties_and_added_ones_are_one_list()
    {
        var book = new ProjectBook().With(@"C:\added", n => n with { Added = true }).With(@"C:\only named", n => n with { Name = "x" });
        var its = ProjectList.Of([Talk(work, @"C:\Shop\", 3), Talk(work, "c:/shop", 1), Talk(home, @"C:\shop\.claude\worktrees\one"), Talk(work, ""), Talk(work, @"C:\other") with { CopyOf = "y" }], [new(Provider.Claude, @"C:\tied", home, home.Name)], book);
        Assert.Equal([@"C:\added", @"C:\shop", @"C:\tied"], its.Select(p => p.Folder.ToLowerInvariant()).Order());
        var shop = its.Single(p => p.Count > 0);
        Assert.Equal([("home", 1), ("work", 2)], shop.Uses.Select(u => (u.Account.Name, u.Count)));
        Assert.Equal(Now, shop.Last);
        Assert.Equal(@"C:\", ProjectList.Clean(@"C:\"));
    }

    [Fact]
    public void A_moved_folder_takes_its_notes_ties_and_conversations_along()
    {
        var (old, there) = (temp.Folder("old"), temp.Folder("new"));
        ties.Tie(work, old);
        notes.Change(b => b.With(old, n => n with { Name = "Shop", Group = "Clients", Pinned = true }));
        Directory.Delete(old);
        var book = notes.Move(ties, old, there);
        var project = Assert.Single(ProjectList.Of([Talk(work, old), Talk(work, there)], ties.All(), book));
        Assert.True(ProjectList.IsSame(there, project.Folder));
        Assert.Equal(("Shop", "Clients", true, 2), (project.Note.Name, project.Note.Group, project.Note.Pinned, project.Count));
        Assert.Equal(work, Assert.Single(project.Tied).Account);
        // And once more, with both earlier places.
        var third = temp.Folder("third");
        book = notes.Move(ties, there, third);
        Assert.Equal(2, Assert.Single(book.Projects).Was.Count);
        Assert.Throws<GraftException>(() => notes.Move(ties, third, temp.At("nowhere")));
        Assert.Equal(third, Assert.Single(notes.Load().Projects).Folder, ignoreCase: true);
    }

    [Fact]
    public void A_file_that_cannot_be_read_is_never_written_over_and_what_a_newer_version_saves_stays()
    {
        var file = temp.File("""{ "Projects": [], "Later": { "a": 1 } }""", "store", ProjectNotes.FileName);
        notes.Change(b => b with { Editor = @"C:\code.exe" });
        Assert.Contains("Later", File.ReadAllText(file));
        foreach (var bad in new[] { "{", """{ "Projects": null }""", """{ "Projects": [{ "Folder": "" }] }""" })
        {
            File.WriteAllText(file, bad);
            Assert.Throws<GraftException>(() => notes.Change(b => b with { Editor = null }));
            Assert.Equal(bad, File.ReadAllText(file));
        }
    }

    [Fact]
    public void Editors_are_found_where_they_install_themselves_and_get_the_folder_as_it_is()
    {
        temp.File("", "local", "Programs", "Microsoft VS Code", "Code.exe");
        temp.File("", "programs", "Microsoft VS Code", "Code.exe");
        temp.File("", "programs", "JetBrains", "Rider 2025.1", "bin", "rider64.exe");
        temp.File("", "programs", "JetBrains", "Rider 2026.2", "bin", "rider64.exe");
        temp.File("", "programs", "Microsoft Visual Studio", "2022", "Community", "Common7", "IDE", "devenv.exe");
        var its = Editors.Find(temp.At("local"), temp.At("programs"));
        Assert.Equal(["Visual Studio Code", "Visual Studio", "Rider"], its.Select(e => e.Name));
        Assert.Contains("local", its[0].File);
        Assert.Contains("2026.2", its[2].File);
        Assert.Empty(Editors.Find(temp.At("no"), temp.At("nowhere")));

        var folder = temp.Folder("a & b");
        var plan = Editors.Plan(its[0].File, folder);
        Assert.Equal((false, folder), (plan.UseShellExecute, Assert.Single(plan.ArgumentList)));
        Assert.Throws<GraftException>(() => Editors.Plan(temp.File("", "run.cmd"), folder));
        Assert.Throws<GraftException>(() => Editors.Plan(its[0].File, temp.At("gone")));
        Assert.Equal(("Cursor", "mine"), (Editors.Named(@"C:\x\cursor.exe").Name, Editors.Named(@"C:\x\mine.exe").Name));
    }
}
