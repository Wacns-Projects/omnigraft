using System.IO;
using System.Text.Json.Nodes;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;
using Settings = OmniGraft.App.Settings;

namespace OmniGraft.AppTests;

/// What the omnigraft command asks the open window for, and that both mean the same by a setting.
public sealed class CommandAsksTests : IDisposable
{
    public CommandAsksTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    private readonly FakeBackend backend = new() { NewVersion = "9.0.0" };
    private readonly string folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
    private string Place => Path.Combine(folder, "settings.json");
    public void Dispose() { (MainModel.ForCallers, MainModel.ForWork) = (TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(15)); Directory.Delete(folder, true); }

    public static TheoryData<string> Names => [.. SettingTable.All.Select(s => s.Name)];

    [Theory]
    [MemberData(nameof(Names))]
    public void The_command_and_the_window_mean_the_same_by_a_setting(string name)
    {
        var its = SettingTable.Find(name)!;
        Assert.Contains(SettingsBackup.All, k => (k.Property, k.Group, k.Name) == (its.Property, its.Group, its.Title));
        Assert.DoesNotContain(its.Property, SettingsBackup.Notes);
        Assert.Equal(its.Find(its.Standard), its.In(new Settings().ToJson()));
        foreach (var value in its.Values)
        {
            var read = Settings.From(new() { [its.Property] = value.Node, ["ProxyAddress"] = "http://proxy.example.com:8080" }).ToJson();
            Assert.Equal(value.Json, read[its.Property]?.ToJsonString());
        }
        // None is missing.
        var type = typeof(Settings).GetProperty(its.Property)!.PropertyType;
        Assert.Equal(its.Property switch
        {
            "AlertBelow" => Settings.AlertChoices.Length, "RefreshEvery" => Settings.RefreshChoices.Length, "RedBelow" => Settings.RedChoices.Length, "AmberBelow" => Settings.AmberChoices.Length,
            "UpdatesEvery" => Settings.UpdateChoices.Length, "QuietFrom" or "QuietTo" => 48, "WarnOfCost" => 5, "HoldAgentsBelow" => Settings.HoldChoices.Length, _ => type.IsEnum ? Enum.GetValues(type).Length : 2,
        }, its.Values.Count);
    }

    /// With everything that others need.
    private static void Prepare(Settings s) => (s.QuietAtNight, s.ProxyAddress) = (true, "http://proxy.example.com:8080");

    [Theory]
    [MemberData(nameof(Names))]
    public async Task The_window_takes_over_every_choice(string name)
    {
        Prepare(backend.LoadSettings());
        var model = new MainModel(backend);
        await model.LoadAsync();
        var its = SettingTable.Find(name)!;
        foreach (var value in its.Values.Append(its.Values[0]))
        {
            Assert.Equal(new(true, ""), await model.AnswerCommandAsync(new(AppAsk.Set, name, value.Word)));
            Assert.Equal(value, its.In(model.Settings.ToJson()));
        }
        model.Quit();
    }

    [Fact]
    public async Task Neither_side_loses_a_choice()
    {
        File.WriteAllText(Place, """{ "Rings": true, "Theme": "Dark" }""");
        backend.SettingsIn = folder;
        var model = new MainModel(backend);
        model.ShowUsed = true;
        Assert.Equal(new(true, ""), await model.AnswerCommandAsync(new(AppAsk.Set, "theme", "light")));
        model.ShowPace = false;
        var saved = Settings.Load(folder);
        Assert.Equal((true, Theme.Light, true, false), (saved.Rings, saved.Theme, saved.ShowUsed, saved.ShowPace));
    }

