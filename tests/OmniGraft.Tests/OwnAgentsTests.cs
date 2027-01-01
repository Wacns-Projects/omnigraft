using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// The person's own agents, their assistants, the board and tasks that begin after something.
public sealed class OwnAgentsTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
    public void Dispose() => Files.DeleteTree(root);
    private static readonly DateTimeOffset Now = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly AccountLink Home = new("claude:made-up", Now);
    private OwnAgent Its(bool isAssistant = false) => new(Guid.NewGuid(), "Helper", Home, root, "Be short.") { IsAssistant = isAssistant };

    [Fact]
    public void What_is_saved_comes_back_and_a_damaged_list_is_never_written_over()
    {
        var list = new OwnAgents(root);
        Assert.Empty(list.Load());
        var its = Its(true).With(new(Now, "Hi", PlannedEnd.Done, "Hello", 3) { Session = "x" }, [new(Guid.NewGuid(), true, "Likes tea")]);
        list.Save([its]);
        var back = Assert.Single(list.Load());
        Assert.Equal((its.Runs[0], its.Ideas[0], its.Id), (back.Runs[0], back.Ideas[0], back.Id));
        var file = Path.Combine(root, OwnAgents.FileName);
        File.WriteAllText(file, "[{}]");
        Assert.Throws<GraftException>(() => list.Save([its]));
        Assert.Equal("[{}]", File.ReadAllText(file));
    }

    [Fact]
    public void An_assistant_gets_its_memory_and_only_offers_what_it_would_add()
    {
        var its = Its(true);
        AssistantMemory.Add(root, its.Id, "Likes tea");
        AssistantMemory.Add(root, its.Id, "Works in Berlin");
        var memory = AssistantMemory.Read(root, its.Id);
        Assert.Equal("- Likes tea\n- Works in Berlin\n", memory);
        var prompt = OwnAgentText.For(its, memory, " What now? ");
        Assert.Contains("Be short.", prompt);
        Assert.Contains("Works in Berlin", prompt);
        Assert.EndsWith("What now?", prompt);
        var (said, ideas) = OwnAgentText.Read(its, "Fine.\n\nREMEMBER: Has a cat\n- **SUGGEST:** Water it\n");
        Assert.Equal("Fine.", said);
        Assert.Equal([(true, "Has a cat"), (false, "Water it")], ideas.Select(i => (i.IsToRemember, i.Text)));
        // Nobody told another agent of these lines.
        Assert.Equal("REMEMBER: x", OwnAgentText.Read(Its(), "REMEMBER: x").Said);
        Assert.DoesNotContain("REMEMBER", OwnAgentText.For(Its(), "", "x"));
        AssistantMemory.Remove(root, its.Id);
        Assert.Equal("", AssistantMemory.Read(root, its.Id));
    }

    [Fact]
    public void The_model_goes_where_each_command_takes_it()
    {
        IReadOnlyList<string> Of(Provider app) => AgentRun.Arguments(app, "x", true, new("m1", "high"));
        Assert.Equal(["--model", "m1", "--effort", "high", "--print"], Of(Provider.Claude).Take(5));
        Assert.Equal(["exec", "--model", "m1", "--config", "model_reasoning_effort=high"], Of(Provider.ChatGpt).Take(5));
        Assert.Equal("-", Of(Provider.ChatGpt)[^1]);
        Assert.DoesNotContain("m1", Of(Provider.Antigravity));
        Assert.Throws<GraftException>(() => AgentRun.Arguments(Provider.Claude, "x", true, new("--dangerous")));
    }

    [Fact]
    public void A_task_after_something_pauses_and_has_a_most_for_each_day()
    {
        var its = new PlannedWork(Guid.NewGuid(), "", Home, root, "x", Now.DateTime, Repeats.Once) { After = new(WorkEvent.FileChanged, "a") { MostPerDay = 2 } };
        its = its.Set(Now, TimeZoneInfo.Utc);
        Assert.Equal((true, null), (its.IsOn, its.Next));
        its = its.Begun(Now, TimeZoneInfo.Utc);
        bool May(DateTimeOffset at) => its.After!.MayRun(at, its.Last, TimeZoneInfo.Utc);
        Assert.False(May(Now.AddMinutes(5)));
        Assert.True(May(Now.AddMinutes(16)));
        its = its.Begun(Now.AddMinutes(16), TimeZoneInfo.Utc);
        Assert.False(May(Now.AddHours(2)));
        Assert.True(May(Now.AddDays(1)));
        Assert.False(its.Off().IsOn);
        new PlannedWorks(root).Save([its]);
        Assert.Equal(its, Assert.Single(new PlannedWorks(root).Load()));
    }

    [Fact]
    public void A_card_that_was_cut_off_waits_to_be_looked_at()
    {
        var card = new BoardCard(Guid.NewGuid(), "Fix", "Fix it", Home, root).Begin(Now);
        var board = new TaskBoard(root);
        board.Save([card]);
        Assert.Equal((CardState.ToReview, PlannedEnd.None), (board.Load()[0].CutOff().State, board.Load()[0].CutOff().Ended));
        Assert.Equal(CardState.ToReview, card.Done(new(true, "ok", null, default)).State);
    }

    [Theory]
    [InlineData("Fix the total!", "fix-the-total")] [InlineData("…", "task")] [InlineData("../../x", "x")]
    public void A_copy_has_a_plain_name(string title, string name) => Assert.Equal(name, WorkCopy.NameOf(title));

    [Fact]
    public async Task Git_makes_a_copy_and_keeps_one_with_work_in_it()
    {
        if (WorkCopy.FindGit() is not { } git) return;
        var project = Directory.CreateDirectory(Path.Combine(root, "site")).FullName;
        void Git(string folder, params string[] words)
        {
            using var its = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(git, ["-c", "user.name=Made Up", "-c", "user.email=made@up.invalid", .. words]) { WorkingDirectory = folder, CreateNoWindow = true })!;
            its.WaitForExit();
            Assert.Equal(0, its.ExitCode);
        }
        Git(project, "init", "-q");
        File.WriteAllText(Path.Combine(project, "a.txt"), "1");
        Git(project, "add", "."); Git(project, "commit", "-qm", "first");
        var copy = await WorkCopy.MakeAsync(project, "Fix it", default);
        Assert.True(File.Exists(Path.Combine(copy.Folder, "a.txt")));
        Assert.StartsWith("omnigraft/fix-it-", copy.Branch);
        File.WriteAllText(Path.Combine(copy.Folder, "a.txt"), "2");
        await Assert.ThrowsAsync<GraftException>(() => WorkCopy.RemoveAsync(project, copy.Folder, default));
        Assert.True(Directory.Exists(copy.Folder));
        Git(copy.Folder, "commit", "-qam", "second");
        Assert.Empty(await WorkCopy.LeftOutAsync(copy.Folder, default));
        File.WriteAllText(Path.Combine(copy.Folder, ".gitignore"), "*.keys");
        Git(copy.Folder, "add", "."); Git(copy.Folder, "commit", "-qm", "third");
        File.WriteAllText(Path.Combine(copy.Folder, "my own.keys"), "1");
        Assert.Equal(["my own.keys"], await WorkCopy.LeftOutAsync(copy.Folder, default));
        await WorkCopy.RemoveAsync(project, copy.Folder, default);
        Assert.False(Directory.Exists(copy.Folder));
        await Assert.ThrowsAsync<GraftException>(() => WorkCopy.RemoveAsync(project, project, default));
        await Assert.ThrowsAsync<GraftException>(() => WorkCopy.MakeAsync(root, "x", default));
    }
}
