using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class KeptChatsTests : IDisposable
{
    private const string First = "00000000-0000-4000-8000-000000000001", Second = "00000000-0000-4000-8000-000000000002";
    private readonly string root = Path.Combine(Path.GetTempPath(), "og-kept-" + Guid.NewGuid().ToString("N"));
    private readonly Account account;
    private readonly KeptChats kept;

    public KeptChatsTests()
    {
        account = new() { Provider = Provider.Claude, Name = "work", DataDir = Path.Combine(root, "data"), HomeDir = Path.Combine(root, "home") };
        kept = new(Path.Combine(root, "own"));
    }

    public void Dispose() { if (Directory.Exists(root)) Files.DeleteTree(root); }

    private string Save(string id, string text, int daysAgo = 0)
    {
        var file = Path.Combine(account.HomeDir!, "projects", "C--work", id + ".jsonl");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, JsonSerializer.Serialize(new { type = "user", uuid = id + text, timestamp = "2030-05-14T10:00:00Z", cwd = @"C:\work", message = new { role = "user", content = text } }) + "\n");
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-daysAgo));
        return file;
    }

    private IReadOnlyList<Chat> List() => kept.Merge(account, ChatFiles.List(account, default), default).Chats;
    private Chat One(string id = First) => List().Single(c => c.Id == id);

    [Fact]
    public void ACopyIsReadWhenTheOriginalIsGone()
    {
        var file = Save(First, "Fix it");
        var helper = Path.Combine(Path.ChangeExtension(file, null), "subagents", "agent-1.jsonl");
        Directory.CreateDirectory(Path.GetDirectoryName(helper)!);
        File.WriteAllText(helper, "{}\n");
        var (text, written) = (File.ReadAllText(file), File.GetLastWriteTimeUtc(file));
        Assert.False(One().HasCopy);
        Assert.True(kept.Keep(One() with { Title = "Named by the app" }, default));
        Assert.Equal((true, false), (One().HasCopy, One().IsKeptCopy));
        // The original is as it was.
        Assert.Equal((text, written), (File.ReadAllText(file), File.GetLastWriteTimeUtc(file)));

        File.Delete(file);
        var copy = One();
        Assert.Equal((true, "Named by the app", KeptChats.OnlyACopy, (DateTimeOffset?)null), (copy.IsKeptCopy, copy.Title, copy.OnlyRead, copy.EndsOn));
        Assert.Equal("Fix it", Assert.Single(ChatFiles.Read(copy, new Progress<double>(), default).Steps).Text);
        Assert.Equal(written, File.GetLastWriteTimeUtc(copy.File));
        Assert.True(File.Exists(Path.Combine(Path.ChangeExtension(copy.File, null), "subagents", "agent-1.jsonl")));
        Assert.False(kept.Keep(copy, default));
        Assert.Empty(Directory.EnumerateFiles(root, "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public void OneThatWentOnNeedsANewCopy()
    {
        Save(First, "Fix it");
        kept.Keep(One(), default);
        Save(First, "Fix it, and the other one");
        Assert.False(One().HasCopy);
        kept.Keep(One(), default);
        Assert.True(One().HasCopy);
    }

    /// The record of the chat itself stays the same.
    [Fact]
    public void OneWhoseHelperWentOnNeedsANewCopy()
    {
        var folder = Directory.CreateDirectory(Path.Combine(Path.ChangeExtension(Save(First, "Old", daysAgo: 25), null), "subagents")).FullName;
        var helper = Path.Combine(folder, "agent-1.jsonl");
        File.WriteAllText(helper, "{}\n");
        kept.Keep(One(), default);
        Assert.True(One().HasCopy);
        File.AppendAllText(helper, "{}\n");
        Assert.False(One().HasCopy);
        Assert.Equal(1, kept.KeepOld([account], DateTimeOffset.Now, default));
        Assert.True(One().HasCopy);
        // As long as before, but written later.
        File.SetLastWriteTimeUtc(helper, DateTime.UtcNow.AddMinutes(5));
        Assert.False(One().HasCopy);
        kept.Keep(One(), default);
        // One that is new.
        File.WriteAllText(Path.Combine(folder, "agent-2.jsonl"), "{}\n");
        Assert.False(One().HasCopy);
        kept.Keep(One(), default);
        // The copy still has what was deleted here.
        File.Delete(helper);
        Assert.True(One().HasCopy);
    }

    [Fact]
    public void OnlyWhatIsDeletedSoonIsKeptByItself()
    {
        Save(First, "Old", daysAgo: 25);
        Save(Second, "New", daysAgo: 3);
        Assert.Equal(1, kept.KeepOld([account, account], DateTimeOffset.Now, default));
        Assert.Equal((true, false), (One().HasCopy, One(Second).HasCopy));
        Assert.Equal(0, kept.KeepOld([account], DateTimeOffset.Now, default));
        // Someone who keeps them for a year loses nothing yet.
        File.WriteAllText(Path.Combine(account.HomeDir!, "settings.json"), "{\"cleanupPeriodDays\":365}");
        Save(First, "Changed", daysAgo: 25);
        Assert.Equal(0, kept.KeepOld([account], DateTimeOffset.Now, default));
    }

    [Theory]
    [InlineData(new[] { "claude-desktop", "claude-desktop" }, null, false, null)]
    [InlineData(new[] { "cli", "local-agent" }, null, false, null)] // continued in the app
    [InlineData(new[] { "claude-desktop", "cli" }, null, false, null)] // begun in it
    [InlineData(new[] { "cli", "cli" }, null, false, 30)]
    [InlineData(new[] { "claude-desktop" }, null, true, 30)] // the app let go of it
    [InlineData(new[] { "claude-desktop" }, "{\"desktopSessionCleanupPeriodDays\":60}", false, 60)]
    [InlineData(new[] { "claude-desktop" }, "{\"desktopSessionCleanupPeriodDays\":0,\"cleanupPeriodDays\":5}", false, null)]
    [InlineData(new[] { "cli" }, "{\"desktopSessionCleanupPeriodDays\":60,\"cleanupPeriodDays\":5}", false, 5)]
    public void ChatsOfTheClaudeAppAreNotDeletedByAge(string[] apps, string? settings, bool letGo, int? days)
    {
        var file = Save(First, "Fix it");
        File.WriteAllLines(file, apps.Select((app, i) => JsonSerializer.Serialize(new { type = "user", uuid = "m" + i, entrypoint = app, timestamp = "2030-05-14T10:00:00Z", cwd = @"C:\work", message = new { role = "user", content = "Fix it" } })));
        if (letGo) File.WriteAllText(Path.ChangeExtension(file, ".desktop-released.json"), "{\"reason\":\"archive\"}");
        if (settings is not null) File.WriteAllText(Path.Combine(account.HomeDir!, "settings.json"), settings);
        Assert.Equal(days is { } d ? new DateTimeOffset(File.GetLastWriteTimeUtc(file)).AddDays(d) : (DateTimeOffset?)null, One().EndsOn);
    }

    [Fact]
    public void OneThatFailsStopsNoOther()
    {
        var file = Save(First, "Locked");
        Save(Second, "Free");
        var both = List();
        using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Contains("1 other copy was made.", Assert.Throws<GraftException>(() => kept.KeepAll(both.OrderBy(c => c.Id), default)).Message);
        Assert.Equal((false, true), (One().HasCopy, One(Second).HasCopy));
    }

    [Theory]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("{}")]
    public void AnUnreadableIndexLosesNoCopy(string text)
    {
        var file = Save(First, "Fix it");
        kept.Keep(One(), default);
        File.WriteAllText(Path.Combine(kept.FolderOf(One()), "kept.json"), text);
        Assert.False(One().HasCopy);
        File.Delete(file);
        Assert.True(One().IsKeptCopy);
    }

    [Fact]
    public void OnlyTheCopyIsPutIntoTheRecycleBin()
    {
        var recycled = new List<string>();
        var its = new KeptChats(Path.Combine(root, "own"), path => { recycled.Add(path); Files.DeleteTree(path); });
        var file = Save(First, "Fix it");
        its.Keep(One(), default);
        its.Forget(One());
        Assert.True(File.Exists(file));
        Assert.False(One().HasCopy);
        its.Keep(One(), default);
        File.Delete(file);
        its.Forget(One());
        Assert.Empty(List());
        Assert.Equal(2, recycled.Count);
        Assert.All(recycled, path => Assert.True(Files.IsInside(path, its.FolderOf(account))));
    }

    [Fact]
    public void ACopyThatIsLostIsMadeAgain()
    {
        Save(First, "Old", daysAgo: 25);
        kept.Keep(One(), default);
        foreach (var file in Directory.EnumerateFiles(kept.FolderOf(account), "*.jsonl", SearchOption.AllDirectories)) File.Delete(file);
        Assert.False(One().HasCopy);
        Assert.Equal(1, kept.KeepOld([account], DateTimeOffset.Now, default));
        Assert.True(One().HasCopy);
    }

    [Fact]
    public void AnOriginalThatIsOnlyLockedIsNotGone()
    {
        var file = Save(First, "Fix it");
        kept.Keep(One(), default);
        using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) Assert.Empty(List());
        Assert.False(One().IsKeptCopy);
    }

    [Fact]
    public void ACopyThatWasBeingReplacedIsPutBack()
    {
        var file = Save(First, "Fix it");
        kept.Keep(One(), default);
        var folder = kept.FolderOf(One());
        // As when OmniGraft ended between the two steps.
        Directory.Move(folder, folder + ".old");
        File.Delete(file);
        Assert.True(One().IsKeptCopy);
        Assert.True(Directory.Exists(folder));
    }

    [Fact]
    public void TheEarlierCopyStaysWhenANewOneFails()
    {
        var file = Save(First, "Fix it");
        kept.Keep(One(), default);
        Save(First, "Fix it, and the other one");
        var chat = One();
        using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) Assert.Throws<GraftException>(() => kept.Keep(chat, default));
        File.Delete(file);
        Assert.Equal("Fix it", Assert.Single(ChatFiles.Read(One(), new Progress<double>(), default).Steps).Text);
    }

    [Fact]
    public void TheCopiesOfAnAccountGoWithIt()
    {
        var file = Save(First, "Fix it");
        kept.Keep(One(), default);
        kept.ForgetAll(account);
        Assert.False(Directory.Exists(kept.FolderOf(account)));
        Assert.True(File.Exists(file));
        Assert.False(One().HasCopy);
    }
}
