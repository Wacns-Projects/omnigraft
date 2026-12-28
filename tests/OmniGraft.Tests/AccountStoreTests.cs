using System.Text.Json;
using System.Text.Json.Nodes;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class AccountStoreTests : IDisposable
{
    private readonly ScratchFolder _temp = new();
    private readonly AccountStore _store;
    public AccountStoreTests() => _store = new(_temp.At("store 100% é"));
    public void Dispose() => _temp.Dispose();

    private string ListFile => Path.Combine(_store.Root, "accounts.json");
    private string Profile(string provider, string name) => Path.Combine(_store.Root, "profiles", provider, name);

    private void Edit(int index, string property, string value)
    {
        var list = JsonNode.Parse(File.ReadAllText(ListFile))!;
        list[index]![property] = value;
        File.WriteAllText(ListFile, list.ToJsonString());
    }

    [Fact]
    public void AnEmptyStoreHasOnlyDefaultsAndWritesNothing()
    {
        Assert.Equal(Enum.GetValues<Provider>(), _store.All().Select(a => a.Provider));
        Assert.All(_store.All(), a => Assert.True(a.IsDefault));
        Assert.False(Path.Exists(_store.Root));
    }

    [Fact]
    public void DetailsStayWithTheAccountAndTheDefaultHasThemToo()
    {
        _store.Add(Provider.Claude, "work");
        _store.Describe(Provider.Claude, "WORK", "  Client \r\n A ", new string('n', 300), true, "command");
        _store.Describe(Provider.ChatGpt, "default", "Mine", " ", false, "app");
        _store.Describe(Provider.Claude, "default", null, null, false, "app");
        _store.Rename(Provider.Claude, "work", "job");
        var again = new AccountStore(_store.Root);
        var job = again.Find(Provider.Claude, "job");
        Assert.Equal(("Client A", 200, true, "command"), (job.Group, job.Note!.Length, job.Paused, job.ReadFrom));
        var own = again.Find(Provider.ChatGpt, "default");
        Assert.True(own.IsDefault);
        Assert.Equal(("Mine", null, false), (own.Group, own.Note, own.Paused));
        // Only Claude has two sign-ins to choose from.
        Assert.Null(own.ReadFrom);
        Assert.Equal((null, "app"), (again.Find(Provider.Claude, "default").Group, again.Find(Provider.Claude, "default").ReadFrom));
        // A word from a newer version neither hides the accounts nor is saved again.
        File.WriteAllText(Path.Combine(_store.Root, "accounts.json"), File.ReadAllText(Path.Combine(_store.Root, "accounts.json")).Replace("\"command\"", "\"browser\""));
        Assert.Equal("browser", again.Find(Provider.Claude, "job").ReadFrom);
        Assert.Null(again.Describe(Provider.Claude, "job", null, null, false, "browser").ReadFrom);
        File.WriteAllText(Path.Combine(_store.Root, "defaults.json"), "[null, oops");
        Assert.Equal(6, again.All().Count);
    }

    [Fact]
    public void AnAccountIsPutBesideAnotherOneOfItsApp()
    {
        foreach (var name in new[] { "a", "b", "c" }) { _store.Add(Provider.Claude, name); _store.Add(Provider.ChatGpt, name + "2"); }
        string Order(Provider app) => string.Join(",", new AccountStore(_store.Root).All().Where(a => a.Provider == app).Select(a => a.Name));
        _store.Move(Provider.Claude, "c", "a", after: false);
        Assert.Equal("default,c,a,b", Order(Provider.Claude), ignoreCase: true);
        _store.Move(Provider.Claude, "c", "b", after: true);
        Assert.Equal("default,a,b,c", Order(Provider.Claude), ignoreCase: true);
        // The app's own account stays first.
        _store.Move(Provider.Claude, "b", "default", after: false);
        Assert.Equal("default,b,a,c", Order(Provider.Claude), ignoreCase: true);
        _store.Move(Provider.Claude, "b", "B", after: true);
        Assert.Equal("default,b,a,c", Order(Provider.Claude), ignoreCase: true);
        Assert.Equal("default,a2,b2,c2", Order(Provider.ChatGpt), ignoreCase: true);
        Assert.Throws<GraftException>(() => _store.Move(Provider.Claude, "default", "a", after: false));
        // One of another app, or one that was removed meanwhile, is no place.
        Assert.Throws<GraftException>(() => _store.Move(Provider.Claude, "a", "a2", after: false));
        Assert.Equal("default,b,a,c", Order(Provider.Claude), ignoreCase: true);
    }

    [Fact]
    public void AListFromBeforeDetailsExistedStillLoadsAndSavesNoEmptyOnes()
    {
        _store.Add(Provider.Claude, "work");
        Assert.DoesNotContain("Group", File.ReadAllText(ListFile));
        Assert.DoesNotContain("Paused", File.ReadAllText(ListFile));
        Assert.Null(_store.Find(Provider.Claude, "work").Note);
    }

    [Fact]
    public void AddMakesFoldersAndIsSeenByAnotherStore()
    {
        var added = _store.Add(Provider.ChatGpt, " work ");
        Assert.Equal("work", added.Name);
        Assert.Equal(Path.Combine(Profile("chatgpt", "work"), "data"), added.DataDir);
        Assert.Equal(Path.Combine(Profile("chatgpt", "work"), "home"), added.HomeDir);
        Assert.True(Directory.Exists(added.DataDir));
        Assert.True(Directory.Exists(added.HomeDir));
        Assert.Equal(added, new AccountStore(_store.Root).Find(Provider.ChatGpt, "WORK"));
        Assert.Throws<GraftException>(() => _store.Find(Provider.Claude, "work"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("-work")]
    [InlineData("a b")]
    [InlineData("a.b")]
    [InlineData("..")]
    [InlineData(@"..\x")]
    [InlineData("a/b")]
    [InlineData("a:b")]
    [InlineData("é")]
    [InlineData("%TEMP%")]
    [InlineData("a\"b")]
    [InlineData("12345678901234567890123456789012345678901")]
    [InlineData("Default")]
    [InlineData("CON")]
    [InlineData("nul")]
    [InlineData("com1")]
    [InlineData("LPT9")]
    public void RefusesNamesThatCannotBeUsed(string name)
    {
        _store.Add(Provider.Claude, "work");
        var before = File.ReadAllBytes(ListFile);
        Assert.Throws<GraftException>(() => _store.Add(Provider.Claude, name));
        Assert.Throws<GraftException>(() => _store.Import(Provider.Claude, name, _temp.Folder("other")));
        Assert.Throws<GraftException>(() => _store.Rename(Provider.Claude, "work", name));
        Assert.Equal(before, File.ReadAllBytes(ListFile));
    }

    [Fact]
    public void NamesAreUniquePerAppWhateverTheirCase()
    {
        _store.Add(Provider.Claude, "work");
        Assert.Throws<GraftException>(() => _store.Add(Provider.Claude, "WORK"));
        _store.Add(Provider.Antigravity, "work");
        _store.Add(Provider.Claude, "home");
        Assert.Throws<GraftException>(() => _store.Rename(Provider.Claude, "home", "Work"));
    }

    [Fact]
    public void RenameKeepsTheFoldersAndThePlaceInTheList()
    {
        var old = _store.Add(Provider.Claude, "work");
        _store.Add(Provider.Claude, "second");
        Assert.Equal(old with { Name = "Work" }, _store.Rename(Provider.Claude, "work", "Work"));
        Assert.Equal(old with { Name = "office" }, _store.Rename(Provider.Claude, "WORK", "office"));
        Assert.Equal(["office", "second"], _store.Saved().Select(a => a.Name));
    }

    [Fact]
    public void TheDefaultAccountCannotBeChanged()
    {
        Assert.Throws<GraftException>(() => _store.Remove(Provider.Claude, "Default", true));
        Assert.Throws<GraftException>(() => _store.Rename(Provider.Claude, "default", "x"));
        Assert.Throws<GraftException>(() => _store.Remove(Provider.Claude, "missing", true));
    }

    [Fact]
    public void ARemovedAccountsFolderIsNeverReused()
    {
        var first = _store.Add(Provider.Claude, "work");
        File.WriteAllText(Path.Combine(first.HomeDir!, "login"), "old");
        _store.Remove(Provider.Claude, "work", deleteData: false);
        Assert.True(File.Exists(Path.Combine(first.HomeDir!, "login")));

        var second = _store.Add(Provider.Claude, "Work");
        Assert.Equal(Profile("claude", "Work-2"), Path.GetDirectoryName(second.DataDir));
        Assert.Empty(Directory.GetFileSystemEntries(second.HomeDir!));
        Assert.Equal(Profile("claude", "work-2-2"), Path.GetDirectoryName(_store.Add(Provider.Claude, "work-2").DataDir));
    }

    [Fact]
    public void ANewAccountNeverSharesAFolderAnotherStillUses()
    {
        var old = _store.Add(Provider.Claude, "work");
        _store.Rename(Provider.Claude, "work", "office");
        Directory.Delete(Profile("claude", "work"), recursive: true);
        Assert.NotEqual(old.DataDir, _store.Add(Provider.Claude, "work").DataDir);
    }

    [Fact]
    public void RemovingWithItsFilesDeletesOnlyThatAccount()
    {
        var work = _store.Add(Provider.Claude, "work");
        var other = _store.Add(Provider.Claude, "work-other");
        File.WriteAllText(Path.Combine(work.DataDir!, "x"), "");
        _store.Remove(Provider.Claude, "work", deleteData: true);
        Assert.False(Path.Exists(Profile("claude", "work")));
        Assert.True(Directory.Exists(other.DataDir));
        Assert.Equal([other], _store.Saved());
        Assert.Equal(work.DataDir, _store.Add(Provider.Claude, "work").DataDir);
    }

    [Fact]
    public void OneWhoseConversationAnotherAccountHasOpenKeepsItsFiles()
    {
        const string id = "00000000-0000-4000-8000-000000000001";
        var (work, other) = (_store.Add(Provider.Claude, "work"), _store.Add(Provider.Claude, "other"));
        var record = Path.Combine(Directory.CreateDirectory(Path.Combine(work.HomeDir!, "projects", "p")).FullName, id + ".jsonl");
        File.WriteAllText(record, "");
        using var me = System.Diagnostics.Process.GetCurrentProcess();
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(other.HomeDir!, "sessions")).FullName, "1.json"), $$"""{"pid":{{me.Id}},"sessionId":"{{id}}","procStart":"{{me.StartTime.ToFileTimeUtc()}}"}""");
        Assert.Contains("as 'other'", Assert.Throws<GraftException>(() => _store.Remove(Provider.Claude, "work", deleteData: true)).Message);
        Assert.True(File.Exists(record));
        Assert.Equal(2, _store.Saved().Count);
    }

    [Fact]
    public void ItsFilesStayWhenASessionOfAnotherAccountCannotBeRead()
    {
        var (work, other) = (_store.Add(Provider.Claude, "work"), _store.Add(Provider.Claude, "other"));
        var record = Path.Combine(Directory.CreateDirectory(Path.Combine(work.HomeDir!, "projects", "p")).FullName, "00000000-0000-4000-8000-000000000001.jsonl");
        File.WriteAllText(record, "");
        // Its name is the number of a program that runs.
        var session = Path.Combine(Directory.CreateDirectory(Path.Combine(other.HomeDir!, "sessions")).FullName, $"{Environment.ProcessId}.json");
        File.WriteAllText(session, "{");
        Assert.Contains("may be open in Claude Code as 'other'", Assert.Throws<GraftException>(() => _store.Remove(Provider.Claude, "work", deleteData: true)).Message);
        Assert.True(File.Exists(record));
        Assert.Equal(2, _store.Saved().Count);
        File.Delete(session);
        _store.Remove(Provider.Claude, "work", deleteData: true);
        Assert.False(File.Exists(record));
    }

    [Fact]
    public void FilesThePersonPutBesideAProfileStay()
    {
        var work = _store.Add(Provider.Claude, "work");
        var note = Path.Combine(Path.GetDirectoryName(work.DataDir!)!, "note.txt");
        File.WriteAllText(note, "mine");
        _store.Remove(Provider.Claude, "work", deleteData: true);
        Assert.True(File.Exists(note));
    }

    [Fact]
    public void AnImportedFolderIsNeverDeleted()
    {
        var file = _temp.File("theirs", "other tool", "login");
        var account = _store.Import(Provider.Claude, "work", _temp.At("other tool") + @"\");
        Assert.True(account.Imported);
        Assert.Equal(_temp.At("other tool"), account.DataDir);
        Assert.Throws<GraftException>(() => _store.Import(Provider.Claude, "again", _temp.At("OTHER TOOL")));

        _store.Remove(Provider.Claude, "work", deleteData: true);
        Assert.Equal("theirs", File.ReadAllText(file));
        Assert.False(Path.Exists(account.HomeDir));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not there")]
    public void RefusesToImportAFolderThatIsNotThere(string folder)
    {
        Assert.Throws<GraftException>(() => _store.Import(Provider.Claude, "work", folder.Length == 0 ? "" : _temp.At(folder)));
        Assert.Empty(_store.Saved());
    }

    public static TheoryData<string> Unreadable => new()
    {
        "", " ", "null", "{}", "[null]", "[{}]", "[", "\0\0\0\0",
        """[{"Provider":"Claude","Name":"work","DataDir":null,"HomeDir":"C:\\x"}]""",
        """[{"Provider":"Claude","Name":"work","DataDir":"","HomeDir":"C:\\x"}]""",
        """[{"Provider":"Claude","Name":"work","DataDir":"data","HomeDir":"C:\\x"}]""",
        """[{"Provider":"Claude","Name":"work","DataDir":"C:\\x","HomeDir":"\\x"}]""",
        """[{"Provider":"Claude","Name":"work","DataDir":"C:\\x\u0000","HomeDir":"C:\\x"}]""",
        """[{"Provider":"Claude","Name":"..\\..\\x","DataDir":"C:\\x","HomeDir":"C:\\x"}]""",
        """[{"Provider":"Claude","Name":"default","DataDir":"C:\\x","HomeDir":"C:\\x"}]""",
        """[{"Provider":7,"Name":"work","DataDir":"C:\\x","HomeDir":"C:\\x"}]""",
        """[{"Provider":"Other","Name":"work","DataDir":"C:\\x","HomeDir":"C:\\x"}]""",
    };

    [Theory, MemberData(nameof(Unreadable))]
    public void AnUnreadableListStopsEveryChange(string text)
    {
        var folder = _temp.Folder("other");
        Directory.CreateDirectory(_store.Root);
        File.WriteAllText(ListFile, text);
        var before = File.ReadAllBytes(ListFile);

        Assert.ThrowsAny<GraftException>(() => _store.All());
        Assert.ThrowsAny<GraftException>(() => _store.Add(Provider.Claude, "new"));
        Assert.ThrowsAny<GraftException>(() => _store.Import(Provider.Claude, "new", folder));
        Assert.ThrowsAny<GraftException>(() => _store.Rename(Provider.Claude, "work", "new"));
        Assert.ThrowsAny<GraftException>(() => _store.Remove(Provider.Claude, "work", true));

        Assert.Equal(before, File.ReadAllBytes(ListFile));
        Assert.False(Path.Exists(Path.Combine(_store.Root, "profiles")));
    }

    [Fact]
    public void AListWithBrokenTextStopsEveryChange()
    {
        _temp.Folder("été");
        _store.Import(Provider.Claude, "work", _temp.At("été"));
        // The same list saved in an old single-byte encoding.
        var text = JsonNode.Parse(File.ReadAllText(ListFile))!.ToJsonString(
            new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        File.WriteAllText(ListFile, text, System.Text.Encoding.Latin1);
        var before = File.ReadAllBytes(ListFile);
        Assert.ThrowsAny<GraftException>(() => _store.Add(Provider.Claude, "new"));
        Assert.Equal(before, File.ReadAllBytes(ListFile));
    }

    [Fact]
    public void AListSavedByNotepadStillReads()
    {
        _store.Add(Provider.Claude, "work");
        File.WriteAllText(ListFile, File.ReadAllText(ListFile), new System.Text.UTF8Encoding(true));
        Assert.Equal("work", Assert.Single(_store.Saved()).Name);
    }

    [Theory]
    [InlineData("DataDir", @"outside")]
    [InlineData("HomeDir", @"outside")]
    [InlineData("DataDir", @"store 100% é\profiles\claude\work\..\..\..\..\outside")]
    [InlineData("HomeDir", @"store 100% é\profiles\claude\work\..\..\..\..\outside")]
    [InlineData("DataDir", @"store 100% é\profiles-other")]
    [InlineData("DataDir", @"store 100% é\profiles")]
    [InlineData("HomeDir", @"store 100% é\profiles\claude")]
    [InlineData("DataDir", @"store 100% é\profiles\claude\second")]
    [InlineData("DataDir", @"store 100% é\profiles\claude\second\data")]
    [InlineData("HomeDir", @"store 100% é\profiles\claude\second\home")]
    [InlineData("HomeDir", @"store 100% é\profiles\chatgpt\third\home")]
    public void AChangedListCannotCauseADeletionElsewhere(string property, string target)
    {
        var work = _store.Add(Provider.Claude, "work");
        _store.Add(Provider.Claude, "second");
        _store.Add(Provider.ChatGpt, "third");
        var place = Path.GetFullPath(_temp.At(target));
        Directory.CreateDirectory(place);
        var kept = Path.Combine(place, "file.txt");
        File.WriteAllText(kept, "keep me");
        var own = Path.Combine((property == "DataDir" ? work.HomeDir : work.DataDir)!, "login");
        File.WriteAllText(own, "");
        Edit(0, property, _temp.At(target));

        Assert.Throws<GraftException>(() => _store.Remove(Provider.Claude, "work", deleteData: true));

        Assert.True(File.Exists(kept));
        Assert.True(File.Exists(own)); // Refused before anything was deleted.
        Assert.Equal(3, _store.Saved().Count);
        _store.Remove(Provider.Claude, "work", deleteData: false);
        Assert.True(File.Exists(kept));
    }

    [Theory]
    [InlineData("")]
    [InlineData("claude")]
    [InlineData(@"claude\work")]
    public void ALinkAboveTheProfileIsNotFollowed(string linked)
    {
        _store.Add(Provider.Claude, "work");
        var link = Path.TrimEndingDirectorySeparator(Path.Combine(_store.Root, "profiles", linked));
        Directory.Move(link, _temp.At("outside"));
        Files.CreateJunction(link, _temp.At("outside"));
        var data = Path.Combine(Profile("claude", "work"), "data");
        File.WriteAllText(Path.Combine(data, "file.txt"), "keep me");

        Assert.Throws<GraftException>(() => _store.Remove(Provider.Claude, "work", deleteData: true));
        Assert.Equal("keep me", File.ReadAllText(Path.Combine(data, "file.txt")));
        Assert.Single(_store.Saved());
    }

    [Fact]
    public void ALinkInPlaceOfTheFolderIsDroppedAndItsTargetKept()
    {
        var work = _store.Add(Provider.Claude, "work");
        var kept = _temp.File("keep me", "outside", "file.txt");
        Directory.Delete(work.DataDir!);
        Files.CreateJunction(work.DataDir!, _temp.At("outside"));
        _store.Remove(Provider.Claude, "work", deleteData: true);
        Assert.Equal("keep me", File.ReadAllText(kept));
        Assert.False(Path.Exists(Profile("claude", "work")));
    }

    [Fact]
    public void AStoreFolderThatIsItselfALinkWorks()
    {
        Files.CreateJunction(_temp.At("link"), _temp.Folder("real"));
        var store = new AccountStore(_temp.At("link"));
        store.Add(Provider.Claude, "work");
        store.Remove(Provider.Claude, "work", deleteData: true);
        Assert.False(Path.Exists(_temp.At("real", "profiles", "claude", "work")));
    }

    [Fact]
    public void RemovingAnAntigravityAccountKeepsTheRealHomeFolder()
    {
        foreach (var folder in Launcher.SharedHomeFolders) _temp.File(folder, "real home", folder, "sub", "file.txt");
        var account = _store.Add(Provider.Antigravity, "work");
        Launcher.Prepare(account, _temp.At("real home"));
        Assert.True(File.Exists(Path.Combine(account.HomeDir!, ".ssh", "sub", "file.txt")));

        _store.Remove(Provider.Antigravity, "work", deleteData: true);

        Assert.False(Path.Exists(Profile("antigravity", "work")));
        Assert.All(Launcher.SharedHomeFolders,
            folder => Assert.Equal(folder, File.ReadAllText(_temp.At("real home", folder, "sub", "file.txt"))));
    }

    [Fact]
    public void AProfileInUseStaysInTheListWithAPlainMessage()
    {
        var work = _store.Add(Provider.Claude, "work");
        var login = Path.Combine(work.DataDir!, "login");
        File.WriteAllText(login, "saved");
        // In the folder that is dealt with last, and shared as SQLite does.
        var file = Path.Combine(work.HomeDir!, "sub", "state.db");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using (new FileStream(file, FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
            Assert.Contains("nothing was deleted", Assert.Throws<GraftException>(() => _store.Remove(Provider.Claude, "work", deleteData: true)).Message);
        Assert.Single(_store.Saved());
        Assert.Equal("saved", File.ReadAllText(login));
        Assert.True(File.Exists(file));
        // Left by a removal that was interrupted.
        Directory.CreateDirectory(work.DataDir + ".removing");
        _store.Remove(Provider.Claude, "work", deleteData: true);
        Assert.Empty(_store.Saved());
        Assert.False(Path.Exists(Profile("claude", "work")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnOpenAppsAccountIsNotRemoved(bool deleteData)
    {
        var work = _store.Add(Provider.ChatGpt, "work");
        var lockfile = Path.Combine(work.DataDir!, "lockfile");
        // Opened the way Chromium does.
        using (new FileStream(lockfile, FileMode.Create, FileAccess.Write, FileShare.Read, 1, FileOptions.DeleteOnClose))
            Assert.Contains("is open", Assert.Throws<GraftException>(() => _store.Remove(Provider.ChatGpt, "work", deleteData)).Message);
        Assert.True(Directory.Exists(work.HomeDir));
        File.WriteAllText(lockfile, ""); // Left behind by a crash.
        _store.Remove(Provider.ChatGpt, "work", deleteData);
        Assert.Empty(_store.Saved());
    }

    /// Seen on GitHub's PC: while one program replaced the list, another was told that it isn't there, and had no accounts.
    [Theory]
    [InlineData("accounts.json")]
    [InlineData("defaults.json")]
    [InlineData("tags.json")]
    public void AFileThatIsAwayForAMomentIsWaitedFor(string name)
    {
        _store.Add(Provider.Claude, "work");
        _store.Describe(Provider.Claude, "work", "Client", null, false, null, ["Paris"]);
        _store.Describe(Provider.Claude, Account.DefaultName, "Home", null, false, null, ["Berlin"]);
        var before = _store.All();
        var file = Path.Combine(_store.Root, name);
        File.Move(file, file + ".away");
        // Back at the third wait for it, and not after a time: another thread can come later than the half second on a full PC.
        var waits = 0;
        Files.Awaited.Value = path => { if (path == file && ++waits == 3) File.Move(file + ".away", file); };
        try { Assert.Equal(before, _store.All()); }
        finally { Files.Awaited.Value = null; }
        Assert.Equal(3, waits);
        File.Delete(Path.Combine(_store.Root, "accounts.json"));
        Assert.Empty(_store.Saved()); // Really gone.
    }

    /// Seen on GitHub's PC: one that asked early waited more than ten seconds, because others who had just finished went first again and again.
    [Fact]
    public async Task WhoeverAsksFirstGoesFirst()
    {
        using var done = new CancellationTokenSource();
        var others = 0;
        var busy = Task.Factory.StartNew(() =>
        {
            for (var i = 0; !done.IsCancellationRequested; i++)
            {
                _store.Add(Provider.Claude, $"a{i}");
                Interlocked.Increment(ref others);
            }
        }, TaskCreationOptions.LongRunning);
        // Counted from the moment it has asked, as on a full PC much can happen before.
        var before = new int[8];
        for (var i = 0; i < before.Length; i++)
        {
            for (var at = Volatile.Read(ref others); Volatile.Read(ref others) == at && !busy.IsCompleted;) Thread.Yield();
            AccountStore.Asked.Value = () => before[i] = Volatile.Read(ref others);
            try { new AccountStore(_store.Root).Add(Provider.Claude, $"b{i}"); }
            finally { AccountStore.Asked.Value = null; }
        }
        done.Cancel();
        await busy;
        // The list is in the order of the turns. Only the one that was at it, or had just ended and wasn't counted yet, may come before.
        var names = _store.Saved().Select(a => a.Name).ToList();
        for (var i = 0; i < before.Length; i++)
            Assert.InRange(names.Take(names.IndexOf($"b{i}")).Count(n => n[0] == 'a') - before[i], 0, 1);
    }

    /// Readers that follow each other without a gap once kept a change waiting for seconds, and those behind it until they gave up.
    [Fact]
    public void AChangeNeedsNoMomentInWhichNobodyReadsTheList()
    {
        _store.Add(Provider.Claude, "a");
        var file = Path.Combine(_store.Root, "accounts.json");
        using var reading = Files.OpenToRead(file);
        var waited = System.Diagnostics.Stopwatch.StartNew();
        _store.Add(Provider.Claude, "b");
        Assert.True(waited.Elapsed < TimeSpan.FromSeconds(1.5), $"{waited.Elapsed}");
        Assert.Equal(["a", "b"], _store.Saved().Select(a => a.Name));
        // Whoever was reading still has the whole of the old one.
        Assert.Single(System.Text.Json.JsonDocument.Parse(new StreamReader(reading).ReadToEnd()).RootElement.EnumerateArray());
        Assert.Empty(Directory.GetFiles(_store.Root, "*.tmp"));
    }

    [Fact]
    public async Task ManyWritersAndReadersLoseNothing()
    {
        const int threads = 6, each = 8;
        using var done = new CancellationTokenSource();
        var reader = Task.Factory.StartNew(() =>
        {
            var last = 0;
            while (!done.IsCancellationRequested)
            {
                var count = new AccountStore(_store.Root).All().Count;
                Assert.True(count >= last);
                last = count;
            }
        }, TaskCreationOptions.LongRunning);
        var writers = Enumerable.Range(0, threads).Select(t => Task.Factory.StartNew(() =>
        {
            var store = t % 2 == 0 ? _store : new AccountStore(_store.Root);
            for (var i = 0; i < each; i++) store.Add(Provider.Claude, $"a{t}-{i}");
        }, TaskCreationOptions.LongRunning)).ToArray();
        try { await Task.WhenAll(writers); }
        finally { done.Cancel(); }
        await reader;

        var saved = _store.Saved();
        Assert.Equal(threads * each, saved.Count);
        Assert.Equal(threads * each, saved.Select(a => a.DataDir).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Empty(Directory.GetFiles(_store.Root, "*.tmp"));
    }

    [Fact]
    public void OnlyOneOfSeveralEqualNamesIsAdded()
    {
        var results = new bool[6];
        Parallel.For(0, results.Length, i =>
        {
            try { new AccountStore(_store.Root).Add(Provider.Claude, "same"); results[i] = true; }
            catch (GraftException) { }
        });
        Assert.Single(results, r => r);
        Assert.Single(_store.Saved());
    }
}
