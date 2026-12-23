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
