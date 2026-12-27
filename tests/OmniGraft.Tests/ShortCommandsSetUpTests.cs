using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// What the installer does about the word omnigraft, over installing, updating and uninstalling.
public sealed class ShortCommandsSetUpTests : IDisposable
{
    private const string Own = @"%USERPROFILE%\bin;C:\Some Tools\";
    private readonly ScratchFolder temp = new();
    private readonly MadeUpPath path = new() { Value = (Own, true) };
    private readonly AccountStore store;
    private readonly ShortCommands shorts;
    private readonly string program;

    public ShortCommandsSetUpTests()
    {
        store = new(temp.At("store")) { UserPath = path };
        shorts = new(store);
        program = temp.File("the program", "app", "omnigraft.exe");
    }
    public void Dispose() => temp.Dispose();

    private string Word => Path.Combine(shorts.Folder, "omnigraft.exe");
    private void IsKnown() => Assert.Equal((Own + ";" + shorts.Folder, true, true), (path.Value!.Value.Text, File.Exists(Word), shorts.LookAtItself().IsFound));
    private void IsUnknown() => Assert.Equal((Own, false, false), (path.Value!.Value.Text, File.Exists(Word), shorts.LookAtItself().IsFound));

    [Fact]
    public void A_fresh_installation_makes_it_known_and_uninstalling_leaves_nothing()
    {
        Assert.True(shorts.SetUp(program));
        IsKnown();
        Assert.False(store.HasLostList);
        shorts.RemoveAll(program);
        IsUnknown();
        Assert.True(shorts.SetUp(program));
        IsKnown();
    }

    /// It comes before the first start, where the setup guide is shown to whoever hasn't used OmniGraft yet.
    [Fact]
    public void AFreshInstallationStillCountsAsUnused()
    {
        Assert.True(Erase.IsUnused(store.Root));
        shorts.SetUp(program);
        Assert.True(Erase.IsUnused(store.Root));
        shorts.TakeNews();
        Assert.True(Erase.IsUnused(store.Root));
        var other = temp.File("x", "store", "short-commands", "claude-work.exe");
        Assert.False(Erase.IsUnused(store.Root));
        File.Delete(other);
        var list = Path.Combine(store.Root, "short-commands.json");
        var its = File.ReadAllText(list);
        File.WriteAllText(list, "{ broken");
        Assert.False(Erase.IsUnused(store.Root));
        File.WriteAllText(list, its.Replace("\"App\": \"\"", "\"App\": \"claude\""));
        Assert.False(Erase.IsUnused(store.Root));
        File.WriteAllText(list, its);
        Assert.True(Erase.IsUnused(store.Root));
        // A choice of the person.
        shorts.RemoveItself();
        Assert.False(Erase.IsUnused(store.Root));
    }

    [Fact]
    public void It_is_said_once()
    {
        Assert.False(shorts.TakeNews());
        shorts.SetUp(program);
        Assert.True(shorts.TakeNews());
        Assert.False(shorts.TakeNews());
        // Who took it away before the first start needs to hear nothing.
        shorts.RemoveAll(program);
        shorts.SetUp(program);
        shorts.RemoveItself();
        Assert.False(shorts.TakeNews());
    }

