using System.Text.Json;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// Conversations that are held in OmniGraft, with a made-up agent.
public class LiveModelTests
{
    private static readonly string Folder = AppContext.BaseDirectory;
    private readonly FakeBackend backend = new();
    private readonly Settings settings = new();
    private readonly List<AccountRow> rows = [Row("claude", Provider.Claude), Row("codex", Provider.ChatGpt)];
    private int saves;

    private static AccountRow Row(string name, Provider app) => new(new Account { Name = name, Provider = app, DataDir = Path.Combine(AppContext.BaseDirectory, "made-up", name), HomeDir = Path.Combine(AppContext.BaseDirectory, "made-up", name, "cli"), Created = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero) }, true);
    /// What the agent tells is heard at once, and not some time later on another thread.
    private static void AtOnce() => SynchronizationContext.SetSynchronizationContext(null);
    private LiveModel Chat() { AtOnce(); return new(backend, () => rows, () => new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero), default) { Folder = Folder, Together = TimeSpan.Zero }; }
    private LiveDesk Desk() { AtOnce(); return new(backend, () => rows, () => DateTimeOffset.UtcNow, default, settings, () => saves++); }
    private async Task<(LiveModel, FakeLive)> Begun()
    {
        var its = Chat();
        Assert.True(await its.BeginAsync(), its.Problem);
        var agent = backend.Live[^1];
        agent.Tell(new LiveNamed("s1"));
        return (its, agent);
    }
    private static LiveQuestion Asks(string json, bool isForPerson = false, string id = "q1") =>
        new(id, isForPerson ? "AskUserQuestion" : "Bash", JsonSerializer.Deserialize<JsonElement>(json), [new("yes", LiveAnswerKind.Allow), new("more", LiveAnswerKind.AllowMore, "Always in this folder"), new("no", LiveAnswerKind.Deny)]);

    [Fact]
    public async Task A_reply_grows_in_one_step_and_a_result_joins_its_command()
    {
        var (its, agent) = await Begun();
        its.Draft = "  Do it  ";
        await its.SendAsync();
        Assert.Equal(("Do it", "", "Do it"), (agent.Sent.Single().Text, its.Draft, its.Title));
        agent.Tell(new LiveBegan());
        Assert.True(its.IsWorking && its.IsAtWork && its.CanStop);
        agent.Tell(new LiveSaid("m", StepKind.Reply, "Hel", false));
        agent.Tell(new LiveSaid("m", StepKind.Reply, "lo", false));
        agent.Tell(new LiveStep(new(StepKind.Command, null, "", "npm test", default) { Call = "c" }));
        agent.Tell(new LiveStep(new(StepKind.Result, null, "", "1 failed", default) { Call = "c", Failed = true }));
        agent.Tell(new LiveEnded(LiveEnd.Done));
        Assert.Equal(["Do it", "Hello", "npm test"], its.Rows.Select(r => r.Step.Text));
        Assert.True(its.Rows[2].Failed);
        Assert.Equal(["npm test", "1 failed"], its.Rows[2].Texts.Select(t => t.Step.Text));
        // The whole text takes the place of its parts, and a new turn begins a new step.
        agent.Tell(new LiveSaid("m", StepKind.Reply, "Again", true));
        Assert.Equal(4, its.Rows.Count);
        Assert.False(its.IsAtWork);
    }

    [Fact]
    public async Task What_is_sent_meanwhile_waits_and_is_held_back_after_a_stop()
    {
        var (its, agent) = await Begun();
        async Task Send(string text) { its.Draft = text; await its.SendAsync(); }
        await Send("one");
        agent.Tell(new LiveBegan());
        await Send("two");
        await Send("three");
        its.Earlier(its.Waiting[1]);
        Assert.Equal(["three", "two"], its.Waiting.Select(w => w.Text));
        agent.Tell(new LiveEnded(LiveEnd.Done));
        Assert.Equal(["one", "three"], agent.Sent.Select(s => s.Text));
        agent.Tell(new LiveBegan());
        await its.StopAsync();
        agent.Tell(new LiveEnded(LiveEnd.Stopped));
        Assert.Equal((2, true, true), (agent.Sent.Count, its.HasHeldBack, its.IsAtWork));
        its.Edit(its.Waiting[0]);
        Assert.Equal(("two", 0), (its.Draft, its.Waiting.Count));
        Assert.Contains("stop", agent.Did);
    }

    [Fact]
    public async Task One_that_does_not_say_that_it_begins_is_at_work_too()
    {
        var (its, agent) = await Begun();
        agent.IsWorking = true;
        foreach (var text in new[] { "one", "two" }) { its.Draft = text; await its.SendAsync(); }
        Assert.Equal((1, 1, true), (agent.Sent.Count, its.Waiting.Count, its.CanStop));
        agent.Tell(new LiveEnded(LiveEnd.Stopped));
        Assert.True(its.IsPaused);
        // With nothing left to hold back, the next one waits for its turn as usual.
        its.Remove(its.Waiting[0]);
        Assert.False(its.IsPaused);
        foreach (var text in new[] { "three", "four" }) { its.Draft = text; await its.SendAsync(); }
        agent.Tell(new LiveEnded(LiveEnd.Done));
        Assert.Equal(["one", "three", "four"], agent.Sent.Select(s => s.Text));
    }

    [Fact]
    public async Task Each_button_says_what_the_agent_called_it_and_a_rule_that_is_cut_has_none()
    {
        var (its, agent) = await Begun();
        LiveQuestion Of(string id, params LiveAnswer[] answers) => Asks("""{"command":"x"}""", id: id) with { Answers = answers, Tool = new string('t', 300) };
        agent.Tell(new LiveAsked(Of("a", new("1", LiveAnswerKind.Allow, "Go with plan A"), new("2", LiveAnswerKind.Allow, "Go with plan B"), new("3", LiveAnswerKind.Deny, "Revise"))));
        Assert.Equal(["Go with plan A", "Go with plan B", "Revise"], its.Ask!.Buttons.Select(b => b.Text));
        Assert.Contains(its.Ask.Fields, f => f.Text.Length == 300);
        agent.Tell(new LiveUnasked("a"));
        agent.Tell(new LiveAsked(Of("b", new("1", LiveAnswerKind.Allow), new("2", LiveAnswerKind.AllowMore, new string('r', 300)), new("3", LiveAnswerKind.Deny))));
        Assert.Equal(["Allow once", "Deny"], its.Ask!.Buttons.Select(b => b.Text));
    }

    [Fact]
    public async Task What_was_open_comes_back_and_what_cannot_be_read_now_is_not_forgotten()
    {
        var link = MainModel.LinkTo(rows[0]);
        rows.Add(Row("other", Provider.Claude));
        Chat Of(string id) => new(rows[0].Account, id, @"C:\made-up.jsonl", "Made up", Folder, DateTimeOffset.UnixEpoch);
        backend.Conversations["claude"] = new([Of("a"), Of("b")]);
        backend.ChatProblems["other"] = new IOException("Made-up trouble");
        settings.OpenTalks = [new(link, "a", Folder) { Model = "small", Thinking = "high" }, new(link, "gone", Folder), new(MainModel.LinkTo(rows[2]), "c", Folder), new(link, "b", Folder)];
        var desk = Desk();
        await Task.WhenAll(desk.RestoreAsync(), desk.RestoreAsync());
        Assert.Equal(["a", "b"], desk.Tabs.Select(t => t.Session));
        Assert.Equal(("small", "high"), (desk.Tabs[0].Model, desk.Tabs[0].Thinking));
        Assert.Equal(["a", "b", "c"], settings.OpenTalks.Select(t => t.Id));
        await desk.EndAsync();
        Assert.Equal(["a", "b", "c"], settings.OpenTalks.Select(t => t.Id));

        // Closed while they still come back.
        using var go = new ManualResetEventSlim();
        backend.LoadingChats = _ => go.Wait(TimeSpan.FromSeconds(20));
        var late = desk.RestoreAsync();
        await desk.EndAsync();
        go.Set();
        await late;
        Assert.Empty(desk.Tabs);
        Assert.Equal(3, settings.OpenTalks.Count);
    }

    [Fact]
    public void A_tab_that_has_not_begun_loses_the_role_it_had()
    {
        var desk = Desk();
        var its = desk.New(Folder)!;
        (its.Agent, its.AgentName, its.Instructions, its.Mode, its.Model) = (Guid.NewGuid(), "Tester", "Only look.", LiveMode.ReadOnly, "small");
        Assert.Same(its, desk.New("", rows[1].Account));
        Assert.Equal((null, "", "", LiveMode.Ask, null, rows[1]), (its.Agent, its.AgentName, its.Instructions, its.Mode, its.Model, its.Account));
    }

    [Fact]
    public async Task What_could_not_be_sent_stays_in_the_box()
    {
        var (its, agent) = await Begun();
        agent.Trouble = new GraftException("It said no.");
        its.Draft = "keep me";
        await its.SendAsync();
        Assert.Equal(("keep me", 0), (its.Draft, its.Rows.Count));
        Assert.Contains("It said no.", its.Problem);
    }

    [Fact]
    public async Task It_goes_on_by_its_ID_after_the_command_ended()
    {
        var (its, agent) = await Begun();
        agent.Tell(new LiveClosed("It ended."));
        Assert.Equal("It ended.", its.Problem);
        its.Draft = "on";
        await its.SendAsync();
        Assert.Equal((2, "s1"), (backend.Live.Count, backend.Live[1].Start.Session));
        // What the first one still says doesn't count.
        agent.Tell(new LiveBegan());
        Assert.False(its.IsWorking);
    }

    [Fact]
    public async Task Nothing_is_allowed_before_it_was_seen_or_with_a_reason()
    {
        var (its, agent) = await Begun();
        agent.Tell(new LiveAsked(Asks("""{"command":"cat .env"}""")));
        var ask = its.Ask!;
        Assert.Equal(["Allow once", "Deny", "Always in this folder"], ask.Buttons.Select(b => b.Text));
        Assert.NotEmpty(ask.SecretLine);
        Assert.DoesNotContain(ask.Buttons, b => b.CanPress);
        ask.Unlock();
        Assert.Equal(["Deny"], ask.Buttons.Where(b => b.CanPress).Select(b => b.Text));
        await its.AnswerAsync(ask.Buttons[0]);
        Assert.DoesNotContain(agent.Did, d => d.StartsWith("q1"));
        ask.SeenAll();
        Assert.All(ask.Buttons, b => Assert.True(b.CanPress));
        ask.Why = "Use the example";
        Assert.False(ask.Buttons[0].CanPress);
        await its.AnswerAsync(ask.Buttons[1]);
        Assert.Contains("q1 no Use the example", agent.Did);
        Assert.Null(its.Ask);
    }

    [Fact]
    public async Task A_question_needs_an_answer_and_one_that_cannot_be_shown_is_only_declined()
    {
        var (its, agent) = await Begun();
        agent.Tell(new LiveAsked(Asks("""{"questions":[{"question":"Which?","header":"H","multiSelect":false,"options":[{"label":"A","description":""},{"label":"B","description":""}]}]}""", true)));
        agent.Tell(new LiveAsked(Asks("""{"odd":1}""", true, "q2")));
        var ask = its.Ask!;
        ask.Unlock(); ask.SeenAll();
        Assert.Equal(["Send answers", "Deny"], ask.Buttons.Select(b => b.Text));
        Assert.False(ask.Buttons[0].CanPress);
        ask.Questions[0].Options[1].IsChosen = true;
        Assert.True(ask.Buttons[0].CanPress);
        await its.AnswerAsync(ask.Buttons[0]);
        Assert.Contains("q1 yes Which?=B", agent.Did);
        its.Ask!.Unlock(); its.Ask.SeenAll();
        Assert.Equal([false, true], its.Ask.Buttons.Select(b => b.CanPress));
        agent.Tell(new LiveUnasked("q2"));
        Assert.Null(its.Ask);
    }

    [Fact]
    public async Task The_model_is_chosen_by_the_person_and_not_by_the_list()
    {
        var (its, agent) = await Begun();
        LiveOffer Offer(string now) => new([new(LiveChoiceKind.Model, now, [new("a", "A"), new("b", "B")])]);
        agent.Tell(Offer("a"));
        Assert.Equal(("a", true, false), (its.Model, its.HasModels, its.HasLevels));
        its.Model = null;
        Assert.Equal("a", its.Model);
        its.Model = "b";
        agent.Tell(Offer("b"));
        Assert.Equal(["Model b"], agent.Did);
    }

    [Fact]
    public async Task Earlier_prompts_come_back_and_a_quote_is_marked()
    {
        var (its, agent) = await Begun();
        foreach (var text in new[] { "one", "two" }) { its.Draft = text; await its.SendAsync(); agent.Tell(new LiveBegan()); agent.Tell(new LiveEnded(LiveEnd.Done)); }
        var at = 0;
        Assert.Equal(["two", "one", null, "two", ""], new[] { 1, 1, 1, -1, -1 }.Select(by => its.Recall(ref at, by)));
        its.Quote("a\nb");
        Assert.Equal("> a\n> b\n\n", its.Draft);
    }

    [Fact]
    public async Task Tabs_are_kept_by_their_ID_and_closed_ones_are_forgotten()
    {
        var desk = Desk();
        var its = desk.New(Folder)!;
        Assert.Same(its, desk.New());
        Assert.True(await its.BeginAsync(), its.Problem);
        Assert.Empty(settings.OpenTalks);
        backend.Live[^1].Tell(new LiveNamed("s1"));
        Assert.Equal(("s1", Folder), (settings.OpenTalks.Single().Id, settings.OpenTalks.Single().Folder));
        var other = desk.New()!;
        Assert.Equal(Folder, other.Folder);
        desk.Split(other);
        Assert.Equal((its, other, other), (desk.Left, desk.Right, desk.Active));
        await desk.CloseAsync(its);
        Assert.Equal((other, null, other), (desk.Left, desk.Right, desk.Active));
        Assert.Empty(settings.OpenTalks);
        Assert.Contains("closed", backend.Live[0].Did);
    }

    [Fact]
    public async Task Without_a_folder_or_an_account_nothing_starts()
    {
        var its = Chat();
        its.Folder = "";
        Assert.False(await its.BeginAsync());
        Assert.NotEmpty(its.Problem);
        its.Folder = Path.Combine(Folder, "not there");
        Assert.False(await its.BeginAsync());
        Assert.Empty(backend.Live);
        backend.LiveProblem = new GraftException("Not signed in.");
        its.Folder = Folder;
        Assert.False(await its.BeginAsync());
        Assert.Contains("Not signed in.", its.Problem);
        Assert.True(its.IsNew);
    }
}
