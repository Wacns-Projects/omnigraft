using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// <summary>All folders are made up.</summary>
public sealed class OwnFilesTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    private readonly AccountStore store;
    private const string Mark = "0123456789abcdef0123456789abcdef";

    public OwnFilesTests() => store = new(temp.At("own")) { Variable = (_, _) => null, Usual = UsualOf };
    public void Dispose() => temp.Dispose();

    private Space.Usual UsualOf(Provider app) => new([temp.At("usual", "data")], [temp.At("usual", "home")]);
    private Space Its(Action<string>? emptying = null) => new(store, UsualOf, _ => false) { Emptying = emptying };
    private sealed class Quiet : IProgress<SpaceReport> { public void Report(SpaceReport value) { } }
    private SpaceReport Measure() => Its().Measure([], new Quiet(), default);

    private string Put(int size, params string[] parts)
    {
        var file = temp.At(["own", .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, new byte[size]);
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-3));
        return file;
    }

    /// What must stay, whatever is asked for.
    private List<string> Precious() =>
    [
        Put(1, "accounts.json"), Put(1, "settings.json"), Put(1, "subscriptions.json"), Put(1, "conversations.json"), Put(1, "harmless.json"), Put(1, "marks.json"), Put(1, "projects.json"), Put(1, "project-list.json"), Put(1, "setting-sets.json"), Put(1, "services.json"), Put(1, "planned.json"), Put(1, "own-agents.json"), Put(1, "board.json"), Put(1, "asked.json"), Put(1, "assistants", "a.md"), Put(1, "saved-commands.json"), Put(1, "computers.json"), Put(1, "phones.json"), Put(1, "skill-origins.json"), Put(1, "tool-sets", "a", "set.json"), Put(1, "assistant-files", "Hermes-a.md"), Put(1, "own-figures.json"), Put(1, "metrics.json"), Put(1, "short-commands.json"), Put(1, "short-commands", "work.exe"), Put(1, "short-commands-old", "work.exe"), Put(1, "sync.json"), Put(1, "limits.json"), Put(1, "notices.jsonl"), Put(1, "dictations.jsonl"), Put(1, "tokens.json"),
        Put(1, "tokens", "a.bin"), Put(1, "tokens", "a.bin.damaged"), Put(1, "history", "a.txt"), Put(1, "hooks", "a.json"), Put(1, "checks", "a.last.json"), Put(1, "icons", "a.ico"), Put(1, "speech", "model.bin"),
        Put(1, "kept", "a", "chat.jsonl"), Put(1, "deleted", "a", "chat.jsonl"), Put(1, "exports", "a", "chats", "c.jsonl"), Put(1, "profiles", "claude", "work", "home", ".credentials.json"),
        // Like a leftover, but where conversations and accounts are, or without the mark of one.
        Put(1, "kept", $"chat.{Mark}.tmp"), Put(1, "deleted", "a", $"chat.{Mark}.tmp"), Put(1, "profiles", "claude", "work", $"x.{Mark}.tmp"), Put(1, "hooks", $"x.{Mark}.tmp"), Put(1, "mine.tmp"), Put(1, "my notes.txt"),
        // And like a log.
        Put(1, "kept", "usage-log.txt"), Put(1, "usage-log.txt.bak"),
    ];

    [Fact]
    public void Each_kind_is_measured_by_itself()
    {
        Put(100, "usage-log.txt"); Put(50, "usage-log.old.txt"); Put(30, $"accounts.json.{Mark}.tmp"); Put(4, "tokens", $"a.bin.{Mark}.tmp");
        Put(1000, "kept", "a", "chat.jsonl"); Put(200, "deleted", "b"); Put(7, "accounts.json"); Put(9, "tokens", "a.bin"); Put(3, "something.else");
        var report = Measure();
        Assert.Equal((150, 34, 1000, 200, 7, 9, 3), (report.OwnKinds[OwnKind.Logs], report.OwnKinds[OwnKind.Leftovers], report.OwnKinds[OwnKind.Kept], report.OwnKinds[OwnKind.Deleted], report.OwnKinds[OwnKind.Lists], report.OwnKinds[OwnKind.Counts], report.OwnKinds[OwnKind.Other]));
        Assert.Equal(184, report.CanFreeOwn);
        // Colours, short commands and project folders are choices of the person as well.
        Put(1, "marks.json"); Put(1, "projects.json"); Put(1, "short-commands.json");
        Assert.Equal(10, Measure().OwnKinds[OwnKind.Lists]);
        // The list of past notifications is cleared where it is shown. What a stop left of it is a leftover like any other.
        Put(6, "notices.jsonl"); Put(8, $"notices.jsonl.{Mark}.tmp");
        var notices = Measure().OwnKinds;
        Assert.Equal((6, 42, 3), (notices[OwnKind.Notices], notices[OwnKind.Leftovers], notices[OwnKind.Other]));
        File.Delete(temp.At("own", "notices.jsonl")); File.Delete(temp.At("own", $"notices.jsonl.{Mark}.tmp"));
        Assert.Equal(report.Own.Total, report.OwnKinds.Values.Sum());
    }

    [Fact]
    public void Only_the_logs_and_leftovers_go_and_only_those_that_were_chosen()
    {
        var precious = Precious();
        var (log, old, left, inTokens) = (Put(100, "usage-log.txt"), Put(50, "usage-log.old.txt"), Put(30, $"accounts.json.{Mark}.tmp"), Put(4, "tokens", $"a.bin.{Mark}.tmp"));
        var logs = Its().CleanOwn([OwnKind.Logs]);
        // It also says what is there now, of what wasn't chosen too.
        Assert.Equal((150, 0, 34), (logs.Freed, logs.Own![OwnKind.Logs], logs.Own[OwnKind.Leftovers]));
        Assert.Equal((false, false, true, true), (File.Exists(log), File.Exists(old), File.Exists(left), File.Exists(inTokens)));
        Assert.Equal(34, Its().CleanOwn([OwnKind.Leftovers]).Freed);
        Assert.Equal((false, false), (File.Exists(left), File.Exists(inTokens)));
        Assert.All(precious, f => Assert.True(File.Exists(f), f));
    }

    [Theory]
    [InlineData(OwnKind.Kept)] [InlineData(OwnKind.Deleted)] [InlineData(OwnKind.Exports)] [InlineData(OwnKind.Counts)]
    [InlineData(OwnKind.Lists)] [InlineData(OwnKind.Backups)] [InlineData(OwnKind.Speech)] [InlineData(OwnKind.Other)] [InlineData(OwnKind.Unmatched)] [InlineData(OwnKind.Notices)] [InlineData(OwnKind.Dictations)]
    public void Any_other_kind_is_refused_as_a_whole(OwnKind kind)
    {
        var all = Precious().Append(Put(1, "usage-log.txt")).ToList();
        Assert.Throws<GraftException>(() => Its().CleanOwn([OwnKind.Logs, kind]));
        Assert.All(all, f => Assert.True(File.Exists(f), f));
    }

    [Theory]
    [InlineData(OwnKind.Lists, "tokens.json")] [InlineData(OwnKind.Lists, "accounts.json")] [InlineData(OwnKind.Counts, "tokens", "a.bin")] [InlineData(OwnKind.Counts, "history", "a.txt")]
    [InlineData(OwnKind.Dictations, "dictations.jsonl")] [InlineData(OwnKind.Logs, "log.txt")] [InlineData(OwnKind.Logs, "log.old.txt")] [InlineData(OwnKind.Other, "log.txt.bak")] [InlineData(OwnKind.Other, "limits.json")] [InlineData(OwnKind.Unmatched, "profiles", "claude", "work", "home", "a.json")] [InlineData(OwnKind.Unmatched, "profiles", "claude", "usage-log.txt")]
    public void A_file_is_of_the_kind_whose_description_is_true_for_it(OwnKind kind, params string[] names) => Assert.Equal(kind, OwnFiles.KindOf(names, DateTime.UtcNow.AddDays(-3), DateTime.UtcNow));

    [Fact]
    public void Folders_that_no_account_can_be_found_for_have_a_kind_of_their_own_and_stay()
    {
        Put(3, "accounts.json");
        var sign = Put(500, "profiles", "claude", "work", "home", ".credentials.json");
        var report = Measure();
        Assert.NotNull(report.LeftProblem);
        Assert.Equal((500, 0), (report.OwnKinds[OwnKind.Unmatched], report.CanFreeOwn));
        Its().CleanOwn([OwnKind.Logs, OwnKind.Leftovers]);
        Assert.True(File.Exists(sign));
    }

    private sealed class Now(Action<SpaceReport> report) : IProgress<SpaceReport> { public void Report(SpaceReport value) => report(value); }

    [Fact]
    public void A_measuring_that_is_stopped_in_the_own_files_tells_of_none_of_them()
    {
        foreach (var i in Enumerable.Range(0, 5)) Put(10, "kept", $"{i}.jsonl");
        using var stop = new CancellationTokenSource();
        var seen = new List<SpaceReport>();
        var report = Its().Measure([], new Now(r => { seen.Add(r); if (r.Now == "OmniGraft") stop.Cancel(); }), stop.Token);
        Assert.Equal((false, 0, 0), (report.IsWhole, report.Own.Total, report.OwnKinds.Count));
        Assert.All(seen, r => Assert.Equal(r.Own.Total, r.OwnKinds.Values.Sum()));
        Assert.Contains(seen, r => r.Files > 0);
    }

    [Fact]
    public void A_file_that_may_still_be_written_is_no_leftover()
    {
        var file = Put(5, $"accounts.json.{Mark}.tmp");
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddHours(-2));
        Assert.Equal(0, Measure().CanFreeOwn);
        Its().CleanOwn([OwnKind.Leftovers]);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public void No_link_is_followed()
    {
        var elsewhere = temp.File("x", "elsewhere", $"a.bin.{Mark}.tmp");
        File.SetLastWriteTimeUtc(elsewhere, DateTime.UtcNow.AddDays(-3));
        var log = Put(5, "usage-log.txt");
        Files.CreateJunction(temp.At("own", "tokens"), temp.At("elsewhere"));
        Assert.Equal(5, Measure().CanFreeOwn);
        Assert.Equal((5, null), (Its().CleanOwn([OwnKind.Logs, OwnKind.Leftovers]) is var result ? result.Freed : 0, result.Problem));
        Assert.Equal((true, false), (File.Exists(elsewhere), File.Exists(log)));
    }

    [Fact]
    public void A_folder_that_becomes_a_link_meanwhile_stops_it()
    {
        var elsewhere = temp.File("x", "elsewhere", $"a.bin.{Mark}.tmp");
        File.SetLastWriteTimeUtc(elsewhere, DateTime.UtcNow.AddDays(-3));
        Put(5, "tokens", $"a.bin.{Mark}.tmp");
        var tokens = temp.At("own", "tokens");
        var result = Its(folder =>
        {
            if (!folder.Equals(tokens, StringComparison.OrdinalIgnoreCase)) return;
            Directory.Move(tokens, temp.At("moved"));
            Files.CreateJunction(tokens, temp.At("elsewhere"));
        }).CleanOwn([OwnKind.Leftovers]);
        Assert.Contains("replaced by a link", result.Problem);
        Assert.True(File.Exists(elsewhere));
    }

    [Fact]
    public void A_folder_of_OmniGraft_that_is_a_link_itself_is_left_alone()
    {
        var log = temp.File("x", "elsewhere", "usage-log.txt");
        Files.CreateJunction(temp.At("own"), temp.At("elsewhere"));
        Assert.Equal(0, Its().CleanOwn([OwnKind.Logs]).Freed);
        Assert.True(File.Exists(log));
    }

    [Fact]
    public void A_log_that_is_in_use_stays_and_is_counted()
    {
        var log = Put(5, "usage-log.txt");
        using (File.Open(log, FileMode.Open, FileAccess.Read, FileShare.None)) Assert.Equal((0, 1), (Its().CleanOwn([OwnKind.Logs]) is var result && result.Own![OwnKind.Logs] == 5 ? result.Freed : 1, result.Stayed));
        Assert.True(File.Exists(log));
    }
}
