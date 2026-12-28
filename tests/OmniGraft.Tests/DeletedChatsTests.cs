using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class DeletedChatsTests : IDisposable
{
    private const string First = "00000000-0000-4000-8000-000000000001", Second = "00000000-0000-4000-8000-000000000002";
    private readonly string root = Path.Combine(Path.GetTempPath(), "og-deleted-" + Guid.NewGuid().ToString("N"));
    private readonly Account account, other;
    private readonly KeptChats kept;
    private readonly DeletedChats deleted;
    private readonly List<string> recycled = [];
    private Func<Account, bool> isOpen = _ => false;

    public DeletedChatsTests()
    {
        account = Made("work");
        other = Made("home");
        kept = new(Path.Combine(root, "own"), recycled.Add);
        deleted = new(Path.Combine(root, "own"), kept, recycled.Add, a => isOpen(a));
    }

    private Account Made(string name)
    {
        var made = new Account { Provider = Provider.Claude, Name = name, DataDir = Path.Combine(root, name, "data"), HomeDir = Path.Combine(root, name, "home") };
        Directory.CreateDirectory(Path.Combine(made.HomeDir, "sessions"));
        return made;
    }

    public void Dispose()
    {
        if (!Directory.Exists(root)) return;
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
        Files.DeleteTree(root);
    }

    private static string Record(string id, string text) => JsonSerializer.Serialize(new { type = "user", uuid = id + text, timestamp = "2030-05-14T10:00:00Z", cwd = @"C:\work", message = new { role = "user", content = text } }) + "\n";
    private static string Write(string file, string text) { Directory.CreateDirectory(Path.GetDirectoryName(file)!); File.WriteAllText(file, text); return file; }
    private static string Save(Account home, string id, string text, string project = "C--work") => Write(Path.Combine(home.HomeDir!, "projects", project, id + ".jsonl"), Record(id, text));
    private static string List(Account of, string id, string name = "a") => Write(Path.Combine(of.DataDir!, "claude-code-sessions", "x", "y", $"local_{name}.json"), JsonSerializer.Serialize(new { cliSessionId = id, title = "Named" }));

    /// Everything one conversation can have.
    private void SaveAll()
    {
        var (home, project) = (account.HomeDir!, Path.Combine(account.HomeDir!, "projects", "C--work"));
        Save(account, First, "Fix it");
        Save(account, Second, "Another");
        Write(Path.Combine(project, First, "subagents", "agent-1.jsonl"), "{}\n");
        Write(Path.Combine(project, First, "tool-results", "long.txt"), new string('x', 300_000));
        Write(Path.Combine(project, First + ".orphaned-1"), "old");
        Write(Path.Combine(project, "memory", "MEMORY.md"), "shared");
        Write(Path.Combine(project, Second, "tool-results", "b.txt"), "its");
        File.SetAttributes(Write(Path.Combine(home, "file-history", First, "abc@v1"), "before"), FileAttributes.ReadOnly);
        Write(Path.Combine(home, "file-history", Second, "abc@v1"), "its");
        Directory.CreateDirectory(Path.Combine(home, "session-env", First));
        Write(Path.Combine(home, "history.jsonl"), "{}\n");
        List(account, First);
        List(other, First, "b");
        List(other, Second, "c");
    }

    private Dictionary<string, string> All() => new[] { account, other }.SelectMany(a => new[] { a.HomeDir!, a.DataDir! }).Where(Directory.Exists).SelectMany(d => Directory.EnumerateFileSystemEntries(d, "*", SearchOption.AllDirectories))
        .ToDictionary(f => Path.GetRelativePath(root, f), f => Directory.Exists(f) ? "folder" : File.ReadAllText(f) + File.GetAttributes(f).HasFlag(FileAttributes.ReadOnly));
    private Chat One(string id = First, Account? of = null) => ChatFiles.List(of ?? account, default).Chats.Single(c => c.Id == id);
    private Chat Gone() => Assert.Single(deleted.List([account, other]));
    private void Delete(Chat chat) => deleted.Delete(chat, [account, other], default);
    private string Refused(Chat chat)
    {
        var before = All();
        var problem = Assert.Throws<GraftException>(() => Delete(chat)).Message;
        Assert.Equal(before, All());
        Assert.Empty(deleted.List([account, other]));
        var place = Path.Combine(root, "own", "deleted");
        Assert.False(Directory.Exists(place) && Directory.EnumerateDirectories(place).Any());
        return problem;
    }

    [Fact]
    public void ADeletedOneComesBackByteForByte()
    {
        SaveAll();
        var before = All();
        Delete(One());
        var left = All();
        // Nothing with its ID is left, and nothing else went.
        Assert.DoesNotContain(left.Keys, k => k.Contains(First));
        Assert.Equal(before.Count - left.Count, before.Keys.Count(k => k.Contains(First)) + 2);
        Assert.All(left, f => Assert.Equal(before[f.Key], f.Value));
        Assert.Contains(left.Keys, k => k.EndsWith("local_c.json"));

        var gone = Gone();
        Assert.Equal((First, true, account.Name, @"C:\work"), (gone.Id, gone.Deleted!.IsWhole, gone.Home.Name, gone.Folder));
        Assert.False(DeletedChats.CanDelete(gone));
        Assert.False(KeptChats.CanKeep(gone));
        Assert.NotNull(ChatResume.Of(gone).Refusal);

        deleted.Restore(gone, default);
        Assert.Equal(before, All());
        Assert.Empty(deleted.List([account, other]));
        Assert.Empty(Directory.EnumerateDirectories(Path.Combine(root, "own", "deleted")));
        // Or Claude Code could take it away again at its next start.
        Assert.True(DateTime.UtcNow - File.GetLastWriteTimeUtc(One().File) < TimeSpan.FromMinutes(1));
        Assert.Empty(recycled);
    }

    /// The account goes on with the record of another one by this ID, and its own would hide that.
    [Fact]
    public void ItIsNotRestoredWhileItsAccountHasTheOneOfAnotherOpen()
    {
        Save(account, First, "One");
        Delete(One());
        using var me = System.Diagnostics.Process.GetCurrentProcess();
        var session = Path.Combine(Directory.CreateDirectory(Path.Combine(account.HomeDir!, "sessions")).FullName, "1.json");
        File.WriteAllText(session, $$"""{"pid":{{me.Id}},"sessionId":"{{First}}","procStart":"{{me.StartTime.ToFileTimeUtc()}}"}""");
        Assert.Contains("open in Claude Code", Assert.Throws<GraftException>(() => deleted.Restore(Gone(), default)).Message);
        File.Delete(session);
        deleted.Restore(Gone(), default);
        Assert.Equal("One", One().Title);
    }

    [Fact]
    public void TheSameIdCanBeDeletedTwice()
    {
        Save(account, First, "One");
        Delete(One());
        Save(account, First, "Two");
        Delete(One());
        var both = deleted.List([account]);
        Assert.Equal(2, both.Count);
        Assert.Equal(2, both.Select(c => c.Key).Distinct().Count());
        deleted.Restore(both[1], default);
        Assert.Equal("One", One().Title);
        Assert.Contains("there again", Assert.Throws<GraftException>(() => deleted.Restore(both[0], default)).Message);
        Assert.Equal("One", One().Title);
        Assert.True(Gone().Deleted!.IsWhole);
    }

    [Fact]
    public void OneThatIsOpenOrUnclearIsRefused()
    {
        SaveAll();
        using var me = Process.GetCurrentProcess();
        var session = Path.Combine(account.HomeDir!, "sessions", $"{me.Id}.json");
        File.WriteAllText(session, JsonSerializer.Serialize(new { pid = me.Id, sessionId = First, procStart = me.StartTime.ToFileTimeUtc().ToString() }));
        Assert.Contains("open in Claude Code", Refused(One()));
        File.WriteAllText(session, "{ half");
        Assert.Contains("can't tell", Refused(One()));
        File.Delete(session);
        // Left behind by one that ended.
        File.WriteAllText(Path.Combine(account.HomeDir!, "sessions", "2147483646.json"), "{ half");
        isOpen = a => a == other;
        Assert.Contains("“home”", Refused(One()));
        isOpen = _ => throw new GraftException("No answer");
        Assert.Contains("is open", Refused(One()));
        isOpen = _ => false;
        Directory.Delete(Path.Combine(account.HomeDir!, "sessions"), true);
        Assert.Contains("can't tell", Refused(One()));
        File.SetLastWriteTimeUtc(One().File, DateTime.UtcNow.AddHours(-1));
        Delete(One());
        Assert.Equal(First, Gone().Id);
    }

    [Theory]
    [InlineData(@"projects\C--work\" + First + ".jsonl")]
    [InlineData(@"file-history\" + First + @"\abc@v1")]
    public void AFileInUseStopsAllOfIt(string name)
    {
        SaveAll();
        var chat = One();
        using (new FileStream(Path.Combine(account.HomeDir!, name), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            Assert.Contains("Another program uses", Refused(chat));
        Delete(chat);
    }

    [Fact]
    public void WhatCannotBeRemovedBringsTheRestBack()
    {
        SaveAll();
        var chat = One();
        var entry = List(account, First);
        // The entries go first, then the rest, and the record of the conversation last.
        var folder = new DirectoryInfo(Path.Combine(account.HomeDir!, "projects", "C--work"));
        var me = System.Security.Principal.WindowsIdentity.GetCurrent().User!;
        var file = new FileInfo(chat.File);
        System.Security.AccessControl.FileSystemAccessRule on(System.Security.AccessControl.FileSystemRights right) => new(me, right, System.Security.AccessControl.AccessControlType.Deny);
        var (files, inside) = (file.GetAccessControl(), folder.GetAccessControl());
        files.AddAccessRule(on(System.Security.AccessControl.FileSystemRights.Delete));
        inside.AddAccessRule(on(System.Security.AccessControl.FileSystemRights.DeleteSubdirectoriesAndFiles));
        file.SetAccessControl(files);
        folder.SetAccessControl(inside);
        try { Assert.Contains("couldn't be deleted", Refused(chat)); }
        finally
        {
            files.RemoveAccessRule(on(System.Security.AccessControl.FileSystemRights.Delete));
            inside.RemoveAccessRule(on(System.Security.AccessControl.FileSystemRights.DeleteSubdirectoriesAndFiles));
            file.SetAccessControl(files);
            folder.SetAccessControl(inside);
        }
        Assert.True(File.Exists(entry));
    }

    /// As after a power cut: the notes say it began, and some files are gone.
    private Chat Interrupt(string state, Func<string, bool> isGone)
    {
        var chat = One();
        var all = new Dictionary<string, byte[]>();
        foreach (var item in new[] { account, other }.SelectMany(a => Directory.EnumerateFiles(Path.Combine(root, a.Name), "*", SearchOption.AllDirectories))) all[item] = File.ReadAllBytes(item);
        Delete(chat);
        var notes = Path.Combine(Gone().Deleted!.Place, "deletion.json");
        var json = JsonNode.Parse(File.ReadAllText(notes))!;
        json["State"] = state;
        File.WriteAllText(notes, json.ToJsonString());
        foreach (var (file, bytes) in all.Where(f => !File.Exists(f.Key) && !isGone(f.Key)))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, bytes);
        }
        return Gone();
    }

    [Theory]
    [InlineData("Removing")]
    [InlineData("Restoring")]
    public void AnInterruptedOneIsShownAndCanGoBothWays(string state)
    {
        SaveAll();
        var before = All().Where(f => f.Value != "folder").ToDictionary(f => f.Key, f => f.Value.Replace("True", "").Replace("False", ""));
        var gone = Interrupt(state, f => f.Contains("file-history") || f.Contains("local_"));
        Assert.False(gone.Deleted!.IsWhole);
        Assert.Contains("interrupted", Assert.Throws<GraftException>(() => deleted.Forget([gone])).Message);
        Assert.Empty(recycled);
        deleted.Complete(gone, [account, other]);
        Assert.DoesNotContain(All().Keys, k => k.Contains(First));
        Assert.True(Gone().Deleted!.IsWhole);

        deleted.Restore(Gone(), default);
        gone = Interrupt(state, f => f.Contains("file-history") || f.Contains("local_"));
        deleted.Restore(gone, default);
        Assert.Equal(before, All().Where(f => f.Value != "folder").ToDictionary(f => f.Key, f => f.Value.Replace("True", "").Replace("False", "")));
        Assert.Empty(deleted.List([account]));
    }

    [Fact]
    public void AnInterruptedOneThatWentOnKeepsWhatIsNewer()
    {
        SaveAll();
        var task = Write(Path.Combine(account.HomeDir!, "tasks", First, "1.json"), "open");
        var gone = Interrupt("Removing", f => f.Contains("file-history"));
        var record = Path.Combine(account.HomeDir!, "projects", "C--work", First + ".jsonl");
        File.AppendAllText(record, Record(First, "More"));
        File.WriteAllText(task, "done");
        var now = File.ReadAllText(record);
        // What was deleted of the task is nowhere else.
        var older = Path.Combine(gone.Deleted!.Place, "older");
        Assert.Contains($"The conversation is back. One of its files was written anew since and stayed as now. What was deleted of it is in {older}. Show > Deleted has it too, until you delete it for good.", Assert.Throws<GraftException>(() => deleted.Restore(gone, default)).Message);
        Assert.Equal("open", File.ReadAllText(Path.Combine(older, "tasks", First, "1.json")));
        Assert.Equal((now, "done"), (File.ReadAllText(record), File.ReadAllText(task)));
        Assert.True(File.Exists(Path.Combine(account.HomeDir!, "file-history", First, "abc@v1")));
        Assert.Equal(older, Assert.Single(deleted.List([account])).Deleted!.Older);
    }

    [Fact]
    public void ADamagedCopyIsNeverPutBack()
    {
        SaveAll();
        Delete(One());
        var gone = Gone();
        File.WriteAllText(Path.Combine(gone.Deleted!.Place, "0"), "broken");
        Assert.Contains("still has all", Assert.Throws<GraftException>(() => deleted.Restore(gone, default)).Message);
        Assert.False(File.Exists(gone.File));
        Assert.True(Directory.Exists(gone.Deleted.Place));
        Assert.DoesNotContain(All().Keys, k => k.EndsWith(".tmp"));
    }

    [Fact]
    public void NotesThatNameOtherPlacesAreNotFollowed()
    {
        Save(account, First, "One");
        Delete(One());
        var gone = Gone();
        var notes = Path.Combine(gone.Deleted!.Place, "deletion.json");
        var right = File.ReadAllText(notes);
        foreach (var (key, value) in new[] { ("From", Path.Combine(root, "elsewhere.txt")), ("Name", @"..\0") })
        {
            var json = JsonNode.Parse(right)!;
            json["Files"]![0]![key] = value;
            File.WriteAllText(notes, json.ToJsonString());
            Assert.Contains("damaged", Assert.Throws<GraftException>(() => deleted.Restore(gone, default)).Message);
        }
        Assert.False(File.Exists(Path.Combine(root, "elsewhere.txt")));
    }

    [Fact]
    public void AnotherCopyKeepsTheListAndTheFolders()
    {
        SaveAll();
        // In another account, so only the app's list is shared.
        Save(other, First, "Fix it");
        Delete(One());
        // The other account lists its own. This one would list what is gone.
        Assert.EndsWith("local_b.json", Assert.Single(All().Keys, k => k.EndsWith("local_a.json") || k.EndsWith("local_b.json")));
        Assert.DoesNotContain(All().Keys, k => k.StartsWith("work") && k.Contains(First));
        deleted.Restore(Gone(), default);
        // In another project of the same account, which uses the same folders.
        File.Delete(Save(other, First, ""));
        var twin = Save(account, First, "Fix it", "C--copy");
        File.SetLastWriteTimeUtc(twin, DateTime.UtcNow.AddDays(-1));
        Delete(One() with { File = Path.Combine(account.HomeDir!, "projects", "C--work", First + ".jsonl") });
        Assert.True(File.Exists(twin));
        Assert.Contains(All().Keys, k => k.Contains("file-history") && k.Contains(First));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AKeptCopyGoesAndComesWithIt(bool isCurrent)
    {
        SaveAll();
        // What is put back has the time of now.
        var helper = Path.Combine(account.HomeDir!, "projects", "C--work", First, "subagents", "agent-1.jsonl");
        foreach (var file in Directory.EnumerateFiles(Path.Combine(account.HomeDir!, "projects"), "*", SearchOption.AllDirectories)) File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-3));
        Assert.True(kept.Keep(One(), default));
        // As long as before, but another one.
        if (!isCurrent) File.WriteAllText(helper, "[]\n");
        Delete(One());
        Assert.DoesNotContain(kept.Merge(account, ChatFiles.List(account, default), default).Chats, c => c.Id == First);
        deleted.Restore(Gone(), default);
        Assert.Equal(isCurrent, kept.Merge(account, ChatFiles.List(account, default), default).Chats.Single(c => c.Id == First).HasCopy);
        Assert.Empty(deleted.List([account]));
    }

    [Fact]
    public void ALinkIsNeverFollowed()
    {
        SaveAll();
        var chat = One();
        var elsewhere = Path.GetDirectoryName(Write(Path.Combine(root, "elsewhere", "mine.txt"), "mine"))!;
        var link = Path.Combine(account.HomeDir!, "projects", "C--work", First, "link");
        Files.CreateJunction(link, elsewhere);
        Assert.Contains("link", Assert.Throws<GraftException>(() => Delete(chat)).Message);
        Assert.True(File.Exists(chat.File));
        Directory.Delete(link);
        Delete(chat);
        // The project became a link meanwhile.
        var project = Path.GetDirectoryName(chat.File)!;
        Files.DeleteTree(project);
        Files.CreateJunction(project, elsewhere);
        Assert.Contains("link", Assert.Throws<GraftException>(() => deleted.Restore(Gone(), default)).Message);
        Assert.Equal("mine.txt", Path.GetFileName(Assert.Single(Directory.EnumerateFileSystemEntries(elsewhere))));
    }

    [Fact]
    public void WhenTheAppOrTheAccountIsGone()
    {
        SaveAll();
        Delete(One());
        Files.DeleteTree(other.DataDir!);
        deleted.Restore(Gone(), default);
        Assert.False(Directory.Exists(other.DataDir));
        Assert.Contains(All().Keys, k => k.EndsWith("local_a.json"));
        Delete(One());
        // Still listed when OmniGraft doesn't know the account any more.
        Assert.Equal(account.Name, Assert.Single(deleted.List([])).Home.Name);
        foreach (var file in Directory.EnumerateFiles(account.HomeDir!, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
        Files.DeleteTree(account.HomeDir!);
        Assert.Contains("folder of this account is gone", Assert.Throws<GraftException>(() => deleted.Restore(Gone(), default)).Message);
        Assert.False(Directory.Exists(account.HomeDir));
        deleted.ForgetAll(other);
        Assert.Empty(recycled);
        var place = Gone().Deleted!.Place;
        deleted.ForgetAll(account);
        Assert.Equal([place], recycled);
    }

    [Fact]
    public void OnlyPlainConversationsOfClaudeCanBeDeleted()
    {
        Save(account, First, "One");
        var chat = One();
        Assert.True(DeletedChats.CanDelete(chat));
        Chat[] not = [chat with { OnlyRead = "why" }, chat with { Helper = new("a") }, chat with { Version = "1" }, chat with { IsKeptCopy = true }, chat with { Id = "..\\x" }, chat with { File = Path.Combine(root, "x.jsonl") },
            chat with { Home = account with { IsPlace = true } }, chat with { Home = account with { LimitsOnly = true } }, chat with { Home = account with { IsExport = true } }, chat with { Home = account with { Provider = Provider.ChatGpt } }, chat with { Home = account with { Provider = Provider.Antigravity } }, chat with { File = @"\\wsl$\Ubuntu\home\me\.claude\projects\a\b.jsonl", Home = account with { HomeDir = @"\\wsl$\Ubuntu\home\me\.claude" } }];
        Assert.All(not, c => { Assert.False(DeletedChats.CanDelete(c)); Assert.Throws<GraftException>(() => Delete(c)); });
        Assert.True(File.Exists(chat.File));
    }

    [Fact]
    public void OneThatFailsDoesNotStopTheOthersAndGoesOnIsTold()
    {
        var shared = JsonSerializer.Serialize(new { type = "system", subtype = "compact_boundary", uuid = "cut", timestamp = "2020-05-14T11:00:00Z", cwd = @"C:\work" }) + "\n";
        var (one, two) = (Save(account, First, "One"), Path.Combine(account.HomeDir!, "projects", "C--work", Second + ".jsonl"));
        File.AppendAllText(one, shared);
        File.WriteAllText(two, shared + Record(Second, "Two"));
        var chats = ChatFiles.List(account, default).Chats;
        Assert.Contains("lose its beginning", Assert.Single(deleted.Notes([chats.Single(c => c.Id == First)], default)));
        Assert.Empty(deleted.Notes([chats.Single(c => c.Id == Second)], default));
        Assert.Empty(deleted.Notes(chats, default));
        using (new FileStream(one, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            Assert.EndsWith("1 other was deleted.", Assert.Throws<GraftException>(() => deleted.DeleteAll(chats, [account], default)).Message);
        Assert.Equal((true, false), (File.Exists(one), File.Exists(two)));
        Assert.Equal(1, deleted.RestoreAll([Gone()], default));
    }

    [Fact]
    public void OneThatWasContinuedAfterAnInterruptionKeepsWhatIsNew()
    {
        SaveAll();
        var before = All();
        var gone = Interrupt("Removing", f => f.Contains("file-history") || f.Contains("local_"));
        File.AppendAllText(gone.File, Record(First, "And more"));
        Assert.Contains("Restore it instead", Assert.Throws<GraftException>(() => deleted.Complete(gone, [account, other])).Message);
        deleted.Restore(gone, default);
        Assert.Contains("And more", File.ReadAllText(gone.File));
        Assert.Equal(before.Keys.Order(), All().Keys.Order());
        Assert.Empty(deleted.List([account]));
    }

    [Fact]
    public void AnInterruptedOneIsNotFinishedWhileItIsOpen()
    {
        SaveAll();
        var gone = Interrupt("Removing", f => f.Contains("file-history"));
        using var me = Process.GetCurrentProcess();
        var session = Write(Path.Combine(account.HomeDir!, "sessions", $"{me.Id}.json"), JsonSerializer.Serialize(new { pid = me.Id, sessionId = First, procStart = me.StartTime.ToFileTimeUtc().ToString() }));
        Assert.Contains("open in Claude Code", Assert.Throws<GraftException>(() => deleted.Complete(gone, [account, other])).Message);
        File.Delete(session);
        isOpen = a => a == other;
        Assert.Contains("“home”", Assert.Throws<GraftException>(() => deleted.Complete(gone, [account, other])).Message);
        Assert.True(File.Exists(gone.File));
        isOpen = _ => false;
        Assert.Equal(1, deleted.CompleteAll([gone], [account, other]));
    }

    [Fact]
    public void ACopyWithoutItsWholeNameIsFoundWhenItIsTheOnlyOne()
    {
        SaveAll();
        var before = All();
        Delete(One());
        var place = Gone().Deleted!.Place;
        // The power went before the disk had the new name of the folder.
        Directory.Move(place, place + ".tmp");
        Directory.SetLastWriteTimeUtc(place + ".tmp", DateTime.UtcNow.AddDays(-3));
        deleted.Restore(Gone(), default);
        Assert.Equal(before, All());
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(root, "own", "deleted")));

        // One that nobody needs goes after a day.
        var left = Path.Combine(root, "own", "deleted", "abc.tmp");
        Write(Path.Combine(left, "0"), "half");
        Assert.Empty(deleted.List([account]));
        Assert.True(Directory.Exists(left));
        Directory.SetLastWriteTimeUtc(left, DateTime.UtcNow.AddDays(-2));
        Assert.Empty(deleted.List([account]));
        Assert.False(Directory.Exists(left));
    }

    [Fact]
    public void AFileWithTheLongestNameComesBackAndHalfOnesGo()
    {
        Save(account, First, "One");
        var name = new string('n', 240) + ".txt";
        var file = Write(@"\\?\" + Path.Combine(account.HomeDir!, "uploads", First, name), "long");
        Delete(One());
        Assert.False(File.Exists(file));
        var half = Write(Path.Combine(account.HomeDir!, "projects", "C--work", "omnigraft-12345678.tmp"), "ha");
        deleted.Restore(Gone(), default);
        Assert.Equal("long", File.ReadAllText(file));
        Assert.False(File.Exists(half));
    }

    [Fact]
    public void NotesWithNothingInThemStopNoOther()
    {
        Save(account, First, "One");
        Save(account, Second, "Two");
        Delete(One());
        var notes = Path.Combine(Gone().Deleted!.Place, "deletion.json");
        Delete(One(Second));
        var right = File.ReadAllText(notes);
        foreach (var (key, value) in new[] { ("Files", "[null]"), ("Home", "\"\""), ("Folders", "[null]") })
        {
            var json = JsonNode.Parse(right)!;
            json[key] = JsonNode.Parse(value);
            File.WriteAllText(notes, json.ToJsonString());
            Assert.Equal(Second, Gone().Id);
        }
    }

    [Fact]
    public void WhatTheBinRefusesIsCountedAndTold()
    {
        Save(account, First, "One");
        Save(account, Second, "Two");
        Assert.Equal(2, deleted.DeleteAll([One(), One(Second)], [account], default));
        var all = deleted.List([account]);
        var count = 0;
        var full = new DeletedChats(Path.Combine(root, "own"), kept, p => { if (count++ > 0) throw new IOException("The bin is full."); Directory.Delete(p, true); }, _ => false);
        var said = Assert.Throws<GraftException>(() => full.Forget(all)).Message;
        Assert.True(said.Contains("The bin is full.") && said.EndsWith("1 other was moved to the Recycle Bin."), said);
        Assert.Contains("The account is removed", Assert.Throws<GraftException>(() => full.ForgetAll(account)).Message);
        Assert.Single(deleted.List([account]));
    }

    [Fact]
    public void ANewerKeptCopyDoesNotStopARestore()
    {
        SaveAll();
        Assert.True(kept.Keep(One(), default));
        Delete(One());
        var twin = Save(account, First, "Twin", "C--copy");
        Assert.True(kept.Keep(One(), default));
        File.Delete(twin);
        var full = new KeptChats(Path.Combine(root, "own"), _ => throw new IOException("The bin is off."));
        Assert.Contains("The conversation is back", Assert.Throws<GraftException>(() => new DeletedChats(Path.Combine(root, "own"), full, recycled.Add, _ => false).Restore(Gone(), default)).Message);
        Assert.True(File.Exists(One().File));
        Assert.Empty(deleted.List([account]));
    }

    [Fact]
    public void FoldersThatTwoRecordsShareComeBackWithEither()
    {
        SaveAll();
        Save(account, First, "Fix it", "C--copy");
        var before = All();
        Chat In(string project) => One() with { File = Path.Combine(account.HomeDir!, "projects", project, First + ".jsonl") };
        var (one, two) = (In("C--work"), In("C--copy"));
        Delete(one);
        Delete(two);
        deleted.Restore(deleted.List([account]).Single(c => c.File == one.File), default);
        Assert.Contains(All().Keys, k => k.Contains("file-history") && k.Contains(First));
        deleted.Restore(Gone(), default);
        Assert.Equal(before.Where(f => f.Value != "folder"), All().Where(f => f.Value != "folder"));
    }

    [Fact]
    public void TokensAreNotCountedTwiceAfterARestore()
    {
        Write(Path.Combine(account.HomeDir!, "projects", "C--work", First + ".jsonl"), JsonSerializer.Serialize(new
        { type = "assistant", uuid = "u", requestId = "r", timestamp = DateTime.UtcNow.AddDays(-1).ToString("o"), sessionId = First, cwd = @"C:\work", message = new { id = "m", role = "assistant", model = "claude-opus-5-6", content = "x", usage = new { input_tokens = 100, output_tokens = 20 } } }) + "\n");
        var log = new TokenLog(Path.Combine(root, "own"));
        long Count() => log.Update(account, new Progress<double>(), default).Uses.Sum(u => u.Input + u.Output);
        Assert.Equal(120, Count());
        Delete(One());
        Assert.Equal(120, Count());
        deleted.Restore(Gone(), default);
        Assert.Equal(120, Count());
    }
}
