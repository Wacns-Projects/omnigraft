using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed class ClaudeInstallerTests
{
    private static readonly Version Old = new(20, 1, 0, 0), New = new(20, 2, 0, 0);
    private readonly FakeBackend backend = new() { Claude = new(Old), Offered = new(New, new("https://downloads.claude.ai/made-up")) };
    private readonly List<string> asked = [];
    private MainModel model = null!;
    private ClaudeInstaller Its => model.ClaudeInstaller;

    private async Task Begin(params string[] open)
    {
        backend.Launching = a => backend.Open.Add(a.Name);
        backend.AsksFirst = null;
        model = new(backend, () => AppTests.Now);
        await model.LoadAsync();
        foreach (var name in open) backend.Open.Add(name);
        await model.PollAsync();
    }

    private Task Run(bool agrees = true) => Its.RunAsync(q => { asked.Add(q); return agrees; });

    [Fact]
    public async Task It_closes_what_is_open_installs_and_opens_it_again()
    {
        await Begin("work");
        backend.InstallingClaude = () => { Assert.DoesNotContain("work", backend.Open); Assert.True(model.IsAtWork); backend.Claude = new(New); return Task.CompletedTask; };
        await Run();
        Assert.Contains("“work” is closed, and opened again afterwards", Assert.Single(asked));
        Assert.Equal("Claude 20.2.0 is installed.", Its.Text);
        Assert.Contains("work", backend.Open);
        Assert.Equal((1, 1, false), (backend.ClaudeDownloads, backend.ClaudeDownloadsGone, Its.IsBusy));
        await Run();
        Assert.Equal("This is the newest version.", Its.Text);
        Assert.Equal(1, backend.ClaudeDownloads);
    }

    [Fact]
    public async Task A_No_and_a_stop_change_nothing()
    {
        await Begin("work");
        await Run(agrees: false);
        Assert.Equal(("", 0), (Its.Text, backend.ClaudeDownloads));
        backend.DownloadingClaude = cancel => { Assert.True(Its.CanStop); Its.Stop(); return Task.FromCanceled(cancel); };
        await Run();
        Assert.Equal("Stopped. Nothing was changed.", Its.Text);
        Assert.Empty(backend.AskedToEnd);
    }

    [Fact]
    public async Task One_that_stays_open_is_never_forced_and_the_others_come_back()
    {
        await Begin("work", "new");
        backend.Lingers.Add("new");
        backend.InstallingClaude = () => throw new InvalidOperationException("Nothing may be installed now.");
        await Run();
        Assert.Contains("is still open and may be asking you something, so nothing was installed.", Its.Text);
        Assert.Contains("work", backend.Open);
        Assert.Contains("new", backend.Open);
    }

    [Fact]
    public async Task What_Windows_says_is_told_and_the_accounts_come_back()
    {
        await Begin("work");
        backend.InstallingClaude = () => throw new GraftException("Windows didn’t install it.");
        await Run();
        Assert.Equal("Windows didn’t install it.", Its.Text);
        Assert.Contains("work", backend.Open);
        // winget says nothing to us when it had none.
        backend.InstallingClaude = () => Task.CompletedTask;
        await Run();
        Assert.Equal("The newer version wasn’t installed.", Its.Text);
    }

    [Fact]
    public async Task What_was_opened_during_the_download_is_asked_about_first()
    {
        await Begin();
        backend.DownloadingClaude = async _ => { backend.Open.Add("work"); await model.PollAsync(); };
        await Its.RunAsync(q => { asked.Add(q); return asked.Count == 1; });
        Assert.Equal(2, asked.Count);
        Assert.DoesNotContain("“work”", asked[0]);
        Assert.Contains("“work” is closed, and opened again afterwards", asked[1]);
        Assert.Equal("Stopped. Nothing was changed.", Its.Text);
        Assert.Empty(backend.AskedToEnd);
        Assert.Equal(1, backend.ClaudeDownloadsGone);
    }

    [Fact]
    public async Task Quitting_waits_until_the_accounts_are_open_again()
    {
        await Begin("work");
        Task? quits = null;
        backend.InstallingClaude = async () => { quits = Its.QuitAsync(); await Task.Yield(); Assert.False(quits.IsCompleted); backend.Claude = new(New); };
        await Run();
        await quits!;
        Assert.Equal("Claude 20.2.0 is installed.", Its.Text);
        Assert.Contains("work", backend.Open);
        await Run();
        Assert.Single(asked);
    }

    [Fact]
    public async Task Quitting_stops_a_download()
    {
        await Begin("work");
        Task? quits = null;
        backend.DownloadingClaude = cancel => { quits = Its.QuitAsync(); return Task.FromCanceled(cancel); };
        await Run();
        await quits!;
        Assert.Empty(backend.AskedToEnd);
        Assert.Equal((1, "Stopped. Nothing was changed."), (backend.ClaudeDownloads, Its.Text));
    }

    [Fact]
    public async Task A_copy_for_a_trial_offers_nothing()
    {
        backend.Offered = null;
        await Begin();
        Assert.False(Its.IsOffered);
    }
}
