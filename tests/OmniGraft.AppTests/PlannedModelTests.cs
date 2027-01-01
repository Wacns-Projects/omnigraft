using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// Prompts at a time the person chose: that each runs once, for the right account, and never when nobody would expect it any more.
public sealed class PlannedModelTests
{
    public PlannedModelTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    private readonly FakeBackend backend = new();
    private readonly Clock clock = new();
    private readonly List<string> ended = [];

    private async Task<(MainModel Model, PlannedModel Planned, PlannedWork Its)> Loaded(Repeats repeats = Repeats.Daily)
    {
        var model = new MainModel(backend, () => clock.Now);
        await model.LoadAsync();
        model.Planned.Ended += (title, text, account) => ended.Add($"{account.Name}, {title}: {text}");
        var its = new PlannedWork(Guid.NewGuid(), "Summary", MainModel.LinkTo(model.Rows.Single(r => r.Name == "work")), @"C:\made-up", "Say hello", clock.Now.ToLocalTime().DateTime.AddHours(1), repeats);
        Assert.Null(await model.Planned.SaveAsync(its));
        return (model, model.Planned, backend.Planned.Single());
    }

    private static async Task Until(Func<bool> done) { for (var i = 0; !done(); i++) { Assert.True(i < 2000); await Task.Delay(5); } }

    [Fact]
    public async Task It_runs_once_at_its_time_and_says_what_came_of_it()
    {
        var (model, planned, _) = await Loaded();
        await planned.LookAsync();
        Assert.Empty(backend.Ran);
        clock.Now += TimeSpan.FromHours(1);
        await planned.LookAsync();
        await Until(() => ended.Count == 1);
        await planned.LookAsync();
        Assert.Equal(("work", "Say hello"), Assert.Single(backend.Ran));
        Assert.Equal("work, A planned task is done: Summary: Made-up answer", ended[0]);
        Assert.Equal((PlannedEnd.Done, "Made-up answer", true), (backend.Planned[0].Ended, backend.Planned[0].Said, backend.Planned[0].IsOn));
        Assert.StartsWith("Next planned task: tomorrow", planned.Line);
        Assert.False(planned.IsAtWork);
        clock.Now += TimeSpan.FromHours(23) + TimeSpan.FromMinutes(57);
        Assert.True(model.Planned.IsAtWork);
    }

    [Fact]
    public async Task One_that_is_long_past_is_left_out_and_one_that_runs_can_be_stopped()
    {
        var (_, planned, its) = await Loaded(Repeats.Once);
        clock.Now += TimeSpan.FromHours(3);
        await planned.LookAsync();
        Assert.Empty(backend.Ran);
        Assert.Equal((PlannedEnd.Missed, false), (backend.Planned[0].Ended, backend.Planned[0].IsOn));
        Assert.Contains("wasn’t running", planned.Rows[0].LastText);
        Assert.NotNull(await planned.SwitchAsync(backend.Planned[0]));

        backend.PlannedAnswers = async cancel => { await Task.Delay(Timeout.Infinite, cancel); return new(true, "", null, default); };
        var run = planned.RunAsync(backend.Planned[0]);
        await Until(() => backend.Ran.Count == 1);
        Assert.True(planned.Rows[0].IsRunning);
        // Another one of the same account waits, also when the person starts it.
        Assert.Null(await planned.SaveAsync(backend.Planned[0] with { Id = Guid.NewGuid(), Name = "Other", At = clock.Now.ToLocalTime().DateTime.AddDays(1) }));
        Assert.Contains("Another task", await planned.RunAsync(backend.Planned[1]));
        Assert.Single(backend.Ran);
        Assert.Null(await planned.RemoveAsync(backend.Planned[1]));
        // A second one doesn't begin.
        Assert.Null(await planned.RunAsync(backend.Planned[0]));
        planned.Stop(its);
        Assert.Null(await run);
        Assert.Equal((PlannedEnd.Failed, 1), (backend.Planned[0].Ended, backend.Ran.Count));
        // Whoever stopped it knows.
        Assert.Empty(ended);
        Assert.False(planned.IsAtWork);
    }

    [Fact]
    public async Task A_changed_file_begins_it_once_and_waits_for_its_turn_but_not_for_what_changed_while_it_was_off()
    {
        var file = Path.Combine(Path.GetTempPath(), $"omnigraft-made-up-{Guid.NewGuid():N}.txt");
        void Write(int day) { File.WriteAllText(file, "x"); File.SetLastWriteTimeUtc(file, new(2026, 12, day, 0, 0, 0, DateTimeKind.Utc)); }
        try
        {
            Write(1);
            var (_, planned, timed) = await Loaded();
            var its = timed with { Id = Guid.NewGuid(), Name = "Event", After = new(WorkEvent.FileChanged, file) };
            async Task Look() { for (var i = 0; i < 3; i++) await planned.LookAsync(); }
            Assert.Null(await planned.SaveAsync(its));
            await Look();
            Write(2);
            await planned.SwitchAsync(backend.Planned[1]);
            await planned.SwitchAsync(backend.Planned[1]);
            await Look();
            Assert.Empty(backend.Ran);

            // Another one of the account is at work.
            var wait = new TaskCompletionSource<AgentAnswer>();
            backend.PlannedAnswers = _ => wait.Task;
            var other = planned.RunAsync(backend.Planned[0]);
            await Until(() => backend.Ran.Count == 1);
            Write(3);
            await Look();
            Assert.Single(backend.Ran);
            wait.SetResult(new(true, "", null, default));
            await other;
            await planned.LookAsync();
            await Until(() => backend.Ran.Count == 2 && !planned.Rows.Any(r => r.IsRunning));
            await Look();
            Assert.Equal(2, backend.Ran.Count);
        }
        finally { File.Delete(file); }
    }
}
