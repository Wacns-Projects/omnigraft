using System.IO;
using OmniGraft.App;
using Xunit;
using Settings = OmniGraft.App.Settings;

namespace OmniGraft.AppTests;

/// When the settings couldn't be read, nobody knows whether names may be seen, and showing them can't be taken back.
public sealed partial class HiddenNamesTests
{
    private static async Task WithUnread(string text, Func<MainModel, string, Task> look, bool isHeld = true)
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        var place = Path.Combine(folder, "settings.json");
        try
        {
            File.WriteAllText(place, text);
            var backend = Planted();
            backend.SettingsIn = folder;
            MainModel model;
            using (isHeld ? new FileStream(place, FileMode.Open, FileAccess.ReadWrite, FileShare.None) : null) model = new(backend, () => AppTests.Now);
            HiddenNames.Follow(model);
            await model.LoadAsync();
            await look(model, folder);
        }
        finally { Directory.Delete(folder, true); }
    }

    private static List<string> Written(MainModel model) => Leaks(model.Rows.Select(r => r.Name));

    [Theory]
    [InlineData("""{ "HideNames": true, "Rings": true }""", true, true)]
    [InlineData("""{ "HideNames": false, "Rings": true }""", false, true)]
    [InlineData("""{ "Rings": true }""", false, true)]
    [InlineData("""{ "Rings": tr""", false, false)]
    public Task Names_stay_hidden_when_the_settings_could_not_be_read(string text, bool wasHidden, bool isHeld) => WithUnread(text, (model, folder) =>
    {
        Assert.Equal((true, true, true), (HiddenNames.Hides, model.HideNames, model.HidesEmails));
        Assert.NotEmpty(model.Rows);
        Assert.Empty(Written(model));
        Assert.Contains("hid names", model.SettingsNote);
        Assert.Equal(isHeld, model.SettingsNote.Contains("added to yours"));
        // Two saves of something else, and the file still says what it said.
        for (var i = 0; i < 2; i++)
        {
            model.Settings.LastPage = $"{i}";
            model.SaveSettings();
            Assert.Equal((wasHidden, false), (Settings.Load(folder).HideNames, Settings.Load(folder).HideEmails));
        }
        Assert.True(HiddenNames.Hides);
        return Task.CompletedTask;
    }, isHeld);

    [Fact]
    public Task Names_can_be_shown_by_hand_and_emails_wait_for_their_own_choice() => WithUnread("""{ "HideNames": true, "HideEmails": true }""", (model, folder) =>
    {
        model.HideNames = false;
        Assert.Equal((false, App.Hiding.Emails), (HiddenNames.Hides, model.Hiding));
        Assert.NotEmpty(Written(model));
        Assert.Equal((false, true), (Settings.Load(folder).HideNames, Settings.Load(folder).HideEmails));
        model.Hiding = App.Hiding.Nothing;
        Assert.Equal((false, false), (model.HidesEmails, Settings.Load(folder).HideEmails));
        return Task.CompletedTask;
    });

    /// Nobody chose to hide the emails, they only are hidden for now.
    [Fact]
    public Task Showing_names_by_hand_saves_nothing_about_emails() => WithUnread("""{ "HideNames": true, "HideEmails": false }""", (model, folder) =>
    {
        model.HideNames = false;
        model.SaveSettings();
        Assert.Equal((true, false, false), (model.HidesEmails, Settings.Load(folder).HideNames, Settings.Load(folder).HideEmails));
        return Task.CompletedTask;
    });

    [Fact]
    public Task What_is_turned_off_while_nobody_knows_is_saved_as_off() => WithUnread("""{ "CheckForUpdates": true, "DownloadUpdates": true, "Offline": false }""", (model, folder) =>
    {
        model.LooksForUpdates = Settings.OnlyWhenAsked;
        model.DownloadsUpdates = false;
        model.StaysOffline = true;
        var saved = Settings.Load(folder);
        Assert.Equal((false, false, true), (saved.CheckForUpdates, saved.DownloadUpdates, saved.Offline));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Only_emails_chosen_by_hand_is_saved() => WithUnread("{ }", (model, folder) =>
    {
        model.Hiding = App.Hiding.Emails;
        Assert.Equal((false, true), (Settings.Load(folder).HideNames, Settings.Load(folder).HideEmails));
        return Task.CompletedTask;
    });
}
