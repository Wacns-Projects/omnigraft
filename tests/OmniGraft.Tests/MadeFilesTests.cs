using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class MadeFilesTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    public void Dispose() { Wsl.RunningForTests.Value = null; temp.Dispose(); }

    private const string Shop = @"C:\work\shop";
    private static readonly DateTimeOffset Noon = new(2030, 5, 14, 12, 0, 0, default);
    private static readonly HashSet<string> Nobody = [];

    /// The files of these steps, the last one first. A path that isn't clear has a ? before it.
    internal static string[] Of(IEnumerable<ChatStep> steps, string folder = Shop, string? home = null)
    {
        var its = new MadeFiles.Collector(new(new() { Provider = Provider.Claude, Name = "work", HomeDir = home ?? @"C:\home", DataDir = home ?? @"C:\home" }, "1", @"C:\1.jsonl", "", folder, Noon));
        foreach (var step in steps) its.Add(step);
        return [.. its.Result.Select(f => (f.IsClear ? "" : "?") + f.Path)];
    }

    private static ChatStep Step(StepKind kind, string name, string text, string call, bool failed = false, int minute = 0) => new(kind, Noon.AddMinutes(minute), name, text, default) { Call = call, Failed = failed };
    private static ChatStep Change(string name, string call, string text = "+ x") => Step(StepKind.Change, name, text, call);
    private static ChatStep Answer(string call, string text = "Done", bool failed = false, int minute = 0) => Step(StepKind.Result, "", text, call, failed, minute);

    [Fact]
    public void Only_a_change_that_was_done_counts_and_each_file_once()
    {
        Assert.Equal([@"C:\work\shop\a.ts", @"C:\work\shop\b.ts"], Of(
        [
            Change("a.ts", "1"), Change(@"C:\work\shop\b.ts", "2"), Answer("2"), Answer("1"),
            // Refused, never answered, only read, and without an answer that could be found.
            Change("c.ts", "3"), Answer("3", failed: true), Change("d.ts", "4"), Step(StepKind.Command, "Read", "e.ts", "5"), Answer("5"), Change("f.ts", ""), Answer(""),
            // The same again, written in another way.
            Change("c:/work/shop/src/../A.ts", "6"), Answer("6"),
        ]).Select(f => f.Replace("A.ts", "a.ts")));
    }

    [Fact]
    public void The_time_is_that_of_the_last_answer()
    {
        var its = new MadeFiles.Collector(new(Account.Default(Provider.Claude), "1", @"C:\1.jsonl", "", Shop, Noon));
        foreach (var step in new[] { Change("a.ts", "1"), Answer("1", minute: 3), Change("a.ts", "2"), Answer("2", minute: 40) }) its.Add(step);
        Assert.Equal(Noon.AddMinutes(40), Assert.Single(its.Result).Written);
    }

    [Fact]
    public void A_patch_names_its_files_and_what_was_moved_or_deleted()
    {
        const string patch = "*** Begin Patch\n*** Add File: new.ts\n+*** Add File: not this.ts\n*** Update File: old.ts\n*** Move to: moved.ts\n@@\n-a\n+b\n*** Update File: gone.ts\n@@\n*** End Patch";
        string[] done = [@"C:\work\shop\gone.ts", @"C:\work\shop\moved.ts", @"C:\work\shop\new.ts"];
        Assert.Equal(done, Of([Change("", "1", patch), Answer("1", "Success. Updated the following files:\nA new.ts")]));
        Assert.Equal(done, Of([Change("", "1", patch), Answer("1", "Exit code: 0\nWall time: 0 seconds\nOutput:\nSuccess. Updated the following files:\nA new.ts")]));
        // It isn't marked as failed in older records.
        Assert.Empty(Of([Change("", "1", patch), Answer("1", "apply_patch verification failed: Failed to find expected lines in old.ts")]));
        Assert.Equal([done[1]], Of(
        [
            Change("", "1", patch), Answer("1", "Success."),
            Change("", "2", "*** Begin Patch\n*** Delete File: gone.ts\n*** Delete File: new.ts\n*** End Patch"), Answer("2", "Success."),
        ]));
    }

    [Theory]
    [InlineData(@"C:\work\a.ts", @"C:\work\a.ts")]
    [InlineData("c:/work//./x/../a.ts", @"C:\work\a.ts")]
    [InlineData(@"src\~$plan.docx", @"C:\work\shop\src\~$plan.docx")]
    [InlineData(@"..\a.ts", @"C:\work\a.ts")]
    [InlineData(@"\\?\C:\work\a.ts", @"C:\work\a.ts")]
    [InlineData(@"\\nas\share\a.ts", @"\\nas\share\a.ts")]
    [InlineData("\\\\nas\\share\\a\u200Cb.ts", "\\\\nas\\share\\a\u200Cb.ts")]
    [InlineData("/mnt/d/data/a.ts", @"D:\data\a.ts")]
    [InlineData("//nas/share/x/../a.ts", @"\\nas\share\a.ts")]
    [InlineData(@"\\wsl.localhost\Ubuntu\home\you\a.ts", @"\\wsl$\Ubuntu\home\you\a.ts")]
    public void A_path_is_made_whole_by_its_text(string path, string whole)
    {
        var file = MadeFiles.Of(path, Shop, null, null);
        Assert.Equal((true, whole), (file.IsClear, file.Path));
    }

    [Theory]
    [InlineData("")]
    [InlineData("/home/you/a.ts")]
    [InlineData("/mnt/d")]
    // The question names the computer, so it must not have signs that nobody sees.
    [InlineData("\\\\nas\u200D\\share\\a.pdf")]
    [InlineData("\\\\nas\\sha\u3164re\\a.pdf")]
    [InlineData("//nas\u2800/share/a.pdf")]
    [InlineData(@"~\a.ts")]
    [InlineData(@"..\..\..\a.ts")]
    [InlineData(@"\\nas\share\..\..\a.ts")]
    [InlineData(@"\\nas\share")]
    [InlineData(@"\\.\PhysicalDrive0\a")]
    [InlineData(@"\\?\GLOBALROOT\Device\a.txt")]
    [InlineData("C:a.txt")]
    [InlineData(@"C:\")]
    [InlineData(@"C:\work\a.txt:hidden.exe")]
    [InlineData(@"C:\work\a.exe ")]
    [InlineData(@"C:\work\a.txt.")]
    [InlineData(@"C:\work\...\a.txt")]
    [InlineData(@"C:\work\nul.txt")]
    [InlineData(@"C:\work\COM1")]
    [InlineData(@"C:\work\lpt².log")]
    [InlineData("C:\\work\\a\u202Etxt.exe")]
    [InlineData("C:\\work\\a\n.txt")]
    [InlineData("C:\\work\\a\0.txt")]
    [InlineData("C:\\work\\\"a\" /x.txt")]
    [InlineData("https://example.com/a.txt")]
    [InlineData(@"C:\work\x.{20D04FE0-3AEA-1069-A2D8-08002B30309D}")]
    public void An_odd_path_is_never_put_right_or_looked_for(string path)
    {
        var file = MadeFiles.Of(path, Shop, null, Noon);
        Assert.False(file.IsClear || file.OpensDirectly);
        Assert.Equal(MadeState.Unclear, MadeFiles.Look(file, Nobody, _ => throw new InvalidOperationException("It was looked for.")).State);
    }

    [Fact]
    public void Without_a_folder_only_a_whole_path_is_clear()
    {
        foreach (var folder in new[] { "", "shop", "/home/you" }) Assert.False(MadeFiles.Of("a.ts", folder, null, null).IsClear);
        Assert.True(MadeFiles.Of(@"C:\a.ts", "", null, null).IsClear);
    }

    /// Codex in a Linux can keep its records in the person's folder of Windows.
    [Fact]
    public void A_drive_that_Linux_names_is_known_without_the_name_of_that_Linux() =>
        Assert.Equal([@"C:\work\b.ts", @"C:\work\shop\src\a.ts", "?/home/you/c.ts"], Of(
            [Change("/home/you/c.ts", "1"), Answer("1"), Change("src/a.ts", "2"), Answer("2"), Change("/mnt/c/work/b.ts", "3"), Answer("3")], "/mnt/c/work/shop"));

    [Fact]
    public void In_Linux_the_paths_are_those_that_Windows_has_for_them()
    {
        Assert.Equal([@"\\wsl$\Ubuntu\home\you\shop\A.ts", @"\\wsl$\Ubuntu\home\you\shop\a.ts", @"D:\data\b.ts"], Of(
            [Change("/mnt/d/data/b.ts", "1"), Answer("1"), Change("a.ts", "2"), Answer("2"), Change("/home/you/shop/A.ts", "3"), Answer("3")], "/home/you/shop", @"\\wsl$\Ubuntu\home\you\.claude"));
        var file = MadeFiles.Of("/home/you/a.ts", "", "Ubuntu", Noon);
        Wsl.RunningForTests.Value = () => [];
        Assert.Equal(MadeState.LinuxOff, MadeFiles.Look(file, Nobody).State);
    }

    [Theory]
    [InlineData("a.txt", true)]
    [InlineData("a.MD", true)]
    [InlineData("a.pdf", true)]
    [InlineData("a.png", true)]
    [InlineData("a.xlsx", true)]
    [InlineData("a.txt.exe", false)]
    [InlineData("a.lnk", false)]
    [InlineData("a.url", false)]
    [InlineData("a.html", false)]
    [InlineData("a.svg", false)]
    [InlineData("a.xlsm", false)]
    [InlineData("a.py", false)]
    [InlineData("a.js", false)]
    [InlineData("a", false)]
    [InlineData(".txt.ps1", false)]
    public void Only_kinds_that_Windows_does_not_run_open_directly(string name, bool opens) => Assert.Equal(opens, MadeFiles.Of(name, Shop, null, null).OpensDirectly);

    [Fact]
    public void Only_such_a_file_that_is_there_may_open()
    {
        var file = MadeFiles.Of(@"C:\a.txt", "", null, null);
        foreach (var state in Enum.GetValues<MadeState>())
            Assert.Equal(state is MadeState.Same or MadeState.Changed or MadeState.There, MadeFiles.MayOpen(file, new(state, Real: file.Path)));
        Assert.False(MadeFiles.MayOpen(MadeFiles.Of(@"C:\a.bat", "", null, null), new(MadeState.Same, Real: file.Path)));
        Assert.False(MadeFiles.MayOpen(file, new(MadeState.Changed, Real: @"C:\a.bat")));
    }

    private static MadeState StateOf(string path, DateTimeOffset? written) => MadeFiles.Look(MadeFiles.Of(path, "", null, written), Nobody, _ => false).State;

    [Fact]
    public void It_says_what_became_of_a_file()
    {
        var file = temp.File("x", "a.txt");
        File.SetLastWriteTimeUtc(file, Noon.UtcDateTime);
        Assert.Equal(MadeState.Same, StateOf(file, Noon));
        Assert.Equal(MadeState.Same, StateOf(file, Noon.AddMinutes(5)));
        Assert.Equal(MadeState.Same, StateOf(file, Noon.AddSeconds(-3)));
        Assert.Equal(MadeState.Changed, StateOf(file, Noon.AddMinutes(-1)));
        Assert.Equal(MadeState.There, StateOf(file, null));
        Assert.Equal(MadeState.Gone, StateOf(temp.At("b.txt"), Noon));
        Assert.Equal(MadeState.Gone, StateOf(temp.At("none", "b.txt"), Noon));
        // A folder of this name is another thing.
        temp.Folder("c.txt");
        Assert.Equal(MadeState.Gone, StateOf(temp.At("c.txt"), Noon));
        var free = "ABDEFGHIJKLMNOPQRSTUVWXYZ".First(d => !Directory.Exists($@"{d}:\"));
        Assert.Equal(MadeState.NoDrive, StateOf($@"{free}:\a.txt", Noon));
    }

    [Fact]
    public void Another_computer_is_asked_only_when_it_was_allowed()
    {
        var share = MadeFiles.Of(@"\\nowhere.invalid\share\a.txt", "", null, Noon);
        Assert.Equal(new(MadeState.Network, @"\\nowhere.invalid"), MadeFiles.Look(share, Nobody));
        Assert.Equal(new(MadeState.Network, "Q:"), MadeFiles.Look(MadeFiles.Of(@"q:\a.txt", "", null, Noon), Nobody, drive => drive == "Q"));
        Assert.Equal(MadeState.Network, MadeFiles.Look(share, new HashSet<string> { @"\\other" }).State);
    }

    [Fact]
    public void A_link_to_another_computer_is_not_followed_and_one_on_this_PC_is()
    {
        var file = temp.File("x", "real", "a.txt");
        Files.CreateJunction(temp.At("link"), temp.At("real"));
        var look = MadeFiles.Look(MadeFiles.Of(temp.At("link", "a.txt"), "", null, null), Nobody, _ => false);
        Assert.Equal((MadeState.There, file.ToUpperInvariant()), (look.State, look.Real.ToUpperInvariant()));

        Directory.CreateSymbolicLink(temp.At("away"), @"\\nowhere.invalid\share");
        Assert.Equal(new(MadeState.Network, @"\\nowhere.invalid"), MadeFiles.Look(MadeFiles.Of(temp.At("away", "a.txt"), "", null, null), Nobody, _ => false));
        // Such a name can lead to a program. Where it leads is what counts.
        temp.File("x", "real", "b.exe");
        File.CreateSymbolicLink(temp.At("b.txt"), temp.At("real", "b.exe"));
        var named = MadeFiles.Of(temp.At("b.txt"), "", null, null);
        var program = MadeFiles.Look(named, Nobody, _ => false);
        Assert.Equal((true, MadeState.There), (named.OpensDirectly, program.State));
        Assert.EndsWith("B.EXE", program.Real.ToUpperInvariant());
        Assert.False(MadeFiles.MayOpen(named, program));
        // One that leads to itself ends too.
        Directory.CreateSymbolicLink(temp.At("round"), temp.At("round"));
        Assert.NotEqual(MadeState.There, MadeFiles.Look(MadeFiles.Of(temp.At("round", "a.txt"), "", null, null), Nobody, _ => false).State);
        foreach (var link in new[] { "link", "away", "round" }) Directory.Delete(temp.At(link));
        File.Delete(temp.At("b.txt"));
    }
}