    [Fact]
    public async Task The_window_refuses_what_it_wouldnt_offer_and_what_it_cant_save()
    {
        backend.SettingsIn = folder;
        File.WriteAllText(Place, """{ "Theme": "Dark" }""");
        using (new FileStream(Place, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) _ = new MainModel(backend) is var unread
            && !(await unread.AnswerCommandAsync(new(AppAsk.Set, "theme", "light"))).Done ? true : throw new InvalidOperationException();
        var model = new MainModel(backend);
        Assert.StartsWith("This needs quiet hours", (await model.AnswerCommandAsync(new(AppAsk.Set, "quiet-from", "21:30"))).Say);
        foreach (var ask in new AppAsk[] { new(AppAsk.Set, "theme", "pink"), new(AppAsk.Set, "CommandProgram", "x"), new("run", "x"), new(AppAsk.Update, Value: "x") })
            Assert.False((await model.AnswerCommandAsync(ask)).Done);
        Assert.Equal("""{ "Theme": "Dark" }""", File.ReadAllText(Place));
        backend.SettingsProblem = new IOException("held");
        Assert.Contains("couldn't save", (await model.AnswerCommandAsync(new(AppAsk.Set, "theme", "light"))).Say);
    }

    [Fact]
    public void A_file_that_the_command_made_starts_the_window_as_without_one()
    {
        var first = Settings.Load(folder).ToJson();
        SettingsFile.Change(folder, SettingTable.Find("theme")!, SettingTable.Find("theme")!.Find("dark")!, MainModel.VersionNumber);
        first["Theme"] = "Dark";
        Assert.Equal(first.ToJsonString(), Settings.Load(folder).ToJson().ToJsonString());
    }

    private async Task<(MainModel Model, Func<int> Ends)> Updating()
    {
        var model = new MainModel(backend);
        var ends = 0;
        model.ReadyToUpdate += () => ends++;
        await model.LoadAsync();
        return (model, () => ends);
    }

    private static async Task Until(Func<bool> done) { for (var i = 0; !done(); i++) { Assert.True(i < 1000); await Task.Delay(5); } }

    [Fact]
    public async Task An_update_waits_for_the_command_that_asked_and_ends_nothing_else()
    {
        MainModel.ForCallers = TimeSpan.FromMilliseconds(500);
        var (model, ends) = await Updating();
        // This test itself still runs then.
        var answer = await model.AnswerCommandAsync(new(AppAsk.Update, Value: "9.0.0") { Callers = [Environment.ProcessId] });
        Assert.True(answer.Done, answer.Say);
        Assert.Equal((0, false), (ends(), backend.Installing));
        await Until(() => ends() > 0);
        Assert.Equal((true, true, "9.0.0"), (backend.Installing, backend.WasByItself, model.Settings.Installing));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task A_test_version_is_installed_only_for_whoever_gets_them(bool wants, bool installs)
    {
        (backend.TestVersion, backend.LoadSettings().TestVersions) = ("9.1.0", wants);
        var (model, ends) = await Updating();
        var answer = await model.AnswerCommandAsync(new(AppAsk.Update, Value: "9.1.0"));
        Assert.Equal(installs, answer.Done);
        if (installs) await Until(() => ends() > 0);
        Assert.Equal(installs, backend.Installing);
    }

    [Fact]
    public async Task A_program_that_begins_meanwhile_keeps_the_update_away()
    {
        var (model, ends) = await Updating();
        var looks = 0;
        backend.InUse = () => looks++ > 0;
        Assert.True((await model.AnswerCommandAsync(new(AppAsk.Update, Value: "9.0.0"))).Done);
        await Until(() => model.UpdateFailed);
        Assert.Equal((0, false, ""), (ends(), backend.Installing, model.Settings.Installing));
        Assert.Contains("still running in a terminal", model.UpdateStatus);
    }

    [Theory]
    [InlineData("9.0.0")] [InlineData("9.1.0")] [InlineData(null)]
    public async Task A_check_that_begins_meanwhile_doesnt_swallow_the_update(string? found)
    {
        MainModel.ForCallers = TimeSpan.FromMilliseconds(300);
        var (model, ends) = await Updating();
        Assert.True((await model.AnswerCommandAsync(new(AppAsk.Update, Value: "9.0.0") { Callers = [Environment.ProcessId] })).Done);
        backend.CheckAnswer = new();
        var check = model.CheckForUpdateAsync(asked: true);
        await Task.Delay(700);
        Assert.Equal((0, false), (ends(), model.UpdateFailed));
        backend.CheckAnswer.SetResult(found);
        await check;
        await Until(() => ends() > 0 || model.UpdateFailed);
        // The person agreed to the one version.
        Assert.Equal(found == "9.0.0", backend.Installing);
        if (found != "9.0.0") Assert.StartsWith("OmniGraft 9.0.0 wasn’t installed", model.UpdateStatus);
    }

    [Theory]
    [InlineData("work", false, "OmniGraft is in the middle of something")]
    [InlineData("work", true, "OmniGraft is in the middle of something")]
    [InlineData("dialog", false, "A dialog or another window of OmniGraft is open")]
    [InlineData("dialog", true, "A dialog or another window of OmniGraft is open")]
    public async Task An_update_never_cuts_off_what_the_person_does_in_the_window(string what, bool isLater, string says)
    {
        (MainModel.ForCallers, MainModel.ForWork) = (TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(200));
        var (model, ends) = await Updating();
        void Begin() { if (what == "work") model.Awake.Choice = 2; else model.HasDialog = () => true; }
        if (!isLater) Begin();
        var answer = await model.AnswerCommandAsync(new(AppAsk.Update, Value: "9.0.0") { Callers = [Environment.ProcessId] });
        Assert.Equal(isLater, answer.Done);
        if (isLater) { Begin(); await Until(() => model.UpdateFailed || ends() > 0); }
        Assert.StartsWith(says, isLater ? model.UpdateStatus : answer.Say);
        Assert.Equal((0, false), (ends(), backend.Installing));
    }

    [Fact]
    public async Task A_session_that_begins_while_the_update_waits_for_the_window_is_never_ended()
    {
        var (model, ends) = await Updating();
        Assert.True((await model.AnswerCommandAsync(new(AppAsk.Update, Value: "9.0.0"))).Done);
        var looks = 0;
        model.HasDialog = () => { if (++looks < 3) return true; backend.InUse = () => true; return false; };
        await Until(() => model.UpdateFailed || ends() > 0);
        Assert.Equal((0, false), (ends(), backend.Installing));
        Assert.Contains("still running in a terminal", model.UpdateStatus);
    }

    [Theory]
    [InlineData("in use", "Another program of OmniGraft is running")]
    [InlineData("offline", "OmniGraft is set to stay offline")]
    [InlineData("portable", "This copy of OmniGraft wasn't installed")]
    [InlineData("skipped", "You skipped OmniGraft 9.0.0")]
    [InlineData("gone", "The open OmniGraft is already")]
    [InlineData("newer", "OmniGraft 9.1.0 is out by now")]
    public async Task An_update_that_cant_be_installed_says_why(string what, string says)
    {
        var settings = backend.LoadSettings();
        if (what == "in use") backend.InUse = () => true;
        if (what == "offline") settings.Offline = true;
        if (what == "portable") backend.FromSetup = false;
        if (what == "skipped") settings.SkippedVersion = "9.0.0";
        if (what == "gone") backend.NewVersion = null;
        if (what == "newer") backend.NewVersion = "9.1.0";
        var (model, ends) = await Updating();
        var answer = await model.AnswerCommandAsync(new(AppAsk.Update, Value: "9.0.0"));
        Assert.False(answer.Done);
        Assert.StartsWith(says, answer.Say);
        await Task.Delay(300);
        Assert.Equal((0, false), (ends(), backend.Installing));
    }
}
