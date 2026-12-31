using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// <summary>None of these starts a browser: what would be started is only written down, or a stand-in is started for it.</summary>
public sealed class OwnBrowserTests : IDisposable
{
    private readonly ScratchFolder _temp = new();
    private readonly AccountStore _store;
    private readonly List<LaunchPlan> _started = [];
    private static readonly OwnBrowser.Browser Edge = new("edge", "Microsoft Edge", @"C:\made up\msedge.exe"), Chrome = new("chrome", "Google Chrome", @"C:\made up\chrome.exe");
    public OwnBrowserTests() => _store = new(_temp.At("store 100% é"));
    public void Dispose() => _temp.Dispose();

    private string Open(Account account, params OwnBrowser.Browser[] installed) => OwnBrowser.Open(_store, account, installed, _ => false, _started.Add);

    [Theory]
    [InlineData(Provider.Claude, "https://claude.ai/")]
    [InlineData(Provider.ChatGpt, "https://chatgpt.com/")]
    [InlineData(Provider.Antigravity, "https://myaccount.google.com/")]
    public void ThePageOpensWithAFolderOnlyForTheAccount(Provider provider, string url)
    {
        var account = _store.Add(provider, "work");
        Assert.False(OwnBrowser.Has(account));
        Assert.Equal("Microsoft Edge", Open(account, Edge, Chrome));
        var folder = Path.Combine(_store.Root, "profiles", Providers.Key(provider), "work", "browser", "edge");
        var plan = Assert.Single(_started);
        Assert.Equal(Edge.Exe, plan.Exe);
        Assert.Equal(["--user-data-dir=" + folder, "--no-first-run", "--no-default-browser-check", url], plan.Arguments);
        // As one argument, whatever is in the path.
        Assert.Equal(plan.Arguments, Launcher.StartInfo(plan).ArgumentList);
        Assert.True(Directory.Exists(folder) && OwnBrowser.Has(account));
    }

    [Fact]
    public void A_page_of_the_site_can_be_opened_too()
    {
        var plans = new List<LaunchPlan>();
        foreach (var page in new[] { "artifacts", "projects", "chats" }) OwnBrowser.Open(_store, _store.All().FirstOrDefault(a => a.Name == "pages") ?? _store.Add(Provider.Claude, "pages"), [Edge], _ => false, plans.Add, page);
        Assert.Equal(["https://claude.ai/artifacts", "https://claude.ai/projects", "https://claude.ai/recents"], plans.Select(p => p.Arguments[^1]));
        Assert.Empty(OwnBrowser.Pages(Provider.Antigravity));
        Assert.Throws<ArgumentException>(() => OwnBrowser.Plan(new() { Provider = Provider.ChatGpt, Name = "x", DataDir = _temp.At("a"), HomeDir = _temp.At("b") }, Edge, "artifacts"));
    }

    [Fact]
    public async Task AStandInIsStartedWithTheseArguments()
    {
        var program = _temp.File("@>\"%~dp0given.txt\" echo %*\r\n", "stand-in.cmd");
        var account = _store.Add(Provider.Claude, "work");
        var plans = new List<LaunchPlan>();
        OwnBrowser.Open(_store, account, [new("edge", "Stand-in", program)], _ => false, plans.Add);
        // Until it has ended, because it holds its script open and the folder is cleared after this.
        using (var process = Process.Start(Launcher.StartInfo(Assert.Single(plans)))!)
        using (var late = new CancellationTokenSource(TimeSpan.FromSeconds(30)))
            await process.WaitForExitAsync(late.Token);
        var given = File.ReadAllText(_temp.At("given.txt")).Trim();
        // Not the folders before it: they can have letters that cmd writes in a code page of its own.
        Assert.StartsWith("\"--user-data-dir=", given);
        Assert.EndsWith(@"\profiles\claude\work\browser\edge"" --no-first-run --no-default-browser-check https://claude.ai/", given);
    }

