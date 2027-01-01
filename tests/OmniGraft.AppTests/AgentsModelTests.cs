using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed class AgentsModelTests
{
    private static readonly DateTimeOffset Noon = new(2030, 5, 14, 12, 0, 0, default);
    private static readonly Account Home = new() { Provider = Provider.Claude, Name = "work", DataDir = @"C:\a", HomeDir = @"C:\b" };
    private readonly FakeBackend backend = new();
    private readonly AgentsModel model;
    private DateTimeOffset now = Noon;

    public AgentsModelTests()
    {
        SynchronizationContext.SetSynchronizationContext(new OneThread());
        model = new(backend, () => [Home], () => now, default);
    }

    private static Agent One(string id, AgentState state, int minutes = 5, params string[] steps) => new(Home, id, state, Noon.AddMinutes(-minutes))
        { Folder = @"C:\work\shop", Steps = steps, Process = 7, Started = Noon, Chat = new(Home, id, @"C:\b\" + id, "Chat " + id, @"C:\work\shop", Noon) };

    [Fact]
    public async Task EveryStateHasItsHeadingAndTone()
    {
        backend.Sessions = _ => [One("a", AgentState.Waiting), One("w", AgentState.Working), One("i", AgentState.Idle), One("u", AgentState.Unknown)];
        await model.LookAsync();
        Assert.Equal([("Waiting for you (1)", "Waiting"), ("Working (1)", "Working"), ("Finished (1)", "Idle"), ("State unknown (1)", "Unknown")], model.Rows.Select(r => (r.Heading, r.Tone)));
    }

    [Fact]
    public async Task TheChosenSessionSaysWhatItNeedsOfThePc()
    {
        ProgramUse use = new(640L << 20, 3.2, 4);
        backend.Sessions = _ => [One("a", AgentState.Working) with { Use = use }, One("b", AgentState.Working) with { Process = 8, Use = use with { Processor = 0.2, Sessions = 2 } }, One("c", AgentState.Working) with { Process = 0 }];
        await model.LookAsync();
        Assert.Equal(["Needs 640 MB of memory and 3% of the processor", "Its program needs 640 MB of memory and less than 1% of the processor, for 2 sessions together", ""], model.Rows.Select(r => r.NeedsText));
        Assert.Equal("All open sessions of this account need 1.3 GB of memory and 3% of the processor", model.Rows[0].AccountNeeds);
        backend.Sessions = _ => [One("a", AgentState.Working) with { Use = use with { Processor = null } }];
        await model.LookAsync();
        Assert.Equal(("Needs 640 MB of memory", ""), (model.Rows[0].NeedsText, model.Rows[0].AccountNeeds));
    }

    [Fact]
    public async Task RowsStandUnderTheirStateAndStayTheSameWhenTheyMove()
    {
        backend.Sessions = _ => [One("a", AgentState.Waiting) with { WaitingFor = "permission" }, One("b", AgentState.Working, 90, "one", "two"), One("c", AgentState.Working, 0)];
        Assert.Equal("Looking…", model.Status);
        await model.LookAsync();
        Assert.Equal(["Waiting for you (1)", "Working (2)", ""], model.Rows.Select(r => r.Heading));
        Assert.Equal(["5 min", "1 h 30 min", "just now"], model.Rows.Select(r => r.Time));
        Assert.Equal("1 waits for you, 2 are working.", model.Status);
        Assert.Equal("Claude: work · shop · waiting for: permission", model.Rows[0].Detail);
        Assert.Equal("Chat b, Working, 1 h 30 min, Claude work, shop, two", model.Rows[1].Spoken);

        var (chosen, told) = (model.Rows[1], 0);
        model.Told += () => told++;
        model.Selected = chosen;
        await model.LookAsync();
        Assert.Equal(0, told);
        backend.Sessions = _ => [One("b", AgentState.Waiting), One("a", AgentState.Idle)];
        await model.LookAsync();
        Assert.Equal((1, "1 waits for you, 1 has finished."), (told, model.Status));
        Assert.Same(chosen, model.Rows[0]);
        Assert.Same(chosen, model.Selected);

        backend.Sessions = _ => [One("a", AgentState.Idle)];
        await model.LookAsync();
        Assert.Same(model.Rows[0], model.Selected);
    }

    [Theory]
    [InlineData(Provider.Kimi, "Kimi has no official way"), InlineData(Provider.Grok, "Grok has no official way")]
    public async Task Where_nothing_can_be_sent_a_line_says_so_in_place_of_the_box(Provider app, string says)
    {
        Account home = new() { Provider = app, Name = "work", DataDir = @"C:\a", HomeDir = @"C:\b" };
        backend.Sessions = _ => [One("a", AgentState.Waiting), new(home, "k", AgentState.Working, Noon) { Terminal = 7 }];
        await model.LookAsync();
        Assert.Equal("", model.NoMessages);
        model.Selected = model.Rows[1];
        Assert.StartsWith(says, model.NoMessages);
        Assert.Equal((false, false, false, true, ""), (model.HasMessages, model.CanSend, model.CanStop, model.CanGo, model.MessageStatus));
        // Its window isn't one of Codex.
        backend.ShowingSession = _ => false;
        await model.GoAsync();
        Assert.Equal("Its window wasn’t found. It may run without one.", model.Problem);
    }

    [Fact]
    public async Task OnlyAProgramThatIsKnownIsStoppedAndOnlyAfterAsking()
    {
        backend.Sessions = _ => [One("a", AgentState.Working), One("b", AgentState.Idle) with { Process = 0 }];
        await model.LookAsync();
        await model.StopAsync();
        Assert.Empty(backend.Stopped);
        var asked = "";
        model.Confirm = text => { asked = text; return true; };
        await model.StopAsync();
        Assert.Contains("“Chat a”", asked);
        Assert.Equal(("a", "It was stopped."), (Assert.Single(backend.Stopped).Id, model.Problem));
        backend.StopResult = StopResult.Around;
        await model.StopAsync();
        Assert.StartsWith("OmniGraft was started from this session", model.Problem);
        backend.Stopped.RemoveAt(1);
        model.Selected = model.Rows[1];
        Assert.False(model.CanStop);
        await model.StopAsync();
        Assert.Single(backend.Stopped);
    }

    [Fact]
    public async Task OneThatWasStoppedIsGoneAlsoWhenALookWasUnderWay()
    {
        backend.Sessions = _ => [One("a", AgentState.Working), One("b", AgentState.Idle)];
        await model.LookAsync();
        model.Confirm = _ => true;
        using ManualResetEventSlim hasRead = new(), goOn = new();
        // The look of the timer, which has read the list when the session is stopped.
        backend.Sessions = _ => { hasRead.Set(); goOn.Wait(TimeSpan.FromSeconds(30)); return [One("a", AgentState.Working), One("b", AgentState.Idle)]; };
        var before = model.LookAsync();
        Assert.True(await Task.Run(() => hasRead.Wait(TimeSpan.FromSeconds(30))));
        backend.Sessions = _ => [One("b", AgentState.Idle)];
        var stopping = model.StopAsync();
        for (var i = 0; model.Problem.Length == 0; i++) { Assert.True(i < 2000); await Task.Delay(5); }
        goOn.Set();
        await stopping;
        Assert.Equal(("It was stopped.", "b"), (model.Problem, Assert.Single(model.Rows).Agent.Id));
        await before;
    }

    private static Agent OfCodex(string id, AgentState state = AgentState.Idle) => One(id, state) with { Home = Home with { Provider = Provider.ChatGpt }, IsOnScreen = true, Process = 0 };

    [Fact]
    public async Task AMessageGoesToTheChosenSessionAndIsFollowed()
    {
        var sent = new List<(string Id, string Text)>();
        backend.Sending = (agent, text) => { sent.Add((agent.Id, text)); return Task.FromResult<AgentMessage>(new CodexMessage(agent, text, "1") { State = MessageState.Waiting }); };
        backend.Sessions = _ => [OfCodex("a"), OfCodex("b", AgentState.Working), One("c", AgentState.Idle), OfCodex("d") with { HasPlan = true }, OfCodex("e") with { IsOnScreen = false }];
        await model.LookAsync();
        Assert.Equal([true, true, false, true, false], model.Rows.Select(r => { model.Selected = r; return model.CanWrite; }));
        model.Selected = model.Rows[3];
        model.Message = "Go on";
        Assert.Equal((false, true), (model.CanSend, model.MessageStatus.Contains("plan")));
        model.Selected = model.Rows[0];
        // What was written for one is never sent to another.
        Assert.Equal(("", false), (model.Message, model.CanSend));
        model.Message = "Go on";
        await model.SendAsync();
        Assert.Equal([("a", "Go on")], sent);
        Assert.Equal(("", "Left for Codex.", true), (model.Message, model.MessageStatus, model.CanTakeBack));
        // The next one has to wait until this one was taken.
        model.Message = "More";
        Assert.False(model.CanSend);
        now = now.AddSeconds(31);
        await model.LookAsync();
        Assert.StartsWith("It still waits.", model.MessageStatus);
        // Its terminal was closed, and Codex's server has it.
        var before = backend.Sessions;
        backend.Sessions = accounts => [OfCodex("a", AgentState.Working) with { IsOnScreen = false, Server = 7 }, .. before(accounts).Skip(1)];
        await model.LookAsync();
        Assert.Contains("server starts on it all the same", model.MessageStatus);
        backend.Sessions = before;
        await model.LookAsync();
        backend.LookingAt = m => m with { State = MessageState.Failed, Problem = "You’ve hit your usage limit." };
        await model.LookAsync();
        Assert.Equal(("Go on\n\nMore", "Codex couldn’t answer, and didn’t keep your message. It says: You’ve hit your usage limit.", false), (model.Message, model.MessageStatus, model.CanTakeBack));
        model.Selected = model.Rows[1];
        Assert.Equal(("", ""), (model.Message, model.MessageStatus));
    }

    [Fact]
    public async Task AMessageCanBeTakenBackUntilCodexBegins()
    {
        backend.Sessions = _ => [OfCodex("a")];
        await model.LookAsync();
        model.Message = "Go on";
        await model.SendAsync();
        backend.GivenBack = false;
        await model.TakeBackAsync();
        Assert.Equal(("", "Codex doesn’t have it waiting any more.", false), (model.Message, model.MessageStatus, model.CanTakeBack));
        // Nothing tells what became of it, such as when its record is gone.
        await model.LookAsync();
        now = now.AddSeconds(31);
        await model.LookAsync();
        Assert.Equal(("Go on", true), (model.Message, model.CanSend));
        Assert.StartsWith("Your message can’t be found", model.MessageStatus);
        await model.SendAsync();
        Assert.True(model.CanTakeBack);
        backend.GivenBack = true;
        await model.TakeBackAsync();
        Assert.Equal(("Go on", "Taken back. Codex won’t get it.", false), (model.Message, model.MessageStatus, model.CanTakeBack));
    }

    [Fact]
    public async Task ASendToALongTurnIsNotCalledStuckWhenTheTurnEnds()
    {
        backend.Sessions = _ => [OfCodex("a", AgentState.Working)];
        await model.LookAsync();
        model.Message = "Go on";
        await model.SendAsync();
        now = now.AddMinutes(5);
        backend.Sessions = _ => [OfCodex("a") with { Since = now }];
        await model.LookAsync();
        Assert.Equal("Left for Codex.", model.MessageStatus);
    }

    [Fact]
    public async Task ASessionStaysWhileSomethingWrittenIsWithIt()
    {
        backend.Sessions = _ => [OfCodex("a"), OfCodex("b")];
        await model.LookAsync();
        model.Message = "For a";
        backend.Sessions = _ => [OfCodex("b")];
        await model.LookAsync();
        // Another one doesn't come under what is being typed.
        Assert.Equal(("a", true, "For a", false), (model.Selected!.Agent.Id, model.Selected.IsGone, model.Message, model.CanSend));
        Assert.Contains("is kept", model.MessageStatus);
        Assert.Equal(("1 has finished.", "Not open any more, or long finished (1)"), (model.Status, model.Rows[1].Heading));
        // Also in the next window, and while its text is cleared to write another.
        var next = Another();
        await next.LookAsync();
        Assert.Equal(["b", "a"], next.Rows.Select(r => r.Agent.Id));
        model.Message = "";
        await model.LookAsync();
        Assert.Equal("a", model.Selected.Agent.Id);
        model.Message = "For a";
        // It is open again.
        backend.Sessions = _ => [OfCodex("a"), OfCodex("b")];
        await model.LookAsync();
        Assert.Equal(("a", false, true, ""), (model.Selected.Agent.Id, model.Selected.IsGone, model.CanSend, model.MessageStatus));
        model.Message = "";
        backend.Sessions = _ => [OfCodex("b")];
        await model.LookAsync();
        Assert.Equal(["b"], model.Rows.Select(r => r.Agent.Id));
    }

    [Fact]
    public async Task AWaitingMessageStaysInSightWhenItsSessionIsGone()
    {
        backend.Sessions = _ => [OfCodex("a"), OfCodex("b")];
        await model.LookAsync();
        model.Message = "Go on";
        await model.SendAsync();
        // Its terminal shows another one.
        backend.Sessions = _ => [OfCodex("a") with { IsOnScreen = false }, OfCodex("b")];
        await model.LookAsync();
        Assert.Equal((false, true, true), (model.CanWrite, model.HasMessages, model.CanTakeBack));
        model.Selected = model.Rows[1];
        backend.Sessions = _ => [OfCodex("b")];
        await model.LookAsync();
        Assert.Equal((2, "b", false), (model.Rows.Count, model.Selected!.Agent.Id, model.CanTakeBack));
        var next = Another();
        await next.LookAsync();
        next.Selected = next.Rows[1];
        Assert.StartsWith("It still waits.", next.MessageStatus);
        await next.TakeBackAsync();
        Assert.Equal(("Go on", false), (next.Message, next.CanTakeBack));
        Assert.StartsWith("Taken back.", next.MessageStatus);
    }

    [Fact]
    public async Task NothingIsSentTwiceFromTwoWindows()
    {
        var (sent, going) = (0, new TaskCompletionSource());
        backend.Sending = async (agent, text) => { sent++; await going.Task; return new CodexMessage(agent, text, "1") { State = MessageState.Waiting }; };
        backend.Sessions = _ => [OfCodex("a"), OfCodex("b")];
        await model.LookAsync();
        model.Message = "Go on";
        var first = model.SendAsync();
        model.Message = "More";
        model.Close();
        var next = Another();
        await next.LookAsync();
        Assert.Equal(("More", "Sending…", false), (next.Message, next.MessageStatus, next.CanSend));
        await next.SendAsync();
        // Nothing is said of a session that has no part in it.
        next.Selected = next.Rows[1];
        next.Message = "For b";
        Assert.Equal(("", false), (next.MessageStatus, next.CanSend));
        going.SetResult();
        await first;
        next.Selected = next.Rows[0];
        Assert.Equal((1, "More", "Left for Codex.", true), (sent, next.Message, next.MessageStatus, next.CanTakeBack));
    }

    [Fact]
    public async Task WhatWentWrongIsForgottenWhenItIsNoLongerSo()
    {
        backend.Sessions = _ => [OfCodex("a")];
        await model.LookAsync();
        model.Message = "Go on";
        await model.SendAsync();
        backend.TakingBack = _ => throw new GraftException("Codex didn't give the message back.");
        await model.TakeBackAsync();
        Assert.Equal(("Codex didn't give the message back.", true), (model.MessageStatus, model.CanTakeBack));
        // The choice doesn't change by itself while it goes on.
        backend.LookingAt = m => m with { State = MessageState.Answered };
        backend.Sessions = _ => [OfCodex("a") with { HasPlan = true }];
        await model.LookAsync();
        model.Message = "Next";
        Assert.StartsWith("Codex has answered your message. Codex ended with a plan.", model.MessageStatus);
        Assert.False(model.CanSend);
    }

    [Fact]
    public async Task AMessageThatVanishedComesBack()
    {
        backend.Sessions = _ => [OfCodex("a")];
        await model.LookAsync();
        model.Message = "Go on";
        await model.SendAsync();
        // Taken out of the list, but the answer to that was lost.
        backend.TakingBack = _ => throw new GraftException("Codex didn't give the message back.");
        backend.LookingAt = m => m with { State = MessageState.Unknown };
        await model.TakeBackAsync();
        await model.LookAsync();
        // Codex could just be starting on it.
        Assert.Equal(("", true), (model.Message, model.CanTakeBack));
        now = now.AddSeconds(31);
        await model.LookAsync();
        Assert.Equal(("Go on", false, true), (model.Message, model.CanTakeBack, model.CanSend));
        Assert.StartsWith("Your message can’t be found", model.MessageStatus);
    }

    [Fact]
    public async Task AClosedSessionHasNoWindowAndItsOldProblemGoesWhenItIsOpenAgain()
    {
        backend.Sessions = _ => [OfCodex("a")];
        backend.ShowingSession = _ => true;
        await model.LookAsync();
        model.Message = "Go on";
        backend.Sending = (_, _) => throw new GraftException("Codex has closed this session.");
        await model.SendAsync();
        backend.Sessions = _ => [];
        await model.LookAsync();
        Assert.Equal((false, false, true), (model.CanGo, model.CanStop, model.CanOpen));
        await model.GoAsync();
        Assert.StartsWith("This session isn’t open", model.Problem);
        model.Message = "";
        Assert.True(model.HasMessages);
        model.Message = "Go on";
        backend.Sessions = _ => [OfCodex("a")];
        await model.LookAsync();
        Assert.Equal((true, true, ""), (model.CanGo, model.CanSend, model.MessageStatus));
    }

    [Fact]
    public async Task TheBoxStaysWhileItsSessionIsNotOnScreen()
    {
        backend.Sessions = _ => [OfCodex("a"), OfCodex("b") with { IsOnScreen = false }];
        await model.LookAsync();
        backend.Sessions = _ => [OfCodex("a") with { IsOnScreen = false }, OfCodex("b") with { IsOnScreen = false }];
        await model.LookAsync();
        Assert.Equal((true, false, ""), (model.HasMessages, model.CanWrite, model.MessageStatus));
        model.Message = "x";
        Assert.Contains("is kept", model.MessageStatus);
        model.Message = "";
        Assert.True(model.HasMessages);
        model.Selected = model.Rows[1];
        Assert.False(model.HasMessages);
    }

    [Fact]
    public async Task ANewSessionIsChosenAfterTheLastOneWasStopped()
    {
        backend.Sessions = _ => [One("a", AgentState.Working)];
        await model.LookAsync();
        await model.GoAsync();
        backend.Sessions = _ => [];
        await model.LookAsync();
        Assert.NotEqual("", model.Problem);
        backend.Sessions = _ => [One("b", AgentState.Working)];
        await model.LookAsync();
        Assert.Equal("b", model.Selected?.Agent.Id);
    }

    private AgentsModel Another() => new(backend, () => [Home], () => now, default) { Messages = model.Messages };

    [Fact]
    public async Task APlanThatCameWhileAskingStopsTheMessage()
    {
        var sent = 0;
        backend.Sending = (agent, text) => CodexMessage.WhyNot(agent) is { } why ? throw new GraftException(why) : Task.FromResult<AgentMessage>(new CodexMessage(agent, text, $"{++sent}"));
        backend.Unseen = true;
        backend.Sessions = _ => [OfCodex("a")];
        await model.LookAsync();
        model.Message = "Go on";
        model.Confirm = _ => { backend.Sessions = _ => [OfCodex("a") with { HasPlan = true }]; Task.Run(model.LookAsync).Wait(); return true; };
        await model.SendAsync();
        Assert.Equal((0, "Go on", true), (sent, model.Message, model.MessageStatus.Contains("plan")));
    }

    [Fact]
    public async Task AMessageThatMayStayUnseenIsAskedAbout()
    {
        backend.Sessions = _ => [OfCodex("a")];
        backend.Unseen = true;
        var asked = 0;
        model.Confirm = _ => { asked++; return asked > 1; };
        await model.LookAsync();
        model.Message = "Go on";
        await model.SendAsync();
        Assert.Equal(("Go on", ""), (model.Message, model.MessageStatus));
        await model.SendAsync();
        Assert.Equal((2, "", "Left for Codex."), (asked, model.Message, model.MessageStatus));
        backend.LookingAt = m => m with { State = MessageState.Answered };
        await model.LookAsync();
        backend.Sending = (_, _) => throw new GraftException("This version of Codex takes no messages.");
        model.Message = "More";
        await model.SendAsync();
        Assert.Equal(("More", "This version of Codex takes no messages.", false), (model.Message, model.MessageStatus, model.CanTakeBack));
    }

    [Fact]
    public async Task WithoutSessionsItSaysSo()
    {
        Assert.Equal("", model.EmptyText);
        await model.LookAsync();
        Assert.Contains("No session", model.EmptyText);
        Assert.Equal(("", false, false), (model.Status, model.CanGo, model.CanOpen));
    }

    [Fact]
    public async Task ALookThatFailsKeepsTheRows()
    {
        backend.Sessions = _ => [One("a", AgentState.Working)];
        await model.LookAsync();
        backend.Sessions = _ => throw new IOException("busy");
        await model.LookAsync();
        Assert.Single(model.Rows);
        Assert.NotEqual("1 is working.", model.Status);
        backend.Sessions = _ => [One("a", AgentState.Working)];
        await model.LookAsync();
        Assert.Equal("1 is working.", model.Status);
    }

    [Fact]
    public async Task AWindowThatIsNotFoundIsTold()
    {
        backend.Sessions = _ => [One("a", AgentState.Working), OfCodex("b", AgentState.Working) with { Chat = null }];
        await model.LookAsync();
        await model.GoAsync();
        Assert.Equal("Its window wasn’t found. It may run without one.", model.Problem);
        model.Selected = model.Rows[1];
        Assert.False(model.CanOpen);
        await model.GoAsync();
        Assert.StartsWith("It isn’t known which window", model.Problem);
        backend.ShowingSession = a => a.Id == "b";
        await model.GoAsync();
        Assert.Equal("", model.Problem);
    }

    [Fact]
    public async Task NothingChangesAfterItIsClosed()
    {
        backend.Sessions = _ => { model.Close(); return [One("a", AgentState.Working)]; };
        await model.LookAsync();
        await model.LookAsync();
        Assert.Empty(model.Rows);
    }

    [Fact]
    public async Task AMessageToClaudeCodeIsSentOnceAndComesBackWhenTheSessionEnds()
    {
        var reach = new Dictionary<string, string>();
        var sent = new List<string>();
        var model = new AgentsModel(backend, () => [Home], () => now, default) { WhyNotSay = _ => new Dictionary<string, string>(reach), Say = (agent, text) => { sent.Add(text); return Task.FromResult<AgentMessage>(new ClaudeMessage(agent, text, "1") { Sent = now }); } };
        var a = One("a", AgentState.Working);
        backend.Sessions = _ => [a];
        await model.LookAsync();
        Assert.False(model.HasMessages);
        reach[a.Key] = "This session may work without asking.";
        await model.LookAsync();
        model.Message = "Hello";
        Assert.Equal((true, false, "This session may work without asking."), (model.HasMessages, model.CanSend, model.MessageStatus));
        reach[a.Key] = "";
        await model.LookAsync();
        backend.Unseen = true;
        await model.SendAsync();
        Assert.Equal(["Hello"], sent);
        Assert.Equal("", model.Message);
        // It isn't known yet whether it came, so a second one waits.
        model.Message = "More";
        Assert.Equal((false, false), (model.CanSend, model.CanTakeBack));
        now = now.AddSeconds(11);
        Assert.True(model.CanSend);
        Assert.Contains("before you send it again", model.MessageStatus);
        backend.LookingAt = m => m with { State = MessageState.Waiting };
        await model.LookAsync();
        Assert.Equal((false, false), (model.CanSend, model.CanTakeBack));
        Assert.StartsWith("Claude Code has it", model.MessageStatus);
        backend.Sessions = _ => [];
        reach.Clear();
        backend.LookingAt = m => m with { State = MessageState.Lost };
        await model.LookAsync();
        await model.LookAsync();
        Assert.Equal("Hello\n\nMore", model.Message);
        Assert.Contains("ended before Claude read", model.MessageStatus);
        Assert.Single(sent);
    }

    [Fact]
    public async Task ThePlacesOfFilesGoIntoTheMessage()
    {
        var (a, b) = (One("a", AgentState.Working), One("b", AgentState.Working));
        var sent = new List<string>();
        var model = new AgentsModel(backend, () => [Home], () => now, default) { WhyNotSay = _ => new Dictionary<string, string> { [a.Key] = "" }, Say = (agent, text) => { sent.Add(text); return Task.FromResult<AgentMessage>(new ClaudeMessage(agent, text, "1") { Sent = now }); } };
        backend.Sessions = _ => [a, b];
        await model.LookAsync();
        AgentRow Row(string id) => model.Rows.Single(r => r.Agent.Id == id);
        model.Selected = Row("b");
        // It takes none.
        Assert.False(model.CanTakeFiles(Row("b")));
        model.AddFiles(Row("b"), [@"C:\x.txt"]);
        Assert.Equal("", model.Message);
        // Dropped on the other one, which is chosen then.
        model.AddFiles(Row("a"), [@"C:\x.txt", @"C:\my files\y.txt"], 7);
        Assert.Equal((Row("a"), "C:\\x.txt \"C:\\my files\\y.txt\" "), (model.Selected, model.Message));
        model.Message = "Read and fix it";
        model.AddFiles(Row("a"), [@"C:\x.txt"], 4);
        Assert.Equal(@"Read C:\x.txt and fix it", model.Message);
        model.Message = "Read";
        model.AddFiles(Row("a"), [@"C:\x.txt"]);
        Assert.Equal(@"Read C:\x.txt ", model.Message);
        model.AddFiles(Row("a"), [new('x', AgentsModel.LongestMessage)]);
        Assert.Equal(@"Read C:\x.txt ", model.Message);
        Assert.Contains("too much", model.MessageStatus);
        Assert.Empty(sent);
        await model.SendAsync();
        Assert.Single(sent);
    }

    [Fact]
    public async Task OneThatClaudeHasReadLetsTheNextOneGo()
    {
        var a = One("a", AgentState.Working);
        var model = new AgentsModel(backend, () => [Home], () => now, default) { WhyNotSay = _ => new Dictionary<string, string> { [a.Key] = "" }, Say = (agent, text) => Task.FromResult<AgentMessage>(new ClaudeMessage(agent, text, "1") { Sent = now }) };
        backend.Sessions = _ => [a];
        await model.LookAsync();
        model.Message = "One";
        await model.SendAsync();
        backend.LookingAt = m => m with { State = MessageState.Held };
        await model.LookAsync();
        model.Message = "Two";
        Assert.StartsWith("Claude Code holds", model.MessageStatus);
        backend.LookingAt = m => m with { State = MessageState.Started };
        await model.LookAsync();
        Assert.Equal((true, "Claude has read your message."), (model.CanSend, model.MessageStatus));
        Assert.Contains("another session", model.MessageNote);
    }
}
