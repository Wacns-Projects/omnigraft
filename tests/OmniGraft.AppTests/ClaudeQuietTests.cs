using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// <summary>Claude is updated by itself only while nothing of it is at work and nobody uses the PC.</summary>
public sealed class ClaudeQuietTests
{
    private static readonly Version Old = new(20, 1, 0, 0), New = new(20, 2, 0, 0);
    private readonly FakeBackend backend = new() { Claude = new(Old), Offered = new(New, new("https://downloads.claude.ai/made-up")), Stops = ClaudeStopState.Stopped };
    private DateTimeOffset time = AppTests.Now;
    private int installs;
    private MainModel model = null!;
    private ClaudeInstaller Its => model.ClaudeInstaller;

    private async Task Begin(params string[] open)
    {
        backend.Launching = a => backend.Open.Add(a.Name);
        backend.AsksFirst = null;
        backend.InstallingClaude = () => { installs++; Assert.Empty(open.Intersect(backend.Open)); backend.Claude = new(New); return Task.CompletedTask; };
        model = new(backend, () => time) { ConfirmOpen = _ => throw new InvalidOperationException("It asked.") };
        await model.LoadAsync();
        model.UpdateClaudeQuietly = true;
        foreach (var name in open) backend.Open.Add(name);
        await model.PollAsync();
    }

    private async Task Look(int times = 6) { for (var i = 0; i < times; i++) { await Its.LookQuietlyAsync(); time += TimeSpan.FromMinutes(1); } }

    [Fact]
    public async Task It_downloads_then_waits_for_several_quiet_looks_and_opens_everything_again()
    {
        await Begin("work", "new");
        await Look(1);
        Assert.Equal((1, 0), (backend.ClaudeDownloads, installs));
        Assert.Equal("Claude 20.2.0 is downloaded. It is installed once no account is at work.", Its.Text);
        await Look(ClaudeInstaller.CalmLooks - 1);
        Assert.Equal(0, installs);
        await Look(3);
        // Nobody is there to answer Windows.
        Assert.Equal((1, (bool?)false, 1, 1), (installs, backend.ClaudeMayAsk, backend.ClaudeDownloads, backend.ClaudeDownloadsGone));
        Assert.Superset(new HashSet<string> { "work", "new" }, backend.Open.ToHashSet());
        Assert.False(Its.IsBusy);
        Assert.Null(model.Settings.ClaudeWaitsSince);
    }

    [Theory]
    [InlineData("work"), InlineData("person"), InlineData("unread"), InlineData("off"), InlineData("own updates"), InlineData("exe"), InlineData("offline"), InlineData("newest")]
    public async Task Nothing_is_closed_while(string what)
    {
        await Begin("work");
        if (what == "work") backend.ClaudeWorks = () => true;
        if (what == "person") backend.UnusedFor = TimeSpan.FromMinutes(9);
        if (what == "unread") backend.ClaudeWorks = () => throw new IOException();
        if (what == "off") model.UpdateClaudeQuietly = false;
        if (what == "own updates") backend.Stops = ClaudeStopState.Overruled;
        if (what == "exe") backend.CanUpdateClaudeQuietly = false;
        if (what == "offline") model.StaysOffline = true;
        if (what == "newest") backend.Claude = new(New);
        await Look(20);
        Assert.Equal((0, 0), (installs, backend.AskedToEnd.Count));
        Assert.Contains("work", backend.Open);
    }

    /// As on a real PC: OmniGraft watches each Claude, and looks into Windows' log for a while after one has ended.
    [Fact]
    public async Task Watching_the_accounts_doesnt_keep_it_from_closing_the_next_one()
    {
        Dictionary<AppMain, TaskCompletionSource<DateTimeOffset?>> ends = [];
        backend.Ending = (main, cancel) => { var end = ends[main] = new(); cancel.Register(() => end.TrySetCanceled()); return end.Task; };
        backend.Mains["work"] = new(7, time, Old);
        backend.Mains["new"] = new(8, time, Old);
        backend.InstallTimes = () => [];
        await Begin("work", "new");
        Assert.Equal(2, ends.Count);
        backend.Closed = name => { if (backend.Mains.Remove(name, out var main)) ends[main].TrySetResult(time); };
        model.ClaudeUpdates.Wait = (_, cancel) => Task.Delay(Timeout.Infinite, cancel);
        await Look();
        Assert.Equal(1, installs);
        Assert.Superset(new HashSet<string> { "work", "new" }, backend.Open.ToHashSet());
    }

    [Fact]
    public async Task Without_an_answer_it_asks_no_more_often()
    {
        var asked = 0;
        backend.Newest = () => { asked++; throw new GraftException("No connection."); };
        await Begin("work");
        await Look(20);
        Assert.Equal(1, asked);
        time += ClaudeInstaller.LooksEvery;
        await Look(1);
        Assert.Equal(2, asked);
    }

