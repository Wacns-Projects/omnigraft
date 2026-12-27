using System.Diagnostics;
using System.Text;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// The person's real PATH is never read for writing, and never written: only this one is.
internal sealed class MadeUpPath : IUserPath
{
    public (string Text, bool Expands)? Value { get; set; }
    public string Machine { get; set; } = "";
    public int Writes { get; private set; }
    public bool Fails { get; set; }
    public (string Text, bool Expands)? Read() => Value;
    public void Write((string Text, bool Expands)? value) => (Value, Writes) = Fails ? throw new UnauthorizedAccessException() : (value, Writes + 1);
    public string Searched => Machine + ";" + Value?.Text;
}

public sealed class ShortCommandsTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    private readonly MadeUpPath path = new() { Value = (@"%USERPROFILE%\bin;C:\Some Tools\;;", true) };
    private readonly AccountStore store;
    private readonly ShortCommands shorts;
    private readonly Account work;
    private readonly string program;

    public ShortCommandsTests()
    {
        store = new(temp.At("store")) { UserPath = path };
        shorts = new(store);
        work = store.Add(Provider.Claude, "work");
        program = temp.File("the program", "app", "omnigraft.exe");
    }
    public void Dispose() => temp.Dispose();

    private string FileOf(string word) => Path.Combine(shorts.Folder, word + ".exe");
    private void Refuses(string word, string why) => Assert.Contains(why, Assert.Throws<GraftException>(() => shorts.Set(work, word, program)).Message);

    [Fact]
    public void NothingIsMadeByItself()
    {
        shorts.Refresh(program);
        shorts.RemoveAll(program);
        var look = shorts.Look(work);
        Assert.Equal(("", "claude-work", false), (look.Word, look.Suggested, look.IsFound));
        Assert.False(Directory.Exists(shorts.Folder));
        Assert.Equal(0, path.Writes);
    }

    [Fact]
    public void MakingOneLeavesThePathAloneUntilThePersonAgrees()
    {
        Assert.Equal("claude-work", shorts.Set(work, " Claude-Work ", program));
        Assert.Equal("the program", File.ReadAllText(FileOf("claude-work")));
        Assert.Equal([FileOf("claude-work")], Directory.GetFileSystemEntries(shorts.Folder));
        Assert.Equal(0, path.Writes);
        Assert.False(shorts.Look(work).IsFound);
        shorts.AddToPath();
        Assert.Equal((@"%USERPROFILE%\bin;C:\Some Tools\;;" + shorts.Folder, true), path.Value);
        Assert.True(shorts.Look(work).IsFound);
        shorts.AddToPath();
        Assert.Equal(1, path.Writes);
    }

    [Theory]
    [InlineData(@"C:\a;%X%\b", false)]
    [InlineData(@"C:\a;;", true)]
    [InlineData("", true)]
    [InlineData(null, false)]
    public void TheLastOneTakesTheFolderOutAndLeavesTheRestByteForByte(string? text, bool expands)
    {
        var before = path.Value = text is null ? null : (text, expands);
        var second = store.Add(Provider.Claude, "second");
        shorts.Set(work, "claude-work", program);
        shorts.Set(second, "claude-second", program);
        shorts.AddToPath();
        Assert.Equal(text is null || expands, path.Value!.Value.Expands);
        Assert.EndsWith(shorts.Folder, path.Value.Value.Text);
        Assert.Equal("claude-work", shorts.Remove(work));
        Assert.True(shorts.Look(second).IsFound);
        Assert.Equal("claude-second", shorts.Remove(second));
        Assert.Equal(before, path.Value);
        Assert.Null(shorts.Remove(second));
    }

    [Fact]
    public void WhatThePersonDidToThePathMeanwhileStays()
    {
        shorts.Set(work, "claude-work", program);
        shorts.AddToPath();
        path.Value = (path.Value!.Value.Text + @";C:\later", true);
        shorts.Remove(work);
        Assert.Equal((@"%USERPROFILE%\bin;C:\Some Tools\;;C:\later", true), path.Value);

        // An entry that the person made themselves isn't ours to take out.
        path.Value = ($@"C:\a;{shorts.Folder};C:\b", false);
        shorts.Set(work, "claude-work", program);
        shorts.AddToPath();
        shorts.Remove(work);
        Assert.Equal(($@"C:\a;{shorts.Folder};C:\b", false), path.Value);
        Assert.Equal(2, path.Writes);
    }

    [Fact]
    public void ACopyWithAFolderOfItsOwnNeverGetsThePath()
    {
        // Only made here. Nothing is read or written.
        Assert.Null(WindowsPath.For(temp.Root));
        Assert.NotNull(WindowsPath.For(""));
        var apart = new ShortCommands(new(store.Root));
        apart.Set(work, "claude-work", program);
        Assert.False(apart.Look(work).CanAdd);
        Assert.Contains(shorts.Folder, Assert.Throws<GraftException>(apart.AddToPath).Message);
    }

    [Theory]
    [InlineData("claude", "hyphen")] [InlineData("codex", "hyphen")] [InlineData("agy", "hyphen")] [InlineData("git", "hyphen")] [InlineData("node", "hyphen")]
    [InlineData("con", "hyphen")] [InlineData("", "hyphen")] [InlineData("-work", "hyphen")] [InlineData("a--b", "hyphen")] [InlineData("a-b&calc", "hyphen")] [InlineData("a-b.exe", "hyphen")]
    [InlineData(@"..\a-b", "hyphen")] [InlineData("a b-c", "hyphen")] [InlineData("clаude-work", "hyphen")] [InlineData("a-b\n", null)] [InlineData("a-2345678901234567890123456789012345678901", "hyphen")]
    [InlineData("git-work", "Git would take")] [InlineData("Get-Work", "PowerShell names")] [InlineData("start-work", "PowerShell names")] [InlineData("claude-code", "another tool")]
    public void OnlySafeWordsAreTaken(string word, string? why)
    {
        if (why is null) Assert.Equal(word.Trim(), shorts.Set(work, word, program));
        else
        {
            Refuses(word, why);
            Assert.False(Directory.Exists(shorts.Folder));
        }
    }

    [Theory]
    [InlineData("claude-work.exe")] [InlineData("claude-work.CMD")] [InlineData("claude-work.ps1")] [InlineData("claude-work")]
    public void AWordThatATerminalFindsAlreadyIsRefused(string file)
    {
        path.Machine = temp.Folder("tools");
        temp.File("", "tools", file);
        Refuses("claude-work", "already");
        File.Delete(temp.At("tools", file));
        shorts.Set(work, "claude-work", program);
        shorts.AddToPath();
        Assert.Null(shorts.Look(work).Problem);
        temp.File("", "tools", file);
        Assert.Contains("another program", shorts.Look(work).Problem);
    }

    [Fact]
    public void TwoAccountsNeverShareAWord()
    {
        shorts.Set(work, "claude-work", program);
        var other = store.Add(Provider.ChatGpt, "work");
        Assert.Contains("another account", Assert.Throws<GraftException>(() => shorts.Set(other, "CLAUDE-WORK", program)).Message);
        Assert.Equal(work.Created, shorts.AccountOf(FileOf("claude-work")).Created);
    }

    [Fact]
    public void AFileOfSomeoneElseIsNeverChangedOrDeleted()
    {
        var file = temp.File("mine", "store", ShortCommands.FolderName, "claude-work.exe");
        Refuses("claude-work", "didn’t make it");
        File.Delete(file);
        shorts.Set(work, "claude-work", program);
        // Put in the place of ours.
        File.Delete(file);
        File.WriteAllText(file, "mine");
        Assert.Contains("replaced", shorts.Look(work).Problem);
        shorts.Refresh(temp.File("newer", "app2", "omnigraft.exe"));
        Assert.Equal("mine", File.ReadAllText(file));
        shorts.Remove(work);
        Assert.Equal("mine", File.ReadAllText(file));
        Refuses("claude-work", "didn’t make it");
        Assert.Equal("mine", File.ReadAllText(file));
    }

    [Fact]
    public void ANewWordTakesThePlaceOfTheOldOne()
    {
        shorts.Set(work, "claude-work", program);
        shorts.Set(work, "work-claude", program);
        Assert.Equal([FileOf("work-claude")], Directory.GetFiles(shorts.Folder));
        Assert.Equal("work-claude", Assert.Single(shorts.All()).Word);
        // The same word again makes a missing file anew, and keeps it.
        File.Delete(FileOf("work-claude"));
        Assert.Contains("missing", shorts.Look(work).Problem);
        shorts.Set(work, "work-claude", program);
        Assert.True(File.Exists(FileOf("work-claude")));
        Assert.Null(shorts.Look(work).Problem);
    }

    [Fact]
    public void RenamingTheAccountKeepsItsWordAndRemovingItTakesTheFile()
    {
        shorts.Set(work, "claude-work", program);
        shorts.AddToPath();
        var renamed = store.Rename(Provider.Claude, "work", "job");
        Assert.Equal("claude-work", shorts.Look(renamed).Word);
        Assert.Equal("job", shorts.AccountOf(FileOf("claude-work")).Name);
        store.Remove(Provider.Claude, "job", deleteData: true);
        Assert.Empty(Directory.GetFiles(shorts.Folder));
        Assert.Empty(shorts.All());
        Assert.Equal((@"%USERPROFILE%\bin;C:\Some Tools\;;", true), path.Value);
        // One of the same name later is another account.
        Assert.Equal("", shorts.Look(store.Add(Provider.Claude, "job")).Word);
    }

    [Fact]
    public void AWordWhoseAccountIsGoneStartsNoOther()
    {
        shorts.Set(work, "claude-work", program);
        // As when it was running while the account was removed, and couldn't be deleted.
        using (new FileStream(FileOf("claude-work"), FileMode.Open, FileAccess.Read, FileShare.Read)) store.Remove(Provider.Claude, "work", deleteData: true);
        store.Add(Provider.Claude, "work");
        Assert.True(File.Exists(FileOf("claude-work")));
        Assert.Contains("isn’t in the list any more", Assert.Throws<GraftException>(() => shorts.AccountOf(FileOf("claude-work"))).Message);
        shorts.Refresh(program);
        Assert.False(File.Exists(FileOf("claude-work")));
        Assert.Contains("doesn’t know", Assert.Throws<GraftException>(() => shorts.AccountOf(FileOf("claude-work"))).Message);
        Assert.Contains("keeps its accounts in", Assert.Throws<GraftException>(() => shorts.AccountOf(temp.At("elsewhere", ShortCommands.FolderName, "claude-work.exe"))).Message);
    }

    [Fact]
    public void AnUpdateReachesTheCommands()
    {
        shorts.Set(work, "claude-work", program);
        var newer = temp.File("newer", "app2", "omnigraft.exe");
        shorts.Refresh(newer);
        Assert.Equal("newer", File.ReadAllText(FileOf("claude-work")));
        Assert.Null(shorts.Look(work).Problem);
        File.Delete(FileOf("claude-work"));
        shorts.Refresh(newer);
        Assert.Equal("newer", File.ReadAllText(FileOf("claude-work")));
        shorts.Refresh(temp.At("nothing.exe"));
        Assert.Equal([FileOf("claude-work")], Directory.GetFiles(shorts.Folder));
    }

    [Fact]
    public void UninstallingTakesEverythingOfOursAway()
    {
        shorts.Set(work, "claude-work", program);
        shorts.AddToPath();
        var other = temp.File("mine", "store", ShortCommands.FolderName, "other-tool.exe");
        shorts.RemoveAll(program);
        Assert.Equal([other], Directory.GetFiles(shorts.Folder));
        Assert.Equal((@"%USERPROFILE%\bin;C:\Some Tools\;;", true), path.Value);
    }

    [Fact]
    public void AListThatCannotBeReadIsNeverReplaced()
    {
        var list = temp.File("""{"Commands":[{"App":"claude","Account":"x","Created":"2026-01-01T00:00:00Z","Word":"..\\..\\x-y","File":"1"}]}""", "store", "short-commands.json");
        var before = File.ReadAllText(list);
        Refuses("claude-work", "can’t be read");
        shorts.RemoveAll(program);
        Assert.Equal(before, File.ReadAllText(list));
    }

    private string PlaceOf(string name) => temp.At("store", name);
    private static readonly (string, bool) OwnPath = (@"%USERPROFILE%\bin;C:\Some Tools\;;", true);

    [Fact]
    public void WordsStayWhileTheListOfAccountsIsAwayForRepair()
    {
        shorts.Set(work, "claude-work", program);
        shorts.AddToPath();
        var withOurs = path.Value;
        File.Move(PlaceOf("accounts.json"), PlaceOf("accounts.away"));
        shorts.Refresh(program);
        Assert.Equal([FileOf("claude-work")], Directory.GetFiles(shorts.Folder));
        Assert.Equal(withOurs, path.Value);
        // It says so, and can be taken away without its account.
        Assert.Contains("omnigraft alias claude-work --remove", Assert.Throws<GraftException>(() => shorts.AccountOf(FileOf("claude-work"))).Message);
        Assert.Contains("alias <word> --remove", string.Join('\n', AccountCommands.Alias(store, new([], []), program, null)));
        File.Move(PlaceOf("accounts.away"), PlaceOf("accounts.json"));
        shorts.Refresh(program);
        Assert.Equal(("claude-work", null), (shorts.Look(work).Word, shorts.Look(work).Problem));
        // A list that can't be read holds up no update.
        File.WriteAllText(PlaceOf("accounts.json"), "[{");
        shorts.Refresh(temp.File("newer", "app2", "omnigraft.exe"));
        Assert.Equal("newer", File.ReadAllText(FileOf("claude-work")));
    }

    [Fact]
    public void AWordWithoutAnAccountIsRemovedByItself()
    {
        shorts.Set(work, "claude-work", program);
        shorts.AddToPath();
        File.Delete(PlaceOf("accounts.json"));
        IEnumerable<string> Remove(string word) => AccountCommands.Alias(store, new([word], ["--remove"]), program, null);
        Assert.Contains("no short command claude-job", Assert.Throws<GraftException>(() => Remove("claude-job")).Message);
        Assert.Throws<UsageError>(() => Remove("claude"));
        var next = store.Add(Provider.Claude, "work");
        Assert.Contains("omnigraft alias claude-work --remove", Assert.Throws<GraftException>(() => shorts.Set(next, "claude-work", program)).Message);
        Assert.Equal(["Removed the short command claude-work."], Remove("Claude-Work"));
        Assert.Empty(Directory.GetFiles(shorts.Folder));
        Assert.Equal(OwnPath, path.Value);
        shorts.Set(next, "claude-work", program);
    }

    [Fact]
    public void AnAccountThatIsBackKeepsItsWordAlthoughRemovingItFailedBefore()
    {
        shorts.Set(work, "claude-work", program);
        File.Copy(PlaceOf("accounts.json"), PlaceOf("accounts.copy"));
        using (new FileStream(FileOf("claude-work"), FileMode.Open, FileAccess.Read, FileShare.Read)) store.Remove(Provider.Claude, "work", deleteData: true);
        File.Move(PlaceOf("accounts.copy"), PlaceOf("accounts.json"), overwrite: true);
        shorts.Refresh(program);
        Assert.Equal("claude-work", shorts.Look(work).Word);
        // Nothing is left of the note, or the next repair would cost the word.
        File.Delete(PlaceOf("accounts.json"));
        shorts.Refresh(program);
        Assert.True(File.Exists(FileOf("claude-work")));
    }

    [Fact]
    public void UninstallingOneCopyLeavesTheWordsOfAnotherThatIsStillThere()
    {
        shorts.Set(work, "claude-work", program);
        shorts.SetItself(program);
        shorts.AddToPath();
        var withOurs = path.Value;
        var other = temp.File("other", "portable", "omnigraft.exe");
        shorts.Refresh(other);
        shorts.RemoveAll(program);
        Assert.Equal([FileOf("claude-work"), FileOf("omnigraft")], Directory.GetFiles(shorts.Folder).Order());
        Assert.Equal((withOurs, "claude-work", other), (path.Value, shorts.Look(work).Word, ShortCommands.InstalledFor(FileOf("omnigraft"))));
        // Not once that one is gone too.
        File.Delete(other);
        shorts.RemoveAll(program);
        Assert.Empty(Directory.GetFiles(shorts.Folder));
        Assert.Equal(OwnPath, path.Value);
    }

    [Fact]
    public void WordsThatAreStillNamesOfTheUninstalledProgramGoAlsoBesideAnotherCopy()
    {
        shorts.Set(work, "claude-work", program);
        shorts.AddToPath();
        // As a copy on another drive leaves it: it was the last to start, but can't have names here.
        var list = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(PlaceOf("short-commands.json")))!;
        list["Program"] = temp.File("other", "portable", "omnigraft.exe");
        File.WriteAllText(PlaceOf("short-commands.json"), list.ToJsonString());
        shorts.RemoveAll(program);
        Assert.Empty(Directory.GetFiles(shorts.Folder));
        Assert.Equal(OwnPath, path.Value);
    }

    [Theory]
    [InlineData("claude-work")]
    [InlineData("claude-job")]
    public void AfterTheListWasMovedAsideOurFilesAndThePathAreStillOurs(string word)
    {
        shorts.Set(work, "claude-work", program);
        shorts.AddToPath();
        var stranger = temp.File("mine", "store", ShortCommands.FolderName, "claude-mine.exe");
        File.Delete(PlaceOf("short-commands.json"));
        Refuses("claude-mine", "didn’t make it");
        Assert.Empty(AccountCommands.Alias(store, new(["claude", "work", word], []), program, null).Skip(1));
        Assert.Null(shorts.Look(work).Problem);
        shorts.RemoveAll(program);
        Assert.Equal([stranger], Directory.GetFiles(shorts.Folder));
        Assert.Equal(OwnPath, path.Value);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("[{")]
    public void UninstallingWithoutAUsableListTakesOurFilesAndThePath(string? damaged)
    {
        shorts.Set(work, "claude-work", program);
        shorts.SetItself(program);
        shorts.AddToPath();
        var stranger = temp.File("mine", "store", ShortCommands.FolderName, "claude-mine.exe");
        if (damaged is null) File.Delete(PlaceOf("short-commands.json")); else File.WriteAllText(PlaceOf("short-commands.json"), damaged);
        shorts.RemoveAll(program);
        Assert.Equal([stranger], Directory.GetFiles(shorts.Folder));
        Assert.Equal(OwnPath, path.Value);
        Assert.False(Directory.Exists(shorts.AsideFolder));
        if (damaged is not null) Assert.Equal(damaged, File.ReadAllText(PlaceOf("short-commands.json")));
    }

    [Fact]
    public void AnotherOmnigraftThatComesFirstIsTold()
    {
        shorts.SetItself(program);
        shorts.AddToPath();
        path.Machine = temp.Folder("tools");
        var other = temp.File("old", "tools", "omnigraft.exe");
        var look = shorts.LookAtItself();
        Assert.Equal(($"Terminals start another omnigraft instead: {other}.", other), (look.Problem, look.Elsewhere));
        Assert.Contains(other, string.Join('\n', AccountCommands.Alias(store, new([], []), program, null)));
        Assert.Contains("another omnigraft", AsJson.Of(AccountCommands.AliasList(store, new([], ["--json"]))).Single()!["problem"]!.GetValue<string>());
        // The installed one is no other, whoever put its folder there, and holds up no repair.
        path.Machine = Path.GetDirectoryName(program)!;
        Assert.Equal((null, null), (shorts.LookAtItself().Problem, shorts.LookAtItself().Elsewhere));
        File.Delete(FileOf("omnigraft"));
        Assert.Contains("missing", shorts.LookAtItself().Problem);
        shorts.SetItself(program);
        Assert.Null(shorts.LookAtItself().Problem);
    }

    [Theory]
    [InlineData(false, false, "yes", true)]
    [InlineData(false, false, "no", false)]
    [InlineData(true, false, "yes", null)]
    [InlineData(false, true, "yes", null)]
    public void TheQuestionGoesWhereItIsSeenOrIsNotAsked(bool isInputRedirected, bool isErrorRedirected, string typed, bool? expected)
    {
        var error = new StringWriter();
        var asks = AccountCommands.Asker(isInputRedirected, isErrorRedirected, new StringReader(typed), error);
        Assert.Equal(expected, asks?.Invoke("Really?"));
        Assert.Equal(expected is null ? "" : "Really? Type yes to agree: ", error.ToString());
    }

    [Fact]
    public void TheSameNameBehindOursInThePathIsNoProblem()
    {
        shorts.Set(work, "claude-work", program);
        shorts.AddToPath();
        temp.File("", "later", "claude-work.cmd");
        path.Value = (path.Value!.Value.Text + ";" + temp.At("later"), true);
        Assert.Null(shorts.Look(work).Problem);
        // Without our folder it would be the one that starts.
        path.Value = (temp.At("later"), true);
        Assert.Contains("another program", shorts.Look(work).Problem);
    }

    [Theory]
    [InlineData(Provider.Claude, "code", "claude-code-2")]
    [InlineData(Provider.ChatGpt, "app", "codex-app-2")]
    [InlineData(Provider.ChatGpt, "cli", "codex-cli-2")]
    [InlineData(Provider.Claude, "a_b", "claude-a-b-2")]
    [InlineData(Provider.Claude, "tool", "claude-tool-2")]
    [InlineData(Provider.Claude, "_", "claude-2")]
    [InlineData(Provider.Claude, "a-very-long-name-for-an-account-here-and", "claude-a-very-long-name-for-an-account-h")]
    public void WhatIsSuggestedIsTaken(Provider app, string name, string expected)
    {
        shorts.Set(work, "claude-a-b", program);
        path.Machine = temp.Folder("tools");
        temp.File("", "tools", "claude-tool.exe");
        var account = store.Add(app, name);
        Assert.Equal(expected, shorts.Look(account).Suggested);
        Assert.Equal(expected, shorts.Set(account, expected, program));
        Assert.Equal(expected, shorts.Look(account).Suggested);
    }

    [Fact]
    public void AWordThatThePersonDidNotSeeIsLeftAlone()
    {
        shorts.Set(work, "claude-work", program, shown: "");
        Assert.Contains("claude-work by now", Assert.Throws<GraftException>(() => shorts.Set(work, "claude-job", program, shown: "")).Message);
        Assert.Contains("claude-work by now", Assert.Throws<GraftException>(() => shorts.Remove(work, shown: "claude-old")).Message);
        Assert.Equal([FileOf("claude-work")], Directory.GetFiles(shorts.Folder));
        Assert.Equal("claude-work", shorts.Remove(work, shown: "claude-work"));
        Assert.Contains("removed meanwhile", Assert.Throws<GraftException>(() => shorts.Remove(work, shown: "claude-work")).Message);
    }

    [Fact]
    public void OmnigraftItselfIsMadeKnownInTheSameWay()
    {
        IEnumerable<string> Itself(Func<string, bool>? agrees, params string[] options) => AccountCommands.Alias(store, new(["omnigraft"], [.. options]), program, agrees);
        Assert.Equal(("", null), (shorts.LookAtItself().Word, shorts.LookAtItself().Elsewhere));
        List<string> asked = [];
        Assert.Contains("wasn't changed", string.Join('\n', Itself(q => { asked.Add(q); return false; })));
        Assert.Contains(shorts.Folder, Assert.Single(asked));
        Assert.Equal((0, "omnigraft", false), (path.Writes, shorts.LookAtItself().Word, shorts.LookAtItself().IsFound));
        Assert.Contains("Added", string.Join('\n', Itself(null, "--yes")));
        Assert.Contains("works in every terminal", string.Join('\n', Itself(null)));
        Assert.Equal([FileOf("omnigraft")], Directory.GetFiles(shorts.Folder));
        Assert.Contains("omnigraft", string.Join('\n', AccountCommands.Alias(store, new([], []), program, null)));
        // It isn't an account's, and what it writes down for other programs leads to the installed one.
        Assert.Null(ShortCommands.CalledBy(FileOf("omnigraft")));
        Assert.Equal((program, null), (ShortCommands.InstalledFor(FileOf("omnigraft")), ShortCommands.InstalledFor(program)));
        Assert.Empty(shorts.All());
        var newer = temp.File("newer", "app2", "omnigraft.exe");
        shorts.Refresh(newer);
        Assert.Equal(("newer", newer), (File.ReadAllText(FileOf("omnigraft")), ShortCommands.InstalledFor(FileOf("omnigraft"))));
        // The folder stays in the PATH until the last of all goes.
        shorts.Set(work, "claude-work", newer);
        shorts.Remove(work);
        Assert.True(shorts.LookAtItself().IsFound);
        Assert.Contains("Removed", string.Join('\n', Itself(null, "--remove")));
        Assert.Contains("nothing to remove", string.Join('\n', Itself(null, "--remove")));
        Assert.Equal((@"%USERPROFILE%\bin;C:\Some Tools\;;", true), path.Value);
        Assert.Empty(Directory.GetFiles(shorts.Folder));
    }

    [Fact]
    public void AnOmnigraftThatTerminalsFindAlreadyIsLeftAsItIs()
    {
        path.Machine = temp.Folder("tools");
        var there = temp.File("", "tools", "omnigraft.exe");
        Assert.Equal(there, shorts.LookAtItself().Elsewhere);
        Assert.Contains(there, string.Join('\n', AccountCommands.Alias(store, new(["omnigraft"], ["--yes"]), program, null)));
        Assert.Throws<GraftException>(() => shorts.SetItself(program));
        Assert.False(Directory.Exists(shorts.Folder));
        Assert.Equal(0, path.Writes);
    }

    [Fact]
    public void OtherProgramsGetEveryFieldOfTheList()
    {
        var gone = store.Add(Provider.ChatGpt, "gone");
        shorts.Set(work, "claude-work", program);
        shorts.Set(gone, "codex-gone", program);
        shorts.SetItself(program);
        using (new FileStream(FileOf("codex-gone"), FileMode.Open, FileAccess.Read, FileShare.Read)) store.Remove(Provider.ChatGpt, "gone", deleteData: true);
        File.Delete(FileOf("claude-work"));
        var all = AsJson.Of(AccountCommands.AliasList(store, new([], ["--json"])));
        string Line(string command) => all.Single(l => l!["command"]!.GetValue<string>() == command)!.ToJsonString();
        var folder = System.Text.Json.JsonSerializer.Serialize(shorts.Folder);
        Assert.Equal(3, all.Count);
        Assert.Equal($$"""{"command":"omnigraft","app":null,"name":null,"accountExists":null,"folder":{{folder}},"inPath":false,"problem":null}""", Line("omnigraft"));
        Assert.Equal($$"""{"command":"codex-gone","app":null,"name":null,"accountExists":false,"folder":{{folder}},"inPath":false,"problem":"Its account is gone."}""", Line("codex-gone"));
        var broken = System.Text.Json.Nodes.JsonNode.Parse(Line("claude-work"))!;
        Assert.Equal(("claude", "work", true), (broken["app"]!.GetValue<string>(), broken["name"]!.GetValue<string>(), broken["accountExists"]!.GetValue<bool>()));
        Assert.Contains("missing", broken["problem"]!.GetValue<string>());
        shorts.Set(work, "claude-work", program);
        shorts.AddToPath();
        Assert.Contains("\"inPath\":true,\"problem\":null", AsJson.Of(AccountCommands.AliasList(store, new([], ["--json"]))).Single(l => l!["command"]!.GetValue<string>() == "claude-work")!.ToJsonString());
    }

    [Fact]
    public void TheCommandAsksWithTheFolderBeforeItAddsIt()
    {
        List<string> asked = [];
        IEnumerable<string> Make(Func<string, bool>? agrees, params string[] options) => AccountCommands.Alias(store, new(["claude", "work", "claude-work"], [.. options]), program, agrees);
        Assert.Contains("wasn't changed", string.Join('\n', Make(q => { asked.Add(q); return false; })));
        Assert.Contains(shorts.Folder, Assert.Single(asked));
        Assert.Contains("--yes", string.Join('\n', Make(null)));
        Assert.Equal(0, path.Writes);
        Assert.Contains("Added " + shorts.Folder, string.Join('\n', Make(null, "--yes")));
        Assert.Equal(1, path.Writes);
        Assert.Throws<UsageError>(() => AccountCommands.Alias(store, new(["claude", "work", "claude-work"], ["--remove"]), program, null));
        Assert.Equal(["Removed the short command claude-work."], AccountCommands.Alias(store, new(["claude", "work"], ["--remove"]), program, null));
    }
}

