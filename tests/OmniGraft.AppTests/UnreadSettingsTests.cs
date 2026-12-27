using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json.Nodes;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;
using Settings = OmniGraft.App.Settings;

namespace OmniGraft.AppTests;

/// Settings that OmniGraft couldn't read when it started are never lost.
public sealed partial class UnreadSettingsTests : IDisposable
{
    private const string Own = """
        { "LogDetail": "Off", "Rings": true, "Theme": "Dark", "HiddenPages": [ "chats" ], "Zoom": 125, "LastPage": "agents", "WindowPlace": { "Left": 7, "Top": 8, "Width": 900, "Height": 700 },
          "Limits": [ { "App": "Claude", "Name": "Weekly", "Label": "Week" }, { "App": "Claude", "Name": "5-hour", "Hidden": true } ], "Keys": { "Find": "Ctrl+K" }, "FromLater": { "a": [ 1, 2 ] } }
        """;
    private readonly string folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
    private string Place => Path.Combine(folder, "settings.json");
    private JsonObject InFile => JsonNode.Parse(File.ReadAllText(Place))!.AsObject();

    public UnreadSettingsTests() => File.WriteAllText(Place, Own);
    public void Dispose() => Directory.Delete(folder, true);

    private FileStream Held() => new(Place, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    private Settings StartedWhileHeld() { using (Held()) return Settings.Load(folder); }

    private void IsAllThere(string? except = null)
    {
        var (was, now) = (JsonNode.Parse(Own)!.AsObject(), InFile);
        foreach (var (name, value) in was.Where(w => w.Key != except))
            Assert.True(JsonNode.DeepEquals(value, now[name]), $"{name} was {value?.ToJsonString()} and is {now[name]?.ToJsonString()}");
        foreach (var name in new[] { "HideNames", "HideEmails" }) Assert.Equal(was.ContainsKey(name), now.ContainsKey(name));
    }

    [Fact]
    public void Without_any_settings_names_are_shown()
    {
        File.Delete(Place);
        var settings = Settings.Load(folder);
        Assert.Equal((false, false), (settings.HideNames, settings.HideEmails));
        settings.Save(folder);
        Assert.Equal((false, false), (Settings.Load(folder).HideNames, Settings.Load(folder).HideEmails));
    }

    [Fact]
    public void Hidden_only_for_now_is_never_saved_also_when_the_file_is_gone()
    {
        var settings = StartedWhileHeld();
        Assert.Equal((true, true, false), (settings.HideNames, settings.HideEmails, settings.HasUnsaved));
        File.Delete(Place);
        for (var i = 0; i < 2; i++)
        {
            settings.Save(folder);
            Assert.Equal((false, false), (Settings.Load(folder).HideNames, Settings.Load(folder).HideEmails));
        }
        Assert.True(settings.HideNames);
    }

    [Fact]
    public void Shown_and_hidden_again_by_hand_while_the_file_was_held_is_saved()
    {
        var settings = StartedWhileHeld();
        settings.HideNames = false;
        Assert.True(settings.HasUnsaved);
        settings.HideNames = true;
        settings.Save(folder);
        Assert.Equal((true, false), (Settings.Load(folder).HideNames, Settings.Load(folder).HideEmails));
    }

    [Fact]
    public void Held_at_the_start_and_free_later_the_place_of_the_window_costs_nothing()
    {
        var settings = StartedWhileHeld();
        for (var i = 0; i < 2; i++)
        {
            // What WindowPlace.Remember does, without a choice of the person.
            (settings.WindowPlace, settings.LastPage) = (new(i, 0, 1100, 800), "settings");
            settings.Save(folder);
            IsAllThere();
        }
        Assert.Equal((true, Theme.Dark, 125), (Settings.Load(folder).Rings, Settings.Load(folder).Theme, Settings.Load(folder).Zoom));
    }

    [Fact]
    public void Denied_at_the_start_and_allowed_later_nothing_is_lost()
    {
        var file = new FileInfo(Place);
        var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ReadData, AccessControlType.Deny);
        var rights = file.GetAccessControl(AccessControlSections.Access);
        rights.AddAccessRule(rule);
        file.SetAccessControl(rights);
        Settings settings;
        try { settings = Settings.Load(folder); }
        finally { rights.RemoveAccessRule(rule); file.SetAccessControl(rights); }
        settings.LastPage = "settings";
        settings.Save(folder);
        IsAllThere();
    }

