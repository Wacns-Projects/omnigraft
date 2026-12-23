using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed class HelpersModelTests
{
    public HelpersModelTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    private static Chat Made(string id, Helper helper) => ChatModelTests.Made with { Id = id, File = $@"X:\{id}.jsonl", Title = id == "z" ? "" : "Do " + id, Helper = helper };
    private static readonly List<Chat> All = [Made("a", new("call-a", "Explore")), Made("w1", new("wf_1", "", "review")), Made("z", new("call-z")), Made("w2", new("wf_1", "", "review"))];

    private static async Task<ChatModel> Open(FakeBackend backend, params ChatStep[] steps)
    {
        backend.Reading = _ => new(steps, false);
        var model = new ChatModel(backend, ChatModelTests.Made, now: () => AppTests.Now) { };
        await model.ReadAsync();
        for (var i = 0; model.HelpersText.Length + model.HelpersProblem.Length == 0 && i < 400; i++) await Task.Delay(5);
        return model;
    }

    [Fact]
    public async Task Helpers_are_at_the_step_that_started_them()
    {
        await Task.Yield();
        var backend = new FakeBackend { Helping = (_, calls) => { Assert.Contains("call-a", calls); return All; } };
        var model = await Open(backend, ChatModelTests.Step(0, StepKind.Prompt, "Go"),
            ChatModelTests.Step(1, StepKind.Command, "look", "Agent", "call-a"), ChatModelTests.Step(2, StepKind.Result, "Found", "", "call-a"),
            ChatModelTests.Step(3, StepKind.Command, "review", "Workflow", "1"), ChatModelTests.Step(4, StepKind.Result, "Started wf_1", "", "1"),
            ChatModelTests.Step(5, StepKind.Command, "again", "Workflow", "2"), ChatModelTests.Step(6, StepKind.Result, "Goes on: wf_1", "", "2"));
        Assert.Equal(["", "Open helper agent", "Helper agents (2)…", ""], model.Rows.Select(r => r.HelperText));
        Assert.Contains("started 2 helper agents", model.Rows[2].Spoken);
        Assert.Equal("Helper _agents (4)…", model.HelpersText);
    }

    [Fact]
    public async Task A_workflow_is_found_in_the_rest_of_a_long_result()
    {
        await Task.Yield();
        var read = 0;
        var backend = new FakeBackend { Helping = (_, _) => All, ReadingStep = _ => read++ };
        var cut = ChatModelTests.Step(1, StepKind.Result, "Started", "", "1") with { IsCut = true };
        backend.WholeSteps[cut.Place] = "Started wf_1";
        var model = await Open(backend, ChatModelTests.Step(0, StepKind.Command, "review", "Workflow", "1"), cut);
        Assert.Equal(("Helper agents (2)…", 1), (model.Rows[0].HelperText, read));
    }

    [Fact]
    public async Task A_conversation_can_be_read_when_its_helpers_cant()
    {
        await Task.Yield();
        var model = await Open(new() { Helping = (_, _) => throw new IOException("no") }, ChatModelTests.Step(0, StepKind.Prompt, "Go"));
        Assert.Equal((1, ""), (model.Rows.Count, model.Problem));
        Assert.StartsWith("The helper agents couldn’t be read.", model.HelpersProblem);
    }

    [Fact]
    public async Task Only_the_first_prompt_of_a_helper_is_its_task()
    {
        var backend = new FakeBackend { Reading = _ => new([ChatModelTests.Step(0, StepKind.Prompt, "Look"), ChatModelTests.Step(1, StepKind.Prompt, "And there")], false) };
        var model = new ChatModel(backend, All[0], now: () => AppTests.Now);
        await model.ReadAsync();
        Assert.Equal(["Task", "Message to the helper agent"], model.Rows.Select(r => r.Who));
        Assert.StartsWith("Helper agent · ", model.About);
        Assert.Equal((false, false), (model.CanLink, model.CanCopyId));
        model = new(backend, All[0] with { Home = Account.Default(Provider.ChatGpt) }, now: () => AppTests.Now);
        await model.ReadAsync();
        Assert.Contains("encrypted", model.Midway);
        Assert.True(model.CanCopyId);
        Assert.True(new ChatModel(backend, ChatModelTests.Made with { Id = "no-guid" }).CanCopyId);
    }

    [Fact]
    public async Task The_list_is_there_before_its_tokens()
    {
        await Task.Yield();
        var uses = new Dictionary<string, HelperUse?>();
        using var goOn = new ManualResetEventSlim();
        var asked = new List<string>();
        var backend = new FakeBackend
        {
            CountingHelpers = (helpers, counted, cancel) =>
            {
                lock (asked) asked.AddRange(helpers.Select(h => h.Id));
                counted(helpers[0], new("opus", 1_500_000));
                goOn.Wait(cancel);
                foreach (var h in helpers.Skip(1)) counted(h, h.Id == "z" ? null : new("opus", 500_000));
            },
        };
        var model = new HelpersModel(backend, "Title", All, [All[1], All[3]], () => AppTests.Now, uses);
        Assert.Equal(("Workflow: review (2)", ""), (model.Rows[0].Heading, model.Rows[1].Heading));
        Assert.Equal(("Show _all 4", "Counted 0 of 2 helper agents."), (model.AllText, model.Status));
        Assert.EndsWith("Counting…", model.Rows[0].Detail);
        var counting = model.CountAsync();
        while (!model.Rows[0].Detail.Contains("tokens")) await Task.Delay(5);
        Assert.Equal("Counted 1 of 2 helper agents.", model.Status);
        goOn.Set();
        Assert.True(await counting);
        // The others may be hundreds, and nobody asked for them yet.
        Assert.Equal(["w1", "w2"], asked);
        Assert.Equal("2 helper agents, 2 M tokens in all.", model.Status);

        model.Selected = model.Rows[1];
        model.ShowAll();
        Assert.Equal(["Do a", HelpersModel.Untitled, "Do w1", "Do w2"], model.Rows.Select(r => r.Title));
        Assert.Equal(("Do w2", "", "Counted 2 of 4 helper agents."), (model.Selected!.Title, model.AllText, model.Status));
        Assert.True(await model.CountAsync());
        Assert.Equal(["w1", "w2", "a", "z"], asked);
        Assert.Equal("4 helper agents, 3.5 M tokens in all.", model.Status);
        Assert.EndsWith("tokens not recorded", model.Rows[1].Detail);
        // Another list knows them, but not one that went on.
        var next = new HelpersModel(backend, "Title", All, [All[0], All[1] with { Size = 9 }], () => AppTests.Now, uses);
        Assert.Equal("Counted 1 of 2 helper agents.", next.Status);
        // More were asked for while it counted: only the last count says that it is done.
        goOn.Reset();
        var first = next.CountAsync();
        next.ShowAll();
        var last = next.CountAsync();
        goOn.Set();
        Assert.Equal((false, true), (await first, await last));
        Assert.DoesNotContain(next.Rows, r => r.Detail.EndsWith("Counting…"));
    }

    [Fact]
    public async Task Closing_the_list_ends_the_count()
    {
        await Task.Yield();
        var ended = new TaskCompletionSource();
        var model = new HelpersModel(new FakeBackend { CountingHelpers = (_, _, cancel) => { cancel.WaitHandle.WaitOne(); ended.SetResult(); cancel.ThrowIfCancellationRequested(); } }, "Title", All, All, () => AppTests.Now);
        var counting = model.CountAsync();
        model.Close();
        await counting.WaitAsync(TimeSpan.FromSeconds(20));
    }
}