/// What a program that reads --json gets.
internal static class AsJson
{
    private static readonly System.Text.Json.JsonSerializerOptions Options = new() { WriteIndented = true, PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase };
    public static System.Text.Json.Nodes.JsonArray Of(object value) => System.Text.Json.Nodes.JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(value, Options))!.AsArray();
}

/// Through the real shells. The command behind it is a stand-in that is compiled here, and every folder that a vendor's command could be found in is made up.
public sealed class ShortCommandInShellsTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    private readonly AccountStore store;
    private readonly string standIn;

    public ShortCommandInShellsTests()
    {
        store = new(temp.At("store"));
        var source = temp.File("""
            using System;
            static class Tell {
                static int Main(string[] all) {
                    foreach (var one in all) Console.Out.Write("arg " + Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(one)) + "\n");
                    Console.Out.Write("home " + (Environment.GetEnvironmentVariable("CODEX_HOME") ?? "") + "\n");
                    return int.Parse(Environment.GetEnvironmentVariable("TELL_EXIT") ?? "0");
                }
            }
            """, "tell.cs");
        standIn = Path.Combine(temp.Folder("local", "Programs", "OpenAI", "Codex", "bin"), "codex.exe");
        var compiler = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Microsoft.NET", "Framework64", "v4.0.30319", "csc.exe");
        var (code, said) = Run(compiler, ["/nologo", "/out:" + standIn, source]);
        Assert.True(code == 0, said);

        var work = store.Add(Provider.ChatGpt, "work");
        var shorts = new ShortCommands(store);
        // Built and not published, the program needs these beside it.
        Directory.CreateDirectory(shorts.Folder);
        foreach (var part in new[] { "omnigraft.dll", "omnigraft.deps.json", "omnigraft.runtimeconfig.json", "OmniGraft.Core.dll" })
            foreach (var place in new[] { shorts.Folder, temp.Root }) File.Copy(Path.Combine(AppContext.BaseDirectory, part), Path.Combine(place, part));
        // From a copy, as a link can't lead to another drive.
        var program = temp.At("omnigraft.exe");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "omnigraft.exe"), program);
        shorts.Set(work, "codex-work", program);
        shorts.SetItself(program);
    }
    public void Dispose() => temp.Dispose();

    private (int Code, string Said) Run(string program, IEnumerable<string> args, string? line = null, int exit = 0, string? folder = null)
    {
        var start = line is null ? new ProcessStartInfo(program, args) : new ProcessStartInfo(program, line);
        (start.RedirectStandardOutput, start.RedirectStandardError, start.RedirectStandardInput, start.CreateNoWindow, start.WorkingDirectory) = (true, true, true, true, folder ?? temp.Root);
        var home = temp.Folder("home");
        foreach (var name in new[] { "CODEX_HOME", "CLAUDE_CONFIG_DIR", "HOME", "CODEX_ELECTRON_USER_DATA_PATH" }) start.Environment.Remove(name);
        foreach (var (name, value) in new[] { ("USERPROFILE", home), ("LOCALAPPDATA", temp.At("local")), ("APPDATA", temp.Folder("roaming")), ("OMNIGRAFT_HOME", store.Root), ("TELL_EXIT", exit.ToString()),
            ("PATH", $"{temp.At("store", ShortCommands.FolderName)};{Path.GetDirectoryName(standIn)};{Environment.SystemDirectory}"), ("DOTNET_ROOT", Environment.GetEnvironmentVariable("DOTNET_ROOT") ?? "") })
            start.Environment[name] = value;
        using var process = Process.Start(start)!;
        process.StandardInput.Close();
        var wrong = process.StandardError.ReadToEndAsync();
        var said = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, said + wrong.Result);
    }

    private static List<string> Args(string said) => said.Split('\n').Where(l => l.StartsWith("arg ")).Select(l => Encoding.Unicode.GetString(Convert.FromBase64String(l[4..].Trim()))).ToList() is ["-c", "features.daemon_auto_start=false", .. var rest] ? rest.ToList()
        : said.Split('\n').Where(l => l.StartsWith("arg ")).Select(l => Encoding.Unicode.GetString(Convert.FromBase64String(l[4..].Trim()))).ToList();

    private void Same((int Code, string Said) direct, (int Code, string Said) byWord, params string[] wanted)
    {
        Assert.Equal(Args(direct.Said), Args(byWord.Said));
        Assert.True(wanted.All(Args(byWord.Said).Contains), string.Join(" | ", Args(byWord.Said)));
        Assert.Equal((37, 37), (direct.Code, byWord.Code));
        Assert.Contains("home " + Path.Combine(store.Root), byWord.Said);
        Assert.DoesNotContain("home " + store.Root, direct.Said);
    }

    [Theory]
    [InlineData("""mcp --help -- "a b" "say \"hi\"" "x & y" "c:\d e\\" "" 100% ^^ "^" ! "!x!" "a|b<c>d" 'q' "100 %PATHEXT%" "日本 é 😀" """, "mcp", "--help", "--", "a b", "x & y", @"c:\d e\", "", "100%", "^", "a|b<c>d", "日本 é 😀")]
    [InlineData("--version", "--version")]
    [InlineData("""hook "%TELL_EXIT%" "%not_there%" a^&b""", "hook", "37", "%not_there%", "a&b")]
    public void CommandPromptHandsOnEverything(string typed, params string[] wanted)
    {
        var cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        foreach (var more in new[] { "", "/v:on " })
            Same(Run(cmd, [], $"/d {more}/s /c \"codex {typed}\"", 37), Run(cmd, [], $"/d {more}/s /c \"codex-work {typed}\"", 37), more.Length > 0 && typed.Contains('!') ? wanted[..2] : wanted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PowerShellHandsOnEverything(bool isNew)
    {
        var shell = isNew ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PowerShell", "7", "pwsh.exe") : Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        // Not on every PC. Without it there is nothing to try.
        if (!File.Exists(shell)) return;
        const string typed = """mcp --help '--' 'a b' 'x & y' 'a&b' '%PATH%' '100%' '^' '!x!' 'a|b<c>d' '$HOME `n' 'c:\d e\' "it's" 'say "hi" now' '日本 é 😀' 'run' '--x=1 2'""";
        (int, string) Typed(string word) => Run(shell, ["-NoProfile", "-NonInteractive", "-OutputFormat", "Text", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes($"$ProgressPreference = 'SilentlyContinue'; {word} {typed}; exit $LASTEXITCODE"))], exit: 37);
        string[] wanted = ["mcp", "--help", "--", "a b", "x & y", "a&b", "%PATH%", "100%", "^", "!x!", "a|b<c>d", "$HOME `n", "it's", "say \"hi\" now", @"c:\d e\", "日本 é 😀", "run", "--x=1 2"];
        // Windows PowerShell itself runs the words behind 'c:\d e\' together, for every program. Those before it arrive.
        Same(Typed("codex"), Typed("codex-work"), isNew ? wanted : wanted[..12]);
    }

    [Fact]
    public void OmnigraftItselfWorksByItsWordAndTellsOthersOfTheInstalledOne()
    {
        var cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        var project = temp.Folder("my project");
        Assert.Contains("is tied to", Run(cmd, [], "/d /s /c \"omnigraft project codex work\"", folder: project).Said);
        var (code, said) = Run(cmd, [], "/d /s /c \"omnigraft run codex -- exec \"x y\"\"", 37, project);
        Assert.Equal((37, "exec|x y"), (code, string.Join('|', Args(said))));
        (code, said) = Run(cmd, [], "/d /s /c \"omnigraft mcp --setup\"");
        Assert.True(code == 0, said);
        Assert.Contains("omnigraft.exe", said);
        Assert.DoesNotContain(ShortCommands.FolderName, said);
    }

    [Fact]
    public void ATextOfThePersonCanBeginWithAHyphen()
    {
        var program = Path.Combine(AppContext.BaseDirectory, "omnigraft.exe");
        Assert.Contains("ChatGPT (work): -20% off", Run(program, ["note", "codex", "work", "-20% off"]).Said);
        Assert.Contains("ChatGPT (work): -a, b", Run(program, ["tags", "codex", "work", "-a, b", "--add"]).Said);
        Assert.Equal(2, Run(program, ["note", "codex", "work", "--claer"]).Code);
        Assert.Equal("-20% off", store.Find(Provider.ChatGpt, "work").Note);
    }

    [Fact]
    public void RunWithoutANameUsesTheAccountOfTheFolderAndSaysSo()
    {
        var program = Path.Combine(AppContext.BaseDirectory, "omnigraft.exe");
        var project = temp.Folder("my project");
        var (code, said) = Run(program, ["run", "codex", "--", "a"], exit: 37, folder: project);
        Assert.Equal(1, code);
        Assert.Contains("No ChatGPT account is tied", said);
        Assert.Equal(0, Run(program, ["project", "codex", "work"], folder: project).Code);
        var below = temp.Folder("my project", "src");
        (code, said) = Run(program, ["run", "codex", "--resume", "x y"], exit: 37, folder: below);
        Assert.Equal((37, "--resume|x y"), (code, string.Join('|', Args(said))));
        Assert.Contains($"Using ChatGPT (work), because {project} is tied to it.", said);
        (code, said) = Run(program, ["run", "codex", "exec", "x"], exit: 37, folder: below);
        Assert.Equal(1, code);
        Assert.Contains("put -- before it: omnigraft run codex -- exec ...", said);
        Assert.Contains("omnigraft run codex -- exec", Run(program, ["help"]).Said);
        // Naming one always wins, also one that isn't there.
        Assert.Contains("nobody", Run(program, ["run", "codex", "nobody"], folder: below).Said);
        Assert.DoesNotContain("Using", Run(program, ["run", "codex", "work"], folder: below).Said);
        store.Remove(Provider.ChatGpt, "work", deleteData: true);
        store.Add(Provider.ChatGpt, "work");
        (code, said) = Run(program, ["run", "codex"], exit: 37, folder: below);
        Assert.Equal(1, code);
        Assert.Contains("isn't in the list any more", said);
        Assert.DoesNotContain("home ", said);
    }
}
