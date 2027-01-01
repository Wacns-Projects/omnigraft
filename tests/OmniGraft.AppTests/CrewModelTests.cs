using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// The person's own agents and the tasks on the board.
public sealed class CrewModelTests
{
    private readonly FakeBackend backend = new();
    private static readonly DateTimeOffset Now = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private readonly AccountRow row = new(new Account { Provider = Provider.Claude, Name = "work", DataDir = @"C:\made-up\data", HomeDir = @"C:\made-up\home", Created = Now }, true);
    private CrewModel Of() { SynchronizationContext.SetSynchronizationContext(new OneThread()); return new(backend, () => Now, () => [row], default); }
    private AccountLink Link => MainModel.LinkTo(row);
    private OwnAgent Agent(bool isAssistant = false) => new(Guid.NewGuid(), "Helper", Link, @"C:\made-up\notes", "Be short.") { IsAssistant = isAssistant, MayChange = true, Model = "small" };
    private BoardCard Card(string folder = @"C:\made-up\site") => new(Guid.NewGuid(), "Fix", "Fix it", Link, folder) { MayChange = true };

    [Fact]
    public async Task A_task_runs_and_then_waits_to_be_looked_at()
    {
        var crew = Of();
        var told = new List<string>();
        crew.Ended += (title, _, _) => told.Add(title);
        await crew.LoadAsync();
        var card = Card();
        Assert.Null(await crew.SaveCardAsync(card));
        Assert.Null(await crew.StartAsync(card));
        var its = Assert.Single(backend.Board);
        Assert.Equal((CardState.ToReview, PlannedEnd.Done, "Made-up answer", "made-up"), (its.State, its.Ended, its.Said, its.Session));
        Assert.Equal(("work", "Fix it", @"C:\made-up\site", true), (backend.Worked[0].Account, backend.Worked[0].Prompt, backend.Worked[0].Folder, backend.Worked[0].MayChange));
        Assert.True(crew.IsOurs("made-up"));
        Assert.Single(told);
        Assert.Single(crew.Columns[2].Cards);
        await crew.MoveAsync(its, CardState.Done);
        Assert.Equal(CardState.Done, backend.Board[0].State);
    }

    [Fact]
    public async Task Two_tasks_never_change_one_folder_at_once_but_a_copy_is_apart()
    {
        var crew = Of();
        await crew.LoadAsync();
        var (wait, one, two, apart) = (new TaskCompletionSource<AgentAnswer>(), Card(), Card(@"C:\made-up\site\part"), Card() with { WantsCopy = true });
        backend.Works = (_, stop) => wait.Task.WaitAsync(stop);
        foreach (var card in new[] { one, two, apart }) await crew.SaveCardAsync(card);
        var first = crew.StartAsync(one);
        Assert.Contains("works in this folder", await crew.StartAsync(two));
        var beside = crew.StartAsync(apart);
        Assert.True(crew.IsAtWork);
        for (var i = 0; i < 200 && backend.Worked.Count < 2; i++) await Task.Delay(10);
        Assert.Equal([@"C:\made-up\site", @"C:\made-up\site-copy"], backend.Worked.Select(w => w.Folder).Order());
        crew.Stop(one);
        await first;
        Assert.Equal(PlannedEnd.Failed, backend.Board.Single(c => c.Id == one.Id).Ended);
        wait.SetResult(new(true, "Done", null, default));
        await beside;
        Assert.False(crew.IsAtWork);
        Assert.Equal("omnigraft/made-up", backend.Board.Single(c => c.Id == apart.Id).Branch);
    }

    [Fact]
    public async Task A_copy_stays_with_its_project_and_says_what_goes_with_it()
    {
        var crew = Of();
        await crew.LoadAsync();
        var card = Card() with { WantsCopy = true, Copy = @"C:\made-up\site-copies\fix", Branch = "omnigraft/fix" };
        Assert.Null(CrewModel.WrongFolder(card, @"C:\made-up\site\"));
        var agent = Agent();
        await crew.SaveAgentAsync(agent);
        await crew.SaveCardAsync(card with { Agent = agent.Id });
        Assert.Contains("another project", await crew.StartAsync(card));
        Assert.Empty(backend.Worked);
        Assert.DoesNotContain("deleted", (await crew.AboutCopyAsync(card)).Question);
        backend.LeftOut = [.. Enumerable.Range(1, 9).Select(i => $"built{i}/")];
        var question = (await crew.AboutCopyAsync(card)).Question;
        Assert.Contains("built8/", question);
        Assert.EndsWith("and 1 more", question);
    }

    [Fact]
    public async Task An_assistant_only_remembers_what_the_person_agreed_to()
    {
        var crew = Of();
        await crew.LoadAsync();
        var its = Agent(true);
        await crew.SaveAgentAsync(its);
        backend.Memories[its.Id] = "- Likes tea\n";
        backend.Works = (_, _) => Task.FromResult(new AgentAnswer(true, "Fine.\nREMEMBER: Has a cat\nSUGGEST: Water the cat", null, default));
        var card = Card() with { Agent = its.Id };
        await crew.SaveCardAsync(card);
        await crew.StartAsync(card);
        Assert.Contains("Likes tea", backend.Worked[0].Prompt);
        Assert.Equal((@"C:\made-up\notes", "small"), (backend.Worked[0].Folder, backend.Worked[0].With.Model));
        Assert.Equal("Fine.", backend.Board[0].Said);
        Assert.Equal("- Likes tea\n", backend.Memories[its.Id]);
        var ideas = crew.Agents[0].Ideas;
        Assert.Equal(2, ideas.Count);
        await crew.DecideAsync(ideas[0], true);
        await crew.DecideAsync(ideas[1], true);
        Assert.Equal("- Likes tea\n- Has a cat\n", backend.Memories[its.Id]);
        Assert.Equal(CardState.ToDo, backend.Board.Single(c => c.Text == "Water the cat").State);
        Assert.Empty(backend.OwnAgents[0].Ideas);
        await crew.RemoveAgentAsync(its);
        Assert.Empty(backend.Memories);
        Assert.False(crew.Columns[0].Cards[0].CanStart);
    }

    [Fact]
    public async Task What_was_cut_off_says_so_and_a_damaged_board_is_left_alone()
    {
        backend.Board = [Card().Begin(Now)];
        var crew = Of();
        await crew.LoadAsync();
        Assert.Equal(CardState.ToReview, backend.Board[0].State);
        backend.BoardIsDamaged = true;
        var other = Of();
        await other.LoadAsync();
        Assert.NotEqual("", other.BoardProblem);
        Assert.NotNull(await other.SaveCardAsync(Card()));
        Assert.Single(backend.Board);
    }
}
