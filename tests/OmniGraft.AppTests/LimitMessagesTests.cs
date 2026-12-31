using System.IO;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// Which notifications go to a messaging service, when, and with which words.
public sealed class LimitMessagesTests
{
    public LimitMessagesTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    private readonly FakeBackend backend = new();
    private readonly Clock clock = new(); // 10:00
    private readonly List<string> told = [];
    private static MessageTarget Target => MessageTarget.Read(MessageService.Ntfy, "", "", "made-up-topic").Its!;

    private async Task<MainModel> Loaded(bool on = true)
    {
        var model = new MainModel(backend, () => clock.Now);
        model.Alert += (title, text) => told.Add($"{title}: {text}");
        await model.LoadAsync();
        if (on) model.SaveMessages(true, Target);
        return model;
    }

    private async Task Read(MainModel model, params Limit[] limits)
    {
        backend.Limits["work"] = [.. limits];
        clock.Now += TimeSpan.FromMinutes(2);
        await model.RefreshOneAsync(model.Rows.Single(r => r.Name == "work"));
    }

    private static async Task Until(Func<bool> done) { for (var i = 0; !done(); i++) { Assert.True(i < 2000); await Task.Delay(5); } }
    private static Limit Five(double left) => new("5-hour", left, AppTests.Now.AddHours(3), TimeSpan.FromHours(5));

    [Fact]
    public async Task Nothing_is_sent_until_it_is_set_up_and_then_the_same_words_as_on_this_PC()
    {
        var model = await Loaded(on: false);
        Assert.False(new Settings().SendsMessages);
        await Read(model, Five(4));
        Assert.Single(told);
        Assert.Empty(backend.SentToService);
        Assert.Equal("Off", model.MessageSummary);
        model.SaveMessages(true, Target);
        Assert.Equal("On, to ntfy.sh.", model.MessageSummary);
        await Read(model, Five(0));
        await Until(() => model.MessageSummary.Contains("was sent at"));
        var (target, title, text) = Assert.Single(backend.SentToService);
        Assert.Equal((Target, told[1]), (target, $"{title}: {text}"));
        // Kept, but nothing more goes out.
        model.SaveMessages(false, Target);
        await Read(model, Five(80));
        Assert.Single(backend.SentToService);
        Assert.NotNull(model.SavedMessages);
        model.SaveMessages(true, null);
        Assert.Equal((false, "", null), (model.Settings.SendsMessages, model.Settings.MessageSecret, model.SavedMessages));
    }

    [Fact]
    public async Task Quiet_hours_and_muted_apps_hold_for_it_too()
    {
        var model = await Loaded();
        (model.QuietAtNight, model.QuietFrom, model.QuietTo) = (true, 9 * 60, 11 * 60);
        await Read(model, Five(4));
        await Task.Delay(100);
        Assert.Empty(backend.SentToService);
        clock.Now = AppTests.Now.AddHours(1.5);
        model.TellHeld();
        await Until(() => backend.SentToService.Count == 1);
        // Told late, it says of when it is.
        Assert.Matches(@"^10:02( AM)?: work: 5-hour limit", backend.SentToService[0].Text);
        model.TellsOfClaude = false;
        await Read(model, Five(0));
        await Task.Delay(100);
        Assert.Single(backend.SentToService);
        // What is held back about OmniGraft itself is no limit.
        model.HoldsBack("OmniGraft", "An update", keep: false);
        model.TellHeld();
        await Task.Delay(100);
        Assert.Single(backend.SentToService);
    }

    [Fact]
    public async Task What_was_held_back_about_an_agent_is_shown_here_but_never_sent()
    {
        var model = await Loaded();
        (model.QuietAtNight, model.QuietFrom, model.QuietTo) = (true, 9 * 60, 11 * 60);
        model.HoldsBack("Claude has finished", "A made-up title of a conversation", keep: false, Place.Agents, Provider.Claude);
        clock.Now = AppTests.Now.AddHours(1.5);
        model.TellHeld();
        Assert.Contains("A made-up title", Assert.Single(told));
        await Task.Delay(100);
        Assert.Empty(backend.SentToService);
    }

    [Fact]
    public async Task An_agent_is_told_of_only_if_wanted_and_without_its_conversation()
    {
        var model = await Loaded();
        var agent = new Agent(new() { Provider = Provider.Claude, Name = "work", DataDir = @"X:\work\app", HomeDir = @"X:\work\home" }, "s-1", AgentState.Waiting, AppTests.Now);
        Assert.True(model.MayTell("Claude has finished", "A made-up title of a conversation", [agent]));
        await Task.Delay(50);
        Assert.Empty(backend.SentToService);
        model.SaveMessages(true, Target, agents: true);
        model.MayTell("Claude has finished", "A made-up title of a conversation", [agent]);
        await Until(() => backend.SentToService.Count == 1);
        Assert.Equal(("Claude has finished", MessageEvent.Agent), (backend.SentToService[0].Title, backend.SentAbout[0]));
        Assert.DoesNotContain("made-up title", backend.SentToService[0].Text);
        model.HideDetails = true;
        model.MayTell("Claude has finished", "x", [agent]);
        await Until(() => backend.SentToService.Count == 2);
        Assert.DoesNotContain("Claude", backend.SentToService[1].Title + backend.SentToService[1].Text);
    }