    [Fact]
    public void Who_took_it_away_keeps_it_so_until_they_want_it_again()
    {
        shorts.SetUp(program);
        Assert.True(shorts.RemoveItself());
        IsUnknown();
        shorts.Refresh(temp.File("newer", "app2", "omnigraft.exe"));
        IsUnknown();
        Assert.False(shorts.SetUp(program));
        shorts.RemoveAll(program);
        Assert.False(shorts.SetUp(program));
        IsUnknown();
        shorts.SetItself(program);
        shorts.AddToPath();
        shorts.RemoveAll(program);
        Assert.True(shorts.SetUp(program));
        IsKnown();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Who_took_the_folder_out_of_the_PATH_by_hand_keeps_it_so(bool uninstalls)
    {
        shorts.SetUp(program);
        path.Value = (Own, true);
        if (uninstalls) shorts.RemoveAll(program); else shorts.Refresh(program);
        Assert.False(shorts.SetUp(program));
        Assert.Equal((Own, true), path.Value);
    }

    [Fact]
    public void Words_that_the_person_kept_out_of_the_PATH_stay_out()
    {
        shorts.Set(store.Add(Provider.Claude, "work"), "claude-work", program);
        Assert.False(shorts.SetUp(program));
        Assert.Equal((0, false), (path.Writes, File.Exists(Word)));
        shorts.RemoveAll(program);
        Assert.False(shorts.SetUp(program));
        Assert.Equal(0, path.Writes);
    }

    [Fact]
    public void Running_the_installer_again_changes_nothing()
    {
        shorts.SetUp(program);
        shorts.TakeNews();
        Assert.False(shorts.SetUp(program));
        Assert.Equal((1, false), (path.Writes, shorts.TakeNews()));
        IsKnown();
    }

    [Fact]
    public void Another_omnigraft_and_a_copy_with_a_folder_of_its_own_are_left_alone()
    {
        path.Machine = temp.Folder("tools");
        temp.File("", "tools", "omnigraft.exe");
        Assert.False(shorts.SetUp(program));
        var apart = new ShortCommands(new AccountStore(temp.At("apart")));
        Assert.False(apart.SetUp(program));
        Assert.Equal((0, false, false), (path.Writes, Directory.Exists(shorts.Folder), Directory.Exists(apart.Folder)));
    }

    [Fact]
    public void When_the_PATH_cannot_be_changed_nothing_is_left_and_the_next_installation_tries_again()
    {
        path.Fails = true;
        Assert.Throws<GraftException>(() => shorts.SetUp(program));
        Assert.False(File.Exists(Word) || shorts.TakeNews());
        path.Fails = false;
        Assert.True(shorts.SetUp(program));
        IsKnown();
    }

    [Fact]
    public void Who_took_it_away_keeps_it_so_also_with_another_word_in_the_PATH()
    {
        shorts.SetUp(program);
        shorts.Set(store.Add(Provider.Claude, "work"), "claude-work", program);
        shorts.RemoveItself();
        Assert.True(PathText.Has(path.Searched, shorts.Folder));
        shorts.RemoveAll(program);
        Assert.Equal(Own, path.Value!.Value.Text);
        Assert.False(shorts.SetUp(program));
        IsUnknown();
    }

    /// Installed without a folder of its own and uninstalled with one: what the installer put into the usual one goes too.
    [Fact]
    public void Uninstalling_takes_what_was_made_from_this_very_program()
    {
        shorts.SetUp(program);
        shorts.RemoveMadeFrom(program);
        IsUnknown();
        // Also the program that the list doesn't name, as its file is the same one.
        shorts.SetUp(program);
        shorts.Refresh(program);
        var moved = Path.Combine(temp.Folder("app3"), "omnigraft.exe");
        File.Move(program, moved);
        shorts.RemoveMadeFrom(moved);
        IsUnknown();
    }

    [Fact]
    public void Uninstalling_a_copy_leaves_the_words_of_the_installed_one()
    {
        shorts.SetUp(program);
        string List() => File.ReadAllText(Path.Combine(store.Root, "short-commands.json"));
        var (list, writes) = (List(), path.Writes);
        shorts.RemoveMadeFrom(temp.File("a copy", "app2", "omnigraft.exe"));
        IsKnown();
        Assert.Equal((list, writes), (List(), path.Writes));
        // Nor does it make a folder where there is none, or touch a list that can't be read.
        var none = new ShortCommands(new AccountStore(temp.At("nobody")) { UserPath = path });
        none.RemoveMadeFrom(program);
        Assert.False(Directory.Exists(temp.At("nobody")));
        File.WriteAllText(Path.Combine(store.Root, "short-commands.json"), "{");
        shorts.RemoveMadeFrom(program);
        Assert.True(File.Exists(Word));
        Assert.Equal(writes, path.Writes);
    }

    [Fact]
    public void A_refusal_stays_when_a_copy_is_uninstalled()
    {
        shorts.SetUp(program);
        shorts.Set(store.Add(Provider.Claude, "work"), "claude-work", program);
        shorts.RemoveItself();
        shorts.RemoveMadeFrom(program);
        Assert.Equal(Own, path.Value!.Value.Text);
        Assert.False(shorts.SetUp(program));
    }
}
