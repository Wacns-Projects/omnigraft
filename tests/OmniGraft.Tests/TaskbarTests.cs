using System.Drawing;
using System.Runtime.InteropServices;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class TaskbarTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("og-taskbar").FullName;
    public void Dispose() => Directory.Delete(_root, true);

    private static readonly string Exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "notepad.exe");
    private Account Made(string name, string folder = "a") => new()
        { Provider = Provider.ChatGpt, Name = name, DataDir = Path.Combine(_root, folder), HomeDir = Path.Combine(_root, folder + "h") };

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowEx(int extra, string type, string name, int style, int x, int y, int w, int h, nint owner, nint menu, nint module, nint data);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint window);

    [Fact]
    public void EachAccountsWindowGetsItsOwnIdAndKeepsItAfterARename()
    {
        var window = CreateWindowEx(0, "STATIC", "test", 0, 0, 0, 10, 10, 0, 0, 0, 0);
        try
        {
            Taskbar.Dress(window, Made("work"), @"C:\og\OmniGraft.exe", _root);
            var id = Taskbar.Read(window, 5);
            Assert.StartsWith("OmniGraft.Account.chatgpt.", id);
            Assert.NotEqual(id, Taskbar.IdOf(Made("work", "b")));
            Assert.Equal("\"C:\\og\\OmniGraft.exe\" --open chatgpt work", Taskbar.Read(window, 2));
            Taskbar.Dress(window, Made("office"), @"C:\og\OmniGraft.exe", _root);
            Assert.Equal(id, Taskbar.Read(window, 5));
            Assert.Equal("ChatGPT (office)", Taskbar.Read(window, 4));
        }
        finally { DestroyWindow(window); }
    }

    [Fact]
    public void A_window_has_the_name_of_its_account_for_as_long_as_it_should()
    {
        var window = CreateWindowEx(0, "STATIC", "Plans", 0, 0, 0, 10, 10, 0, 0, 0, 0);
        try
        {
            WindowNames.Look(window, Made("work"), null);
            Assert.Equal("Plans", WindowNames.TitleOf(window));
            WindowNames.Turn(true);
            var icon = AccountIcon.Make(Made("work"), Exe, Path.Combine(_root, "icons"));
            WindowNames.Look(window, Made("work"), icon);
            WindowNames.Look(window, Made("work"), icon);
            Assert.Equal("Plans (work)", WindowNames.TitleOf(window));
            WindowNames.Look(window, Made("office"), null);
            Assert.Equal("Plans (office)", WindowNames.TitleOf(window));
            WindowNames.Look(window, Account.Default(Provider.ChatGpt), null);
            WindowNames.Turn(false);
            Assert.Equal("Plans", WindowNames.TitleOf(window));
        }
        finally { WindowNames.Turn(false); DestroyWindow(window); }
    }

    [Fact]
    public void A_window_is_given_its_id_once_more_only_when_asked()
    {
        var window = CreateWindowEx(0, "STATIC", "test", 0, 0, 0, 10, 10, 0, 0, 0, 0);
        try
        {
            var account = Made("work");
            Taskbar.Dress(window, account, @"C:\og\OmniGraft.exe", _root);
            var (id, icon) = (Taskbar.Read(window, 5), Taskbar.Read(window, 3));
            // What tells whether it was written again.
            Taskbar.Write(window, (3, "marked"));
            Taskbar.Dress(window, account, @"C:\og\OmniGraft.exe", _root);
            Assert.Equal("marked", Taskbar.Read(window, 3));
            Taskbar.Dress(window, account, @"C:\og\OmniGraft.exe", _root, again: true);
            Assert.Equal((id, icon), (Taskbar.Read(window, 5), Taskbar.Read(window, 3)));
            // Another one in between, or the button would keep the icon that the shortcut had during the update.
            var between = "";
            Taskbar.Dress(window, account, @"C:\og\OmniGraft.exe", _root, again: true, pause: () => between = Taskbar.Read(window, 5) ?? "");
            Assert.StartsWith("OmniGraft.Account.", between);
            Assert.NotEqual(id, between);
            Assert.Equal(id, Taskbar.Read(window, 5));
            // Had OmniGraft ended just then, the next look puts it right.
            Taskbar.Write(window, (5, between));
            Taskbar.Dress(window, account, @"C:\og\OmniGraft.exe", _root);
            Assert.Equal(id, Taskbar.Read(window, 5));
            // One that another tool named stays as it is.
            Taskbar.Write(window, (5, "Somebody.Else"), (3, "marked"));
            Taskbar.Dress(window, account, @"C:\og\OmniGraft.exe", _root, again: true);
            Assert.Equal(("Somebody.Else", "marked"), (Taskbar.Read(window, 5), Taskbar.Read(window, 3)));
        }
        finally { DestroyWindow(window); }
    }

    [Fact]
    public void A_name_that_Claude_Graft_left_behind_is_replaced_once_it_has_ended()
    {
        var window = CreateWindowEx(0, "STATIC", "test", 0, 0, 0, 10, 10, 0, 0, 0, 0);
        try
        {
            var account = Made("work");
            Taskbar.Write(window, (5, "ClaudeGraft.Profile.Claude-Work"), (3, "marked"));
            Taskbar.Dress(window, account, @"C:\og\OmniGraft.exe", _root, claudeGraftRuns: () => true);
            Assert.Equal(("ClaudeGraft.Profile.Claude-Work", "marked"), (Taskbar.Read(window, 5), Taskbar.Read(window, 3)));
            Taskbar.Dress(window, account, @"C:\og\OmniGraft.exe", _root, claudeGraftRuns: () => false);
            Assert.Equal(Taskbar.IdOf(account), Taskbar.Read(window, 5));
            Assert.NotEqual("marked", Taskbar.Read(window, 3));
            // Once is enough, or the button would flicker.
            Taskbar.Write(window, (3, "marked"));
            Taskbar.Dress(window, account, @"C:\og\OmniGraft.exe", _root, claudeGraftRuns: () => false);
            Assert.Equal("marked", Taskbar.Read(window, 3));
        }
        finally { DestroyWindow(window); }
    }

    [Fact]
    public void AnIconHasEverySizeAndEachNameItsOwnFile()
    {
        var file = AccountIcon.Make(Made("work"), Exe, Path.Combine(_root, "icons"))!;
        Assert.NotEqual(file, AccountIcon.Make(Made("office"), Exe, Path.Combine(_root, "icons")));
        foreach (var size in new[] { 16, 32, 48 })
        {
            using var icon = new Icon(file, size, size);
            Assert.Equal(size, icon.Width);
        }
        Assert.Null(AccountIcon.Make(Made("none"), Path.Combine(_root, "missing.exe"), _root));
    }

    [Fact]
    public void AShortcutThatLostItsIconGetsItBack()
    {
        var account = Made("one");
        var file = Shortcuts.Create(account, Exe, _root, Exe);
        Assert.False(Shortcuts.Repair([Made("other", "b")], Exe, _root, _ => @"C:\og\one.ico"));
        Assert.Equal(Exe, Shortcuts.Read(file).Icon, ignoreCase: true);
        Assert.True(Shortcuts.Repair([account], Exe, _root, _ => @"C:\og\one.ico"));
        Assert.False(Shortcuts.Sync([account], Exe, _root, _ => @"C:\og\one.ico"));
        Assert.Equal(("--open chatgpt one", @"C:\og\one.ico"), (Shortcuts.Read(file).Arguments, Shortcuts.Read(file).Icon));
    }

    [Fact]
    public void A_shortcut_that_can_not_be_changed_does_not_keep_the_others_from_it()
    {
        var (one, two) = (Made("one"), Made("two", "b"));
        var (first, second) = (Shortcuts.Create(one, Exe, _root, Exe), Shortcuts.Create(two, Exe, _root, Exe));
        File.SetAttributes(first, FileAttributes.ReadOnly);
        try
        {
            Assert.True(Shortcuts.Repair([one, two], Exe, _root, _ => @"C:\og\own.ico"));
            Assert.Equal((Exe.ToLowerInvariant(), @"C:\og\own.ico"), (Shortcuts.Read(first).Icon.ToLowerInvariant(), Shortcuts.Read(second).Icon));
        }
        finally { File.SetAttributes(first, FileAttributes.Normal); }
    }

    [Fact]
    public void TheStartMenuFollowsTheAccounts()
    {
        var folder = Path.Combine(_root, "menu");
        string[] Names() => Directory.Exists(folder) ? Directory.GetFiles(folder).Select(f => Path.GetFileName(f)!).Order().ToArray() : [];
        void Sync(params Account[] accounts) => Shortcuts.Sync(accounts, Exe, folder, _ => null);
        Sync(Account.Default(Provider.ChatGpt));
        Assert.False(Directory.Exists(folder));
        Sync(Made("one"), Made("two", "b"));
        Sync(Made("one"), Made("two", "b"));
        Assert.Equal(["ChatGPT (one).lnk", "ChatGPT (two).lnk"], Names());
        File.WriteAllText(Path.Combine(folder, "mine.lnk"), "not ours");
        Sync(Made("three"));
        Assert.Equal(["ChatGPT (three).lnk", "mine.lnk"], Names());
        File.Delete(Path.Combine(folder, "mine.lnk"));
        Sync();
        Assert.False(Directory.Exists(folder));
    }
}
