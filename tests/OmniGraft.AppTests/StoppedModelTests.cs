using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed class StoppedModelTests
{
    private static readonly DateTimeOffset Noon = new(2030, 5, 14, 12, 0, 0, default);
    private static readonly Account Home = new() { Provider = Provider.Claude, Name = "work", DataDir = @"C:\a", HomeDir = @"C:\b" };
    private readonly FakeBackend backend = new();
    private readonly Dictionary<string, DateTimeOffset> resumed = [];
    private DateTimeOffset time = Noon;
    private readonly StoppedModel model;

    public StoppedModelTests()
    {
        SynchronizationContext.SetSynchronizationContext(new OneThread());
        model = new(backend, () => [Home], () => time) { Resumed = resumed, RoomOf = _ => "there is room again" };
    }

    internal static StoppedSession One(int number, string why = "", StopKind kind = StopKind.CutOff, Account? home = null, string title = "Fix the checkout", string folder = @"C:\work\shop") =>
        new(new(home ?? Home, $"id{number}", $@"C:\b\{number}.jsonl", title, folder, Noon), kind, Noon.AddMinutes(-number)) { WhyNot = why };

    [Fact]
    public async Task A_line_says_how_many_and_nothing_is_chosen_yet()
    {
        await model.LookAsync();
        Assert.Equal(("", false, true), (model.Line, model.HasStopped, model.IsEmpty));
        backend.CutOff.AddRange([One(2, "Its folder is gone."), One(1), One(3, kind: StopKind.AtLimit)]);
        await model.LookAsync();
        Assert.Equal("3 sessions stopped in the middle of their work.", model.Line);
        Assert.Equal(["id1", "id2", "id3"], model.Rows.Select(r => r.Session.Chat.Id));
        Assert.Equal([true, false, true], model.Rows.Select(r => r.HasBox));
        Assert.DoesNotContain(model.Rows, r => r.IsChosen);
        Assert.False(model.CanContinue);
        Assert.StartsWith("Cut off at work, ", model.Rows[0].Facts);
        Assert.StartsWith("Stopped at a limit, ", model.Rows[2].Facts);
        Assert.EndsWith(" · there is room again", model.Rows[2].Facts);
        Assert.DoesNotContain("room", model.Rows[0].Facts);
        // The rows stay the same ones, so the keyboard stays where it is.
        var row = model.Rows[0];
        await model.LookAsync();
        Assert.Same(row, model.Rows[0]);
        Assert.Empty(backend.Continued);
    }

    [Fact]
    public async Task Only_the_chosen_ones_are_opened_and_each_says_what_happened()
    {
        backend.CutOff.AddRange([One(1), One(2), One(3), One(4, "Its folder is gone.")]);
        backend.Continuing = s => s.Chat.Id == "id2" ? "It was opened meanwhile." : "";
        await model.LookAsync();
        (model.Rows[0].IsChosen, model.Rows[1].IsChosen) = (true, true);
        Assert.Equal("_Continue 2 sessions", model.ContinueText);
        Assert.Equal("1 of 2 were opened.", await model.ContinueAsync());
        Assert.Equal(["id1"], backend.Continued.Select(s => s.Chat.Id));
        Assert.Equal(["Opened in a terminal. Write to it to go on.", "It was opened meanwhile.", "", ""], model.Rows.Select(r => r.Answer));
        Assert.Equal([false, true, true, false], model.Rows.Select(r => r.CanChoose));
        Assert.StartsWith("3 sessions", model.Line);
        model.ChooseAll();
        Assert.Equal([false, true, true, false], model.Rows.Select(r => r.IsChosen));
    }

    [Fact]
    public async Task None_is_opened_twice()
    {
        backend.CutOff.AddRange([One(1), One(2)]);
        await model.LookAsync();
        model.ChooseAll();
        // Meanwhile it was opened from its conversation, so the person is asked.
        resumed[model.Rows[1].Session.Chat.Key] = Noon;
        var asked = new List<string>();
        model.Confirm = text => { asked.Add(text); return false; };
        Assert.Equal("", await model.ContinueAsync());
        Assert.Contains("“Fix the checkout” already", Assert.Single(asked));
        Assert.Empty(backend.Continued);
        model.Rows[1].IsChosen = false;
        await model.ContinueAsync();
        Assert.Equal("", await model.ContinueAsync());
        Assert.Equal(["id1"], backend.Continued.Select(s => s.Chat.Id));
        // However long the tools wait with a question of their own, it isn't offered as if nothing had happened.
        time += TimeSpan.FromHours(3);
        model.Forget();
        await model.LookAsync();
        // The way to the list stays, without a number to go on with.
        Assert.Equal(("2 stopped sessions were opened already.", "Stopped sessions…", true, false), (model.Line, model.ShortLine, model.HasStopped, model.HasSeveral));
        Assert.All(model.Rows, r => Assert.Contains("OmniGraft opened it", r.Notes));
        model.ChooseAll();
        Assert.False(model.CanContinue);
        // The terminal was closed without a word, so the person can still choose it.
        model.Rows[0].IsChosen = true;
        model.Confirm = _ => true;
        await model.ContinueAsync();
        Assert.Equal(["id1", "id1"], backend.Continued.Select(s => s.Chat.Id));
        // It went on and stopped again.
        backend.CutOff[0] = backend.CutOff[0] with { At = time.AddMinutes(5) };
        await model.LookAsync();
        Assert.Equal("1 session stopped in the middle of its work.", model.Line);
    }

    [Theory]
    [InlineData(Provider.Claude, StopKind.AtLimit, true), InlineData(Provider.Claude, StopKind.CutOff, true), InlineData(Provider.ChatGpt, StopKind.AtLimit, true)]
    // A line that the app writes when it opens moves these, too.
    [InlineData(Provider.ChatGpt, StopKind.CutOff, false), InlineData(Provider.Kimi, StopKind.CutOff, false), InlineData(Provider.Grok, StopKind.CutOff, false)]
    public async Task One_that_stopped_again_right_after_it_was_opened_counts_again(Provider app, StopKind kind, bool counts)
    {
        backend.CutOff.Add(One(1, home: Home with { Provider = app }));
        await model.LookAsync();
        model.ChooseAll();
        await model.ContinueAsync();
        Assert.Equal("1 stopped session was opened already.", model.Line);
        time += TimeSpan.FromMinutes(5);
        backend.CutOff[0] = backend.CutOff[0] with { Kind = kind, At = Noon.AddMinutes(1) };
        model.Forget();
        await model.LookAsync();
        Assert.Equal(counts ? "1 session stopped in the middle of its work." : "1 stopped session was opened already.", model.Line);
        Assert.Equal(counts, Assert.Single(model.Rows).Notes.Length == 0);
    }

    [Fact]
    public async Task What_to_know_before_stands_in_the_row_and_is_spoken()
    {
        backend.CutOff.Add(One(1) with { Folder = @"C:\main", Later = "A task was scheduled in it." });
        await model.LookAsync();
        var row = Assert.Single(model.Rows);
        Assert.Equal(@"Its folder is gone, so it opens in C:\main. A task was scheduled in it.", row.Notes);
        Assert.Contains("A task was scheduled in it", row.Spoken);
        row.IsChosen = true;
        await model.ContinueAsync();
        Assert.Equal(@"Opened in a terminal, in C:\main. Write to it to go on.", row.Answer);
        Assert.EndsWith("Write to it to go on", row.Spoken);
    }

    [Fact]
    public async Task What_changed_before_opening_is_looked_at_again()
    {
        backend.CutOff.Add(One(1));
        await model.LookAsync();
        model.ChooseAll();
        backend.Continuing = _ => { backend.CutOff[0] = backend.CutOff[0] with { Later = "A task was scheduled in it." }; return "It wasn’t opened, as something changed."; };
        await model.ContinueAsync();
        var row = Assert.Single(model.Rows);
        Assert.Equal((true, "It wasn’t opened, as something changed.", "A task was scheduled in it."), (row.HasFailed, row.Answer, row.Notes));
        Assert.Contains("something changed", row.HideHelp);
    }

    [Fact]
    public async Task It_looks_once_a_minute_and_at_once_when_a_session_has_ended()
    {
        var agent = new Agent(Home, "one", AgentState.Working, null);
        await model.FollowAsync([agent], default);
        await model.FollowAsync([agent], default);
        Assert.Equal(1, backend.StoppedLooks);
        time += StoppedModel.LooksAgain;
        await model.FollowAsync([agent], default);
        Assert.Equal(2, backend.StoppedLooks);
        await model.FollowAsync([], default);
        Assert.Equal(3, backend.StoppedLooks);
        // What is shown stays when a look fails.
        backend.CutOff.Add(One(1));
        await model.LookAsync();
        backend.StoppedProblem = new IOException();
        await model.LookAsync();
        Assert.Single(model.Rows);
    }

    [Fact]
    public async Task One_can_be_taken_off_the_list()
    {
        backend.CutOff.AddRange([One(1), One(2)]);
        await model.LookAsync();
        await model.HideAsync(model.Rows[0]);
        Assert.Equal("id1", Assert.Single(backend.NoLongerListed).Chat.Id);
        Assert.Equal("id2", Assert.Single(model.Rows).Session.Chat.Id);
        Assert.StartsWith("1 session ", model.Line);
        Assert.Empty(backend.Continued);
    }

    [Fact]
    public async Task Whether_there_is_room_again_is_only_said_from_figures_after_the_stop()
    {
        var (now, clock) = (AppTests.Now, AppTests.Now);
        var fake = new FakeBackend { EveryoneSignedIn = true };
        fake.Limits["work"] = [new("5-hour", 0, now.AddHours(2)), new("weekly", 60, now.AddDays(3))];
        var main = new MainModel(fake, () => clock);
        await main.LoadAsync();
        await main.RefreshAsync();
        var home = main.Rows.First(r => r.Account.Provider == Provider.Claude && r.RealName == "work").Account;
        var its = One(1, kind: StopKind.AtLimit, home: home) with { At = now.AddMinutes(-20) };
        Assert.Equal("room again in 2 h 0 min", main.RoomOf(its));
        // The limit has reset since it was read.
        clock = now.AddHours(3);
        Assert.Equal("there is room again", main.RoomOf(its));
        fake.Limits["work"] = [new("5-hour", 80, now.AddHours(6))];
        await main.RefreshAsync();
        Assert.Equal("there is room again", main.RoomOf(its));
        // It stopped after that reading, which knew nothing of it.
        Assert.Equal("", main.RoomOf(its with { At = clock.AddMinutes(1) }));
        Assert.Equal("", main.RoomOf(One(1, kind: StopKind.AtLimit)));
        // One for a single model can be what stopped it.
        clock = clock.AddMinutes(30);
        fake.Limits["work"] = [new("5-hour", 80, now.AddHours(6)), new("Opus weekly", 0, clock.AddHours(5)) { Extra = true, Covers = "Opus" }];
        await main.RefreshAsync();
        Assert.Equal("its limit “Opus weekly” is used up, room again in 5 h 0 min", main.RoomOf(its));
        clock = clock.AddHours(5.5);
        Assert.Equal("there is room again", main.RoomOf(its));
    }

    [Fact]
    public void The_cached_text_is_told_by_the_time_that_is_left()
    {
        var hour = new PromptCache(Noon, TimeSpan.FromHours(1));
        Assert.Equal("", AgentsModel.CacheOf(null, Noon));
        Assert.Equal("Its cached text runs out in 40 min, if you write nothing.", AgentsModel.CacheOf(hour, Noon.AddMinutes(20)));
        Assert.Equal("Its cached text runs out in 5 min. After that, the next message costs more.", AgentsModel.CacheOf(hour, Noon.AddMinutes(55)));
        Assert.Equal("Its cached text has run out, so the next message costs more.", AgentsModel.CacheOf(hour, Noon.AddMinutes(60)));
    }
}