    [Fact]
    public void Asking_what_is_logged_before_the_save_costs_nothing()
    {
        var settings = StartedWhileHeld();
        Assert.Equal(LogDetail.Off, settings.LogNow);
        settings.LastPage = "settings";
        settings.Save(folder);
        IsAllThere();
        Assert.Equal(LogDetail.Off, settings.LogNow);
    }

    [Fact]
    public void Only_what_the_person_changed_goes_on_top()
    {
        Settings settings;
        using (Held())
        {
            settings = Settings.Load(folder);
            settings.Theme = Theme.Light;
            settings.HiddenPages.Add("agents");
            settings.Limits.Add(new(Provider.Claude, "Weekly", "Seven days"));
            settings.Keys["Names"] = "Ctrl+J";
            Assert.ThrowsAny<IOException>(() => settings.Save(folder));
        }
        Assert.Equal(Own, File.ReadAllText(Place));
        settings.Save(folder);
        var now = Settings.Load(folder);
        Assert.Equal((Theme.Light, true, 125, LogDetail.Off), (now.Theme, now.Rings, now.Zoom, now.LogDetail));
        Assert.Equal(["chats", "agents"], now.HiddenPages);
        Assert.Equal([("Weekly", "Seven days", false), ("5-hour", "", true)], now.Limits.Select(l => (l.Name, l.Label, l.Hidden)));
        Assert.Equal(["Find", "Names"], InFile["Keys"]!.AsObject().Select(k => k.Key));
        Assert.NotNull(InFile["FromLater"]);
        // Back to the original one is a choice too.
        settings.Theme = Theme.System;
        settings.HiddenPages.Remove("agents");
        settings.Save(folder);
        now = Settings.Load(folder);
        Assert.Equal((Theme.System, true), (now.Theme, now.Rings));
        Assert.Equal(["chats"], now.HiddenPages);
    }

    [Fact]
    public void What_was_changed_while_the_file_was_held_is_saved_at_the_end()
    {
        var backend = new FakeBackend { SettingsIn = folder };
        MainModel model;
        using (Held())
        {
            model = new(backend);
            model.Settings.Theme = Theme.Light;
            model.SaveSettings();
            Assert.True(model.MessageIsError);
            Assert.Contains("open it again", model.SettingsNote);
        }
        model.Quit();
        IsAllThere(except: "Theme");
        Assert.Equal(Theme.Light, Settings.Load(folder).Theme);
    }

    [Fact]
    public void A_file_that_is_only_open_for_writing_is_read()
    {
        using var open = new FileStream(Place, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
        var settings = Settings.Load(folder);
        Assert.Equal((true, Theme.Dark, LogDetail.Off), (settings.Rings, settings.Theme, settings.LogDetail));
    }

    [Theory]
    [InlineData("")]
    [InlineData("""{ "LogDetail": "Off", "Rin""")]
    public async Task A_file_that_is_half_written_is_read_again(string half)
    {
        File.WriteAllText(Place, half);
        var loading = Task.Run(() => Settings.Load(folder));
        await Task.Delay(150);
        File.WriteAllText(Place, Own);
        Assert.Equal((true, Theme.Dark), ((await loading).Rings, (await loading).Theme));
    }

    [Fact]
    public void A_file_that_somebody_is_still_writing_is_not_called_damaged()
    {
        const string half = """{ "Rings": tr""";
        File.WriteAllText(Place, half);
        Settings settings;
        using (new FileStream(Place, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
        {
            settings = Settings.Load(folder);
            Assert.ThrowsAny<IOException>(() => settings.Save(folder));
        }
        Assert.Equal(half, File.ReadAllText(Place));
        // Nobody has it open any more, and it is still no settings.
        settings.Save(folder);
        Assert.False(Settings.Load(folder).Rings);
    }
}