    [Theory]
    [InlineData("off")]
    [InlineData("forgotten")]
    [InlineData("elsewhere")]
    [InlineData("offline")]
    public async Task What_still_waits_is_not_sent_once_that_is_not_wanted_any_more(string how)
    {
        var model = await Loaded();
        var first = new TaskCompletionSource();
        backend.ServiceTakes = first.Task;
        await Read(model, Five(4));
        await Until(() => backend.SentToService.Count == 1);
        await Read(model, Five(0));
        Assert.Equal(2, told.Count);
        if (how == "offline") model.StaysOffline = true;
        else model.SaveMessages(how != "off", how == "forgotten" ? null : how == "off" ? Target : MessageTarget.Read(MessageService.Ntfy, "", "", "another-made-up-topic").Its!);
        first.SetResult();
        await Until(() => !model.IsAtWork);
        Assert.Single(backend.SentToService);
        if (how == "elsewhere") Assert.Equal("On, to ntfy.sh.", model.MessageSummary);
    }

    [Fact]
    public async Task Offline_nothing_is_sent_not_even_a_test()
    {
        var model = await Loaded();
        model.StaysOffline = true;
        await Read(model, Five(4));
        Assert.Equal("Nothing is sent while OmniGraft stays offline.", await model.TestMessagesAsync(Target));
        Assert.EndsWith("Nothing is sent while OmniGraft stays offline.", model.MessageSummary);
        Assert.Empty(backend.SentToService);
    }

    [Fact]
    public async Task A_failure_is_shown_and_a_test_has_no_real_account_in_it()
    {
        var model = await Loaded();
        backend.ServiceProblem = new GraftException("ntfy.sh can’t be reached.");
        await Read(model, Five(4));
        await Until(() => model.MessageSummary.Contains("wasn’t sent: ntfy.sh can’t be reached."));
        Assert.Equal("ntfy.sh can’t be reached.", await model.TestMessagesAsync(Target));
        backend.ServiceProblem = null;
        Assert.StartsWith("Sent to ntfy.sh at ", await model.TestMessagesAsync(Target));
        var (_, title, text) = Assert.Single(backend.SentToService);
        Assert.Equal((title, text), ("Test: " + model.MessageExample.Title, model.MessageExample.Text));
        Assert.Contains("5-hour limit, 9% left.", text);
    }

    [Fact]
    public async Task A_restart_waits_for_one_that_is_being_sent()
    {
        var model = await Loaded();
        await Until(() => !model.IsAtWork);
        var takes = new TaskCompletionSource();
        backend.ServiceTakes = takes.Task;
        await Read(model, Five(4));
        await Until(() => backend.SentToService.Count == 1);
        Assert.True(model.IsAtWork);
        // All else that goes on is over by itself.
        await Task.Delay(500);
        Assert.True(model.IsAtWork);
        takes.SetResult();
        await Until(() => !model.IsAtWork);
    }

    [Fact]
    public async Task Hidden_details_are_not_sent_either()
    {
        var model = await Loaded();
        model.HideDetails = true;
        await Read(model, Five(4));
        await Until(() => backend.SentToService.Count == 1);
        Assert.Equal(("OmniGraft", "There is news about an account."), (backend.SentToService[0].Title, backend.SentToService[0].Text));
        Assert.Equal(("OmniGraft", "There is news about an account."), model.MessageExample);
    }

    [Fact]
    public async Task Nothing_of_it_is_in_a_backup_or_the_log()
    {
        var model = await Loaded();
        var saved = $"{SettingsBackup.Of(model.Settings, [])}";
        Assert.DoesNotContain("Message", saved);
        Assert.DoesNotContain("ntfy", saved);
        Assert.DoesNotContain("made-up", model.Settings.ToJson().ToJsonString());
        backend.ServiceProblem = new GraftException("Made up");
        await model.TestMessagesAsync(Target);
        Assert.DoesNotContain(backend.Logged, l => $"{l}".Contains("made-up"));
        // For the undo of a restore, only that there was one.
        var undo = Settings.WithoutPassword(model.Settings.ToJson().ToJsonString())!;
        Assert.DoesNotContain(model.Settings.MessageSecret, undo);
        Assert.Contains("\"MessageSecret\": \"-\"", undo.Replace("\":\"", "\": \""));
    }

    [Fact]
    public void Wrong_choices_in_the_file_count_as_none()
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "settings.json"), """{ "SendsMessages": true, "MessageServer": null, "MessageChat": null, "MessageSecret": null, "Theme": "Dark" }""");
            var its = Settings.Load(folder);
            Assert.Equal((MessageService.Ntfy, "", "", "", Theme.Dark), (its.MessageService, its.MessageServer, its.MessageChat, its.MessageSecret, its.Theme));
        }
        finally { Directory.Delete(folder, true); }
    }
}