    [Fact]
    public void OnlyANewFolderIsToldThatThePersonHasAPassword()
    {
        var account = _store.Add(Provider.Claude, "work");
        Open(account, Edge);
        var file = Path.Combine(OwnBrowser.FolderOf(account), "edge", "Local State");
        using (var state = JsonDocument.Parse(File.ReadAllText(file)))
        {
            var said = state.RootElement.GetProperty("password_manager");
            Assert.False(said.GetProperty("os_password_blank").GetBoolean());
            var when = DateTime.FromFileTimeUtc(long.Parse(said.GetProperty("os_password_last_changed").GetString()!) * 10);
            Assert.InRange(when, DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow);
        }
        // From then on the file is the browser's.
        File.WriteAllText(file, "the browser's");
        Open(account, Edge);
        Assert.Equal("the browser's", File.ReadAllText(file));
    }

    [Fact]
    public void TheBrowserWithTheSignInGoesFirst()
    {
        var account = _store.Add(Provider.Claude, "work");
        Open(account, Chrome, Edge);
        Assert.Equal("Google Chrome", Open(account, Edge, Chrome));
        Assert.Equal("Microsoft Edge", Open(account, Edge));
        Assert.Contains("neither was found", Assert.Throws<GraftException>(() => Open(account)).Message);
        Assert.Equal("Google Chrome", OwnBrowser.Choose(_store.Add(Provider.Claude, "other"), [Edge, Chrome], b => b == Edge).Name);
        Assert.Contains("one data folder", Assert.Throws<GraftException>(() => OwnBrowser.Choose(account, [Edge, Chrome], _ => true)).Message);
    }

    [Fact]
    public void BrowsersAreFoundAndTheUsualOneGoesFirst()
    {
        string[] roots = [_temp.At("files"), _temp.At("local")];
        Assert.Empty(OwnBrowser.InOrder(roots, null));
        _temp.File("", "files", "Microsoft", "Edge", "Application", "msedge.exe");
        var chrome = _temp.File("", "local", "Google", "Chrome", "Application", "chrome.exe");
        Assert.Equal(["edge", "chrome"], OwnBrowser.InOrder(roots, "FirefoxURL-1").Select(b => b.Key));
        Assert.Equal(chrome, OwnBrowser.InOrder(roots, "ChromeHTML")[0].Exe);
    }

    [Fact]
    public void AccountsWithoutFoldersOfTheirOwnAreRefused()
    {
        Assert.Contains("usual browser", Assert.Throws<GraftException>(() => Open(Account.Default(Provider.Claude), Edge)).Message);
        var other = _temp.Folder("theirs", ".claude");
        var watched = new Account { Provider = Provider.Claude, Name = "side", DataDir = other, HomeDir = other, Imported = true, LimitsOnly = true };
        Assert.Equal(Account.OnlyRead, Assert.Throws<GraftException>(() => Open(watched, Edge)).Message);
        Assert.False(OwnBrowser.Has(watched));
        // Edited by hand.
        Assert.Contains("isn’t in OmniGraft’s folder", Assert.Throws<GraftException>(() => Open(watched with { LimitsOnly = false }, Edge)).Message);
        Assert.Empty(_started);
        Assert.Equal([other], Directory.GetDirectories(_temp.At("theirs")));
    }

    [Fact]
    public void TheFolderStaysWithARenamedAccountAndANewOneGetsAnother()
    {
        Open(_store.Add(Provider.Claude, "work"), Edge);
        Open(_store.Rename(Provider.Claude, "work", "job"), Edge);
        Open(_store.Add(Provider.Claude, "work"), Edge);
        var folders = _started.Select(p => p.Arguments[0]).ToList();
        Assert.Equal(folders[0], folders[1]);
        Assert.NotEqual(folders[0], folders[2]);
    }

