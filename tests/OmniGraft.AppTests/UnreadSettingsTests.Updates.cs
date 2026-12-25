using System.IO;
using System.Text.Json.Nodes;
using OmniGraft.App;
using Xunit;
using Settings = OmniGraft.App.Settings;

namespace OmniGraft.AppTests;

/// What was chosen about updates isn't known then either, so OmniGraft looks for none until it is asked.
public sealed partial class UnreadSettingsTests
{
    private const string OwnUpdates = """
        { "CheckForUpdates": false, "DownloadUpdates": false, "UpdatesEvery": 7, "UpdatesChecked": "2026-06-01T10:00:00+00:00", "FoundVersion": "8.1.0", "SkippedVersion": "9.0.0" }
        """;

    private (FakeBackend Backend, MainModel Model) StartUnread(string text, bool isHeld = true)
    {
        File.WriteAllText(Place, text);
        var backend = new FakeBackend { SettingsIn = folder, NewVersion = "9.0.0" };
        using (isHeld ? Held() : null) return (backend, new(backend, () => AppTests.Now));
    }

    private void HasUpdates(string expected)
    {
        foreach (var (name, value) in JsonNode.Parse(expected)!.AsObject()) Assert.True(JsonNode.DeepEquals(value, InFile[name]), $"{name} was {value?.ToJsonString()} and is {InFile[name]?.ToJsonString()}");
    }

    [Theory]
    [InlineData(OwnUpdates, true)]
    [InlineData("""{ "UpdatesEvery": 1 }""", true)]
    [InlineData("""{ "CheckForUpdates": fal""", false)]
    public async Task Nothing_is_looked_for_or_downloaded_unasked(string text, bool isHeld)
    {
        var (backend, model) = StartUnread(text, isHeld);
        Assert.Equal((Settings.OnlyWhenAsked, false), (model.LooksForUpdates, model.DownloadsUpdates));
        for (var i = 0; i < 2; i++)
        {
            await model.CheckForUpdateAsync();
            model.Settings.LastPage = $"{i}";
            model.SaveSettings();
        }
        Assert.Equal((0, 0, 0), (backend.UpdateChecks, backend.Looks, backend.Downloads));
        if (isHeld) HasUpdates(text);
        // The hold isn't the person's choice, so it is in no file.
        else Assert.Equal((true, true), (Settings.Load(folder).CheckForUpdates, Settings.Load(folder).DownloadUpdates));
    }

    [Fact]
    public async Task Asked_it_looks_and_downloads_nothing_by_itself()
    {
        var (backend, model) = StartUnread(OwnUpdates);
        await model.CheckForUpdateAsync(asked: true);
        Assert.Equal((1, 0, true), (backend.UpdateChecks, backend.Downloads, model.OffersInstall));
        var now = Settings.Load(folder);
        // This answer is newer than the one in the file.
        Assert.Equal(("9.0.0", AppTests.Now), (now.FoundVersion, now.UpdatesChecked));
        HasUpdates("""{ "CheckForUpdates": false, "DownloadUpdates": false, "UpdatesEvery": 7, "SkippedVersion": "9.0.0" }""");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void What_is_chosen_now_counts_and_is_saved(int every)
    {
        var (_, model) = StartUnread(OwnUpdates);
        (model.LooksForUpdates, model.DownloadsUpdates) = (every, true);
        Assert.Equal((every, true), (model.LooksForUpdates, model.DownloadsUpdates));
        var now = Settings.Load(folder);
        Assert.Equal((true, every, true), (now.CheckForUpdates, now.UpdatesEvery, now.DownloadUpdates));
        HasUpdates("""{ "UpdatesChecked": "2026-06-01T10:00:00+00:00", "FoundVersion": "8.1.0", "SkippedVersion": "9.0.0" }""");
    }
}
