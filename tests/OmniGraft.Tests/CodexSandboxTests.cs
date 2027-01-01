using System.Security.AccessControl;
using System.Security.Principal;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class CodexSandboxTests : IDisposable
{
    // Guests: always there, and never the person running the tests.
    private static readonly SecurityIdentifier Group = new(WellKnownSidType.BuiltinGuestsSid, null);
    private readonly string _root = Directory.CreateTempSubdirectory("og-sandbox").FullName;
    public void Dispose() => Files.DeleteTree(_root);

    private string Usual => Path.Combine(_root, "usual");
    private string Home(string name) => Directory.CreateDirectory(Path.Combine(_root, "og", "profiles", "chatgpt", name, "home")).FullName;
    private static string Secret(string home) => Path.Combine(home, ".sandbox-secrets", "sandbox_users.json");

    private static void SetUp(string home, string password, int minute, string config = "[windows]\nsandbox = \"elevated\"\n")
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Secret(home))!);
        Directory.CreateDirectory(Path.Combine(home, ".sandbox"));
        File.WriteAllText(Secret(home), password);
        File.SetLastWriteTimeUtc(Secret(home), new DateTime(2026, 1, 1, 0, minute, 0, DateTimeKind.Utc));
        File.WriteAllText(Path.Combine(home, ".sandbox", "setup_marker.json"), "marker " + password);
        File.WriteAllText(Path.Combine(home, "config.toml"), config);
    }

    [Fact]
    public void ASetupMadeInATemporaryHomeIsKeptBesideTheUsualOne()
    {
        static void Made(string home, int number, int minute) { SetUp(home, $"{{\"n\":{number}}}", minute); File.WriteAllText(Path.Combine(home, ".sandbox", "setup_marker.json"), "{}"); }
        var (root, first, passing) = (Path.Combine(_root, "og"), Home("first"), Path.Combine(_root, "og", "temporary", "1", "home"));
        Made(Usual, 1, 1);
        Made(first, 2, 2);
        Assert.Equal(first, CodexSandbox.NewestHome(root, Usual));
        Made(passing, 2, 2);
        CodexSandbox.KeepSetup(passing, root, Usual);
        Assert.Equal("{\"n\":2}", File.ReadAllText(Secret(first)));
        Made(passing, 3, 3);
        CodexSandbox.KeepSetup(passing, root, Usual);
        Assert.Equal(("{\"n\":3}", "{\"n\":1}"), (File.ReadAllText(Secret(first)), File.ReadAllText(Secret(Usual))));
    }

    [Fact]
    public void ANewProfileGetsTheLatestSetupAndTheUsualOneIsLeftAlone()
    {
        SetUp(Usual, "old", 1);
        SetUp(Home("first"), "new", 2);
        var home = Home("second");
        CodexSandbox.Share(home, Usual, Group);
        CodexSandbox.Share(home, Usual, Group);
        Assert.Equal("new", File.ReadAllText(Secret(home)));
        Assert.Equal("marker new", File.ReadAllText(Path.Combine(home, ".sandbox", "setup_marker.json")));
        Assert.Equal("[windows]\nsandbox = \"elevated\"\n", File.ReadAllText(Path.Combine(home, "config.toml")));
        Assert.Equal("old", File.ReadAllText(Secret(Usual)));
        // A copy isn't newer than what it was copied from.
        Assert.Equal(File.GetLastWriteTimeUtc(Secret(Home("first"))), File.GetLastWriteTimeUtc(Secret(home)));
        Assert.Contains(Rules(Path.GetDirectoryName(Secret(home))!), r => r.AccessControlType == AccessControlType.Deny);
        SetUp(Usual, "newest", 3);
        CodexSandbox.Share(home, Usual, Group);
        Assert.Equal("newest", File.ReadAllText(Secret(home)));
    }

    [Theory]
    [InlineData("model = \"x\"\n[a]\nb = 1", true)]
    [InlineData("[windows]\nsandbox = \"unelevated\"\n", false)]
    [InlineData("windows.sandbox = \"unelevated\"\n", false)]
    public void SettingsAreAddedToButNeverReplaced(string config, bool added)
    {
        SetUp(Usual, "p", 1);
        var home = Home("work");
        File.WriteAllText(Path.Combine(home, "config.toml"), config);
        CodexSandbox.Share(home, Usual, null);
        Assert.Equal(added ? config + "\n\n[windows]\nsandbox = \"elevated\"\n" : config, File.ReadAllText(Path.Combine(home, "config.toml")));
    }

    [Fact]
    public void WithNoSetupToShareNothingIsWrittenAndThePersonIsWarned()
    {
        var home = Home("work");
        CodexSandbox.Share(home, Usual, Group);
        Assert.Empty(Directory.EnumerateFileSystemEntries(home));
        Assert.Contains("administrator", CodexSandbox.Warning(home, Usual));
        SetUp(Usual, "p", 1);
        Assert.Null(CodexSandbox.Warning(home, Usual));
    }

    [Fact]
    public void ProtectingTheFolderDoesNotReachThroughLinks()
    {
        var outside = Directory.CreateDirectory(Path.Combine(_root, "ssh")).FullName;
        File.WriteAllText(Path.Combine(outside, "key"), "");
        var home = Home("work");
        File.WriteAllText(Path.Combine(home, "auth.json"), "");
        Files.CreateJunction(Path.Combine(home, ".ssh"), outside);
        CodexSandbox.Protect(Path.Combine(_root, "og"), Group);
        CodexSandbox.Allow(home, Group);
        Assert.Empty(Rules(outside));
        Assert.Empty(Rules(Path.Combine(outside, "key")));
        // The permission set on the profile comes before the refusal from the folder above it.
        Assert.Equal([AccessControlType.Allow, AccessControlType.Deny], Rules(Path.Combine(home, "auth.json")).Select(r => r.AccessControlType));
        Assert.Equal([AccessControlType.Deny], Rules(Path.GetDirectoryName(home)!).Select(r => r.AccessControlType));
    }

    private static List<FileSystemAccessRule> Rules(string path) =>
        (Directory.Exists(path) ? (FileSystemSecurity)new DirectoryInfo(path).GetAccessControl() : new FileInfo(path).GetAccessControl())
            .GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Where(r => r.IdentityReference.Equals(Group)).ToList();
}