    [Fact]
    public void NothingIsLeftWhenTheBrowserDoesNotStartOrTheAccountIsGone()
    {
        var account = _store.Add(Provider.Claude, "work");
        Assert.Throws<GraftException>(() => OwnBrowser.Open(_store, account, [Edge], _ => false, _ => throw new GraftException("It didn't start.")));
        Assert.False(OwnBrowser.Has(account));
        _store.Remove(Provider.Claude, "work", deleteData: true);
        Assert.Contains("isn’t in the list", Assert.Throws<GraftException>(() => Open(account, Edge)).Message);
        Assert.Empty(_started);
        Assert.False(Directory.Exists(Path.GetDirectoryName(account.HomeDir)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RemovingTheAccountWithItsFilesDeletesTheWebSignIn(bool imported)
    {
        var theirs = _temp.Folder("graft", "work");
        var account = imported ? _store.Import(Provider.Claude, "work", theirs) : _store.Add(Provider.Claude, "work");
        Open(account, Edge);
        var folder = OwnBrowser.FolderOf(account);
        var held = Path.Combine(folder, "edge", "Cookies");
        File.WriteAllText(held, "made up");
        // As a browser that is still open has it.
        using (new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Contains("nothing was deleted. Close Claude, its own browser and any command", Assert.Throws<GraftException>(() => _store.Remove(Provider.Claude, "work", deleteData: true)).Message);
        Assert.True(File.Exists(held) && Directory.Exists(account.HomeDir) && Directory.Exists(account.DataDir));
        _store.Remove(Provider.Claude, "work", deleteData: true);
        Assert.False(Directory.Exists(Path.GetDirectoryName(folder)));
        Assert.Equal(imported, Directory.Exists(account.DataDir));
        Assert.True(Directory.Exists(theirs));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AWebSignInLeftByAnInterruptedRemovalIsStillKnown(bool imported)
    {
        var account = imported ? _store.Import(Provider.Claude, "work", _temp.Folder("graft", "work")) : _store.Add(Provider.Claude, "work");
        Assert.Empty(OwnBrowser.Left(account));
        Open(account, Edge);
        var folder = OwnBrowser.FolderOf(account);
        Assert.Equal([folder], OwnBrowser.Left(account));
        Directory.Move(folder, folder + ".removing");
        // Opening it again starts afresh.
        Assert.False(OwnBrowser.Has(account));
        Assert.Equal([folder + ".removing"], OwnBrowser.Left(account));
        _store.Remove(Provider.Claude, "work", deleteData: true);
        Assert.Empty(OwnBrowser.Left(account));
    }

    [Fact]
    public void TheWebSignInIsDeletedBeforeTheOtherFiles()
    {
        var account = _store.Add(Provider.Claude, "work");
        Open(account, Edge);
        // It moves along with the home folder, but can't be deleted itself.
        var held = Directory.CreateDirectory(Path.Combine(account.HomeDir!, "held"));
        File.WriteAllText(Path.Combine(held.FullName, "file"), "made up");
        var refusal = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles, InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Deny);
        var rights = held.GetAccessControl();
        rights.AddAccessRule(refusal);
        held.SetAccessControl(rights);
        try { Assert.Contains("Only some files", Assert.Throws<GraftException>(() => _store.Remove(Provider.Claude, "work", deleteData: true)).Message); }
        finally
        {
            rights.RemoveAccessRuleSpecific(refusal);
            new DirectoryInfo(Path.Combine(account.HomeDir + (Directory.Exists(account.HomeDir) ? "" : ".removing"), "held")).SetAccessControl(rights);
        }
        Assert.True(File.Exists(Path.Combine(account.HomeDir + ".removing", "held", "file")));
        Assert.False(Directory.Exists(OwnBrowser.FolderOf(account) + ".removing"));
        _store.Remove(Provider.Claude, "work", deleteData: true);
        Assert.False(Directory.Exists(Path.GetDirectoryName(account.HomeDir)));
    }

    [Fact]
    public void ItStaysWhenTheFilesAreKept()
    {
        var account = _store.Add(Provider.Claude, "work");
        Open(account, Edge);
        _store.Remove(Provider.Claude, "work", deleteData: false);
        Assert.True(OwnBrowser.Has(account));
    }

    [Fact]
    public void AnExportLeavesItOut()
    {
        var account = _store.Add(Provider.ChatGpt, "work");
        Open(account, Edge);
        File.WriteAllText(Path.Combine(OwnBrowser.FolderOf(account), "edge", "Cookies"), "made-up-cookie");
        var file = _temp.At("accounts.json");
        AccountFile.Save(_store, file, [account], null, replace: false);
        var text = File.ReadAllText(file);
        Assert.DoesNotContain("made-up-cookie", text);
        Assert.DoesNotContain("browser", text);
    }
}