    [Fact]
    public async Task A_download_that_something_cleaned_up_is_fetched_again()
    {
        await Begin("work");
        await Look(1);
        backend.ClaudeIsCleanedUp = true;
        await Look(1);
        backend.ClaudeIsCleanedUp = false;
        Assert.Equal((2, 0), (backend.ClaudeDownloads, installs));
        await Look();
        Assert.Equal(1, installs);
    }

    [Fact]
    public async Task One_look_with_work_starts_the_count_again()
    {
        await Begin("work");
        var looks = 0;
        backend.ClaudeWorks = () => ++looks == 3;
        await Look(1 + ClaudeInstaller.CalmLooks);
        Assert.Equal(0, installs);
        await Look(4);
        Assert.Equal(1, installs);
    }

    [Fact]
    public async Task Work_that_begins_while_the_accounts_close_stops_it_and_what_was_closed_comes_back()
    {
        await Begin("work", "new");
        backend.ClaudeWorks = () => backend.AskedToEnd.Count > 0;
        await Look();
        Assert.Equal((0, 1), (installs, backend.AskedToEnd.Count));
        Assert.Superset(new HashSet<string> { "work", "new" }, backend.Open.ToHashSet());
        Assert.Equal("", model.Settings.ClaudeTried);
        // Not again a minute later, but later that day.
        await Look(20);
        Assert.Single(backend.AskedToEnd);
        backend.ClaudeWorks = () => false;
        time += ClaudeInstaller.LooksEvery;
        await Look();
        Assert.Equal((1, 1), (installs, backend.ClaudeDownloads));
    }

    [Theory, InlineData(true), InlineData(false)]
    public async Task What_begins_while_the_last_account_closes_stops_it_too(bool isPerson)
    {
        await Begin("work");
        backend.Closed = _ => { if (isPerson) backend.UnusedFor = TimeSpan.Zero; else backend.ClaudeWorks = () => true; };
        await Look();
        Assert.Equal((0, 1), (installs, backend.AskedToEnd.Count));
        Assert.Contains("work", backend.Open);
        Assert.Equal("", model.Settings.ClaudeTried);
        if (!isPerson) Assert.Equal(["work"], backend.ClosedForClaude);
    }

    [Fact]
    public async Task One_that_stays_open_is_not_forced_and_it_waits()
    {
        await Begin("work");
        backend.Lingers.Add("work");
        await Look(20);
        Assert.Equal((0, ""), (installs, model.Settings.ClaudeTried));
        Assert.Contains("work", backend.Open);
    }

    [Fact]
    public async Task A_version_that_failed_is_not_tried_again_but_the_next_one_is()
    {
        await Begin("work");
        backend.InstallingClaude = () => { installs++; throw new GraftException("Windows didn’t install it."); };
        await Look(20);
        Assert.Equal((1, "20.2.0"), (installs, model.Settings.ClaudeTried));
        Assert.Contains("work", backend.Open);
        backend.Offered = new(new(20, 3, 0, 0), new("https://downloads.claude.ai/made-up"));
        time += ClaudeInstaller.LooksEvery;
        await Look();
        Assert.Equal(2, installs);
    }

    [Fact]
    public async Task A_week_without_a_quiet_moment_is_told_once_a_week()
    {
        await Begin("work");
        backend.ClaudeWorks = () => true;
        await Look(3);
        Assert.Empty(backend.Notices);
        time += ClaudeInstaller.TellsAfter;
        await Look(3);
        // It is saved beside everything else.
        for (var i = 0; i < 100 && backend.Notices.Count == 0; i++) await Task.Delay(20);
        Assert.Equal("Claude 20.2.0 is still waiting", Assert.Single(backend.Notices).Title);
    }

    [Fact]
    public async Task The_button_uses_what_is_downloaded_already()
    {
        await Begin("work");
        await Look(1);
        await Its.RunAsync(_ => true);
        Assert.Equal((1, 1, 1), (installs, backend.ClaudeDownloads, backend.ClaudeDownloadsGone));
        Assert.True(backend.ClaudeMayAsk);
    }

    [Fact]
    public async Task A_metered_connection_downloads_nothing_and_quitting_deletes_the_download()
    {
        backend.Metered = true;
        await Begin();
        await Look(3);
        Assert.Equal(0, backend.ClaudeDownloads);
        backend.Metered = false;
        await Look(1);
        Assert.Equal((1, 0), (backend.ClaudeDownloads, backend.ClaudeDownloadsGone));
        await Its.QuitAsync();
        Assert.Equal(1, backend.ClaudeDownloadsGone);
    }
}
