using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

[Collection("Language")]
public sealed class ShortcutsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("omnigraft-links-").FullName;
    private string Launcher => Path.Combine(_folder, "Omni Graft", "OmniGraft.exe");
    private static readonly Account Work = new() { Provider = Provider.ChatGpt, Name = "work", DataDir = @"C:\d", HomeDir = @"C:\h" };

    public void Dispose() => Directory.Delete(_folder, true);

    [Fact]
    public void Opens_the_account_through_the_launcher()
    {
        var path = Shortcuts.Create(Work, Launcher, _folder);
        Assert.Equal(Path.Combine(_folder, "ChatGPT (work).lnk"), path);
        var link = Shortcuts.Read(path);
        Assert.Equal(Launcher, link.Target, ignoreCase: true);
        Assert.Equal("--open chatgpt work", link.Arguments);
        Assert.NotEmpty(link.Icon);
    }

    [Fact]
    public void What_the_file_says_of_itself_has_no_hidden_marks()
    {
        Phrase.Book = PhraseBook.Made("he", true, t => t);
        try
        {
            var name = Work.Name;
            Assert.Contains('\u200E', Phrase.Of($"Opens it as {name}"));
            Assert.Contains("Opens ChatGPT as work", System.Text.Encoding.Unicode.GetString(File.ReadAllBytes(Shortcuts.Create(Work, Launcher, _folder))) + System.Text.Encoding.Unicode.GetString(File.ReadAllBytes(Shortcuts.Create(Work, Launcher, _folder))[1..]), StringComparison.Ordinal);
        }
        finally { Phrase.Book = null; }
    }

    [Fact]
    public void Making_it_again_reuses_the_same_shortcut()
    {
        Assert.Equal(Shortcuts.Create(Work, Launcher, _folder), Shortcuts.Create(Work, Launcher, _folder));
        Assert.Single(Directory.GetFiles(_folder, "*.lnk"));
    }

    [Fact]
    public void An_update_cannot_change_the_shortcuts_of_accounts_and_they_are_as_before_afterwards()
    {
        var below = Directory.CreateDirectory(Path.Combine(_folder, "OmniGraft accounts")).FullName;
        var (its, deep) = (Shortcuts.Create(Work, Launcher, _folder), Shortcuts.Create(Work, Launcher, below));
        var other = Shortcuts.Create(Work, Path.Combine(_folder, "Other.exe"), _folder);
        var before = File.ReadAllBytes(its);
        bool IsShielded(string file) => File.GetAttributes(file).HasFlag(FileAttributes.ReadOnly);
        // A folder that isn't there does no harm.
        Shortcuts.Shield(Launcher, [(_folder, false), (Path.Combine(_folder, "none"), true)]);
        Assert.Equal((true, false, false), (IsShielded(its), IsShielded(deep), IsShielded(other)));
        Assert.Throws<UnauthorizedAccessException>(() => File.WriteAllText(its, "changed"));
        Shortcuts.Shield(Launcher, [(_folder, true)]);
        Assert.Equal((true, true, false), (IsShielded(its), IsShielded(deep), IsShielded(other)));
        Shortcuts.Unshield(Launcher, [(_folder, true)]);
        Assert.Equal((false, false, false), (IsShielded(its), IsShielded(deep), IsShielded(other)));
        Assert.Equal(before, File.ReadAllBytes(its));
    }

    [Fact]
    public void Shortcuts_follow_a_new_name()
    {
        var now = Work with { Name = "job" };
        var (first, own) = (Shortcuts.Create(Work, Launcher, _folder), Path.Combine(_folder, "My chat.lnk"));
        File.Copy(first, own);
        File.Copy(first, Path.Combine(_folder, "ChatGPT (work) 2.lnk"));
        var other = Shortcuts.Create(Work with { Name = "work2" }, Launcher, _folder);
        Shortcuts.Renamed(Work, now, Launcher, _folder, null, movesFile: true);
        Assert.Equal(["ChatGPT (job) 2.lnk", "ChatGPT (job).lnk", "ChatGPT (work2).lnk", "My chat.lnk"], Directory.GetFiles(_folder, "*.lnk").Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal("--open chatgpt job", Shortcuts.Read(own).Arguments);
        Assert.Equal("--open chatgpt work2", Shortcuts.Read(other).Arguments);
        // A pinned one keeps the name of its file.
        Shortcuts.Renamed(now, Work, Launcher, _folder, null, movesFile: false);
        Assert.Equal("--open chatgpt work", Shortcuts.Read(Path.Combine(_folder, "ChatGPT (job).lnk")).Arguments);
    }

    [Fact]
    public void A_shortcut_to_something_else_is_kept()
    {
        var other = Shortcuts.Create(Work, Path.Combine(_folder, "Other.exe"), _folder);
        var before = File.ReadAllBytes(other);
        Assert.Equal(Path.Combine(_folder, "ChatGPT (work) 2.lnk"), Shortcuts.Create(Work, Launcher, _folder));
        Assert.Equal(before, File.ReadAllBytes(other));
    }

    [Fact]
    public void A_file_that_is_not_a_shortcut_is_kept()
    {
        var file = Path.Combine(_folder, "ChatGPT (work).lnk");
        File.WriteAllText(file, "not a shortcut");
        Assert.NotEqual(file, Shortcuts.Create(Work, Launcher, _folder));
        Assert.Equal("not a shortcut", File.ReadAllText(file));
    }

    [Fact]
    public void A_missing_folder_is_explained() =>
        Assert.Throws<GraftException>(() => Shortcuts.Create(Work, Launcher, Path.Combine(_folder, "none")));

    [Fact]
    public void An_unknown_desktop_is_not_the_current_folder() =>
        Assert.Throws<GraftException>(() => Shortcuts.Create(Work, Launcher, ""));

    [Fact]
    public void A_store_app_does_not_lend_its_icon()
    {
        Assert.Equal(Launcher, Shortcuts.IconFor(null, Launcher));
        Assert.Equal(Launcher, Shortcuts.IconFor(new(@"C:\Program Files\WindowsApps\App_1\app\App.exe", "x!App"), Launcher));
        Assert.Equal(@"C:\Apps\App.exe", Shortcuts.IconFor(new(@"C:\Apps\App.exe", null), Launcher));
    }
}
