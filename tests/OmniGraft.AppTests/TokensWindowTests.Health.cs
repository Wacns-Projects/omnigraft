using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// The health check and the log in Help and about.
public sealed partial class TokensWindowTests
{
    internal static readonly HealthFinding WrongClock = new(HealthLevel.NeedsYou, "The clock isn't right", "Sign-ins can fail.", new(HealthPlace.Clock, "Open date and time", "Open the settings.")),
        SavedKey = new(HealthLevel.WorthKnowing, "Windows has ANTHROPIC_API_KEY saved for you", "It can be used.", new(HealthPlace.Variables, "Open variables", "Search.")), AllFine = new(HealthLevel.Fine, "There is enough space on the disk");

    /// Each finding also has the button that asks an assistant about it.
    internal static bool IsAsk(Button button) => AutomationProperties.GetName(button).StartsWith("Ask an assistant: ");

    internal static async Task Wait(Func<bool> until) { for (var i = 0; !until(); i++) { Assert.True(i < 500); await Task.Delay(10); } }

    [Fact]
    public void The_health_check_runs_only_when_asked_and_shows_what_needs_the_person_first() => OnWindowThread(async () =>
    {
        var (runs, told) = (0, new List<string>());
        var backend = new FakeBackend { CheckingHealth = (_, _) => { runs++; return Task.FromResult(new HealthResult([WrongClock, SavedKey, AllFine], 8, 8)); } };
        var (window, page, model) = await SettingsOf(backend, p => p.Help);
        var health = page.HelpPart.HealthPart;
        Assert.Equal(0, runs);
        Assert.False(health.NeedsCard.IsVisible || health.WorthCard.IsVisible || health.FinePart.IsVisible);
        MainWindow.Told += told.Add;
        Press(health.CheckButton);
        await Wait(() => !model.Health.IsRunning);
        await Idle(window);
        MainWindow.Told -= told.Add;
        Assert.True(health.NeedsCard.IsVisible && health.WorthCard.IsVisible && health.FinePart.IsVisible);
        Assert.True(PlaceIn(health.NeedsCard, page.HelpPart).Bottom <= PlaceIn(health.WorthCard, page.HelpPart).Top);
        Assert.False(health.FinePart.IsExpanded);
        Assert.Equal("1 thing is fine", health.FinePart.Header);
        Assert.StartsWith("1 thing needs you, 1 thing is worth knowing. Checked at ", model.Health.Status);
        Assert.True(health.CheckLine.NoteIsMessage);
        Assert.Contains("Needs you: The clock isn’t right.", Assert.Single(told));
        Assert.Contains(Inside<TextBlock>(health.WorthCard), t => t.Text == "Windows has ANTHROPIC_API_KEY saved for you");
        // Two buttons can say the same, so each tells what it is about.
        Assert.Equal("Open variables: Windows has ANTHROPIC_API_KEY saved for you", AutomationProperties.GetName(Inside<Button>(health.WorthCard).Single(b => b.IsVisible && !IsAsk(b))));
        Assert.Empty(backend.Shown);
        Press(Inside<Button>(health.NeedsCard).Single(b => b.IsVisible && !IsAsk(b)));
        await Wait(() => backend.Shown.Count > 0);
        Assert.Equal(["Clock"], backend.Shown);
        window.Close();
    });

    [Fact]
    public void A_saved_key_is_removed_after_a_question_and_can_be_put_back() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { CheckingHealth = (_, _) => Task.FromResult(new HealthResult([SavedKey with { Removable = ["ANTHROPIC_API_KEY"] }], 8, 8)) };
        var (window, page, model) = await SettingsOf(backend, p => p.Help);
        var health = page.HelpPart.HealthPart;
        await model.Health.CheckOrStopAsync();
        await Idle(window);
        Assert.False(health.RemovedCard.IsVisible);
        var line = Assert.Single(model.Health.WorthKnowing);
        Assert.Contains("ANTHROPIC_API_KEY", HealthModel.RemoveQuestion(line));
        Assert.Contains(Inside<Button>(health.WorthCard), b => b.IsVisible && AutomationProperties.GetName(b).StartsWith("Remove: "));
        backend.KeysProblem = new GraftException("It is locked.");
        await model.Health.RemoveAsync(line);
        Assert.Equal(("It is locked.", true), (line.Answer, line.CanRemove));
        backend.KeysProblem = null;
        await model.Health.RemoveAsync(line);
        await Idle(window);
        Assert.StartsWith("Removed.", line.Answer);
        Assert.False(line.CanRemove);
        Assert.True(health.RemovedCard.IsVisible);
        Press(Inside<Button>(health.RemovedCard).Single(b => b.IsVisible));
        await Wait(() => backend.KeysOut.Count == 0 && !model.Health.AnyRemoved);
        await Idle(window);
        Assert.False(health.RemovedCard.IsVisible);
        window.Close();
    });

    [Fact]
    public void What_to_do_in_a_place_or_without_a_button_stands_in_the_card() => OnWindowThread(async () =>
    {
        const string tell = "Quit OmniGraft and open it again.";
        var backend = new FakeBackend { CheckingHealth = (_, _) => Task.FromResult(new HealthResult([SavedKey with { Step = new(HealthPlace.ByHand, "", tell) { Beside = tell } }], 8, 8)) };
        var (window, page, model) = await SettingsOf(backend, p => p.Help);
        await model.Health.CheckOrStopAsync();
        await Idle(window);
        var card = page.HelpPart.HealthPart.WorthCard;
        Assert.Contains(Inside<TextBlock>(card), t => t.IsVisible && t.Text == tell);
        Assert.DoesNotContain(Inside<Button>(card), b => b.IsVisible && !IsAsk(b));
        window.Close();
    });

    [Fact]
    public void The_check_can_be_stopped_and_keeps_what_was_found() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { CheckingHealth = async (done, cancel) => { done(3); try { await Task.Delay(Timeout.Infinite, cancel); } catch (OperationCanceledException) { } return new([AllFine], 3, 8); } };
        var (window, page, model) = await SettingsOf(backend, p => p.Help);
        var button = page.HelpPart.HealthPart.CheckButton;
        Press(button);
        await Wait(() => model.Health.Status.Contains($"3 of {HealthCheck.Count}"));
        Assert.Equal(("Stop", "Stop checking"), (button.Content, AutomationProperties.GetName(button)));
        Press(button);
        await Wait(() => !model.Health.IsRunning);
        Assert.Equal(("Stopped. 3 of 8 checks were done.", "Check now", 1), (model.Health.Status, button.Content, model.Health.Fine.Count));
        window.Close();
    });

    [Fact]
    public void A_step_can_lead_to_another_part_of_the_settings() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { CheckingHealth = (_, _) => Task.FromResult(new HealthResult([WrongClock with { Step = new(HealthPlace.Storage, "Open Storage", "Free some.") }], 8, 8)) };
        var (window, page, model) = await SettingsOf(backend, p => p.Help);
        await model.Health.CheckOrStopAsync();
        await Idle(window);
        Press(Inside<Button>(page.HelpPart.HealthPart.NeedsCard).Single(b => b.IsVisible && !IsAsk(b)));
        Assert.Equal(page.Storage, page.Category);
        Assert.Empty(backend.Shown);
        window.Close();
    });

    [Fact]
    public void The_log_has_its_level_and_its_folder_in_Help_and_nothing_in_Limits() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var (window, page, model) = await SettingsOf(backend, p => p.Help);
        Assert.Equal(LogDetail.Problems, page.HelpPart.LogChoice.SelectedValue);
        page.HelpPart.LogChoice.SelectedValue = LogDetail.Everything;
        Assert.Equal(LogDetail.Everything, model.Settings.LogDetail);
        Press(page.HelpPart.LogButton);
        await Wait(() => backend.Shown.Count > 0);
        Assert.Equal(["log"], backend.Shown);
        backend.ShowProblem = new GraftException("Nothing has been written yet.");
        Press(page.HelpPart.LogButton);
        await Wait(() => page.HelpPart.LogProblem.Text.Length > 0);
        Assert.Equal("Nothing has been written yet.", page.HelpPart.LogProblem.Text);
        Assert.DoesNotContain(Inside<SettingLine>(page.Limits), l => l.Text.Contains("log", StringComparison.OrdinalIgnoreCase));
        window.Close();
    });

    [Fact]
    public void The_log_goes_into_the_report_only_after_the_person_added_and_saw_it() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        backend.LogLines.Add("2026-12-25 10:00:00  app  started");
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        var copied = new List<string>();
        var dialog = new ReportDialog(model) { Copy = copied.Add, AskForFile = () => null, Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
        dialog.Show();
        await dialog.Looked;
        Assert.False(dialog.LogBox.IsChecked);
        Press(dialog.CopyButton);
        Assert.DoesNotContain("started", copied[0]);
        dialog.LogBox.IsChecked = true;
        await Wait(() => dialog.ReportText.Text.Contains("started"));
        Press(dialog.CopyButton);
        Assert.EndsWith("Last lines of the log:\n2026-12-25 10:00:00  app  started", copied[1]);
        Press(dialog.IssueButton);
        await Wait(() => backend.Shown.Count > 0);
        Assert.EndsWith("started", Uri.UnescapeDataString(backend.Shown[0]));
        dialog.LogBox.IsChecked = false;
        Press(dialog.CopyButton);
        Assert.Equal(copied[0], copied[2]);
        // More than fits into an address is for the person to paste, and they are told.
        for (var i = 0; i < 40; i++) backend.LogLines.Add($"2026-12-25 10:00:{i:00}  app  problem, GraftException in {new string('A', 100)}.Open");
        dialog.LogBox.IsChecked = true;
        await Wait(() => dialog.ReportText.Text.Contains("AAAA"));
        Press(dialog.IssueButton);
        await Wait(() => dialog.IssueStatus.Text.Length > 0);
        Assert.Contains("too long", dialog.IssueStatus.Text);
        Assert.DoesNotContain("AAAA", backend.Shown[1]);
        dialog.Close();
    });

    [Fact]
    public void A_problem_is_logged_once_however_often_it_is_worded()
    {
        var (heard, e, before) = (new List<Exception>(), new GraftException("Made up."), Problem.Failed);
        Problem.Failed = its => { if (its == e) heard.Add(its); };
        try { Assert.Equal("Made up.", Problem.Describe(e, "x")); Problem.Describe(e, "y"); }
        finally { Problem.Failed = before; }
        Assert.Single(heard);
    }

    [Theory]
    [InlineData("""{ "KeepUsageLog": true }""", LogDetail.Everything)]
    [InlineData("""{ "KeepUsageLog": false }""", LogDetail.Problems)]
    [InlineData("""{ "KeepUsageLog": true, "LogDetail": "Off" }""", LogDetail.Off)]
    [InlineData("{}", LogDetail.Problems)]
    public void Who_kept_the_log_of_usage_checks_still_does(string saved, LogDetail expected)
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        File.WriteAllText(Path.Combine(folder, "settings.json"), saved);
        var settings = App.Settings.Load(folder);
        Assert.Equal(expected, settings.LogDetail);
        // The command reads the same out of what the window saves.
        settings.Save(folder);
        Assert.Equal(expected, ProblemLog.DetailIn(folder));
        Directory.Delete(folder, true);
    }

    [Fact]
    public void Settings_that_cannot_be_read_mean_no_log_until_they_can_and_that_is_never_saved()
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        var file = Path.Combine(folder, "settings.json");
        App.Settings Damaged() { File.WriteAllText(file, "{ broken"); return App.Settings.Load(folder); }
        var settings = Damaged();
        Assert.Equal((LogDetail.Off, LogDetail.Problems), (settings.LogNow, settings.LogDetail));
        // Another setting that is changed replaces the file with the original ones.
        settings.Save(folder);
        Assert.Equal((LogDetail.Problems, LogDetail.Problems), (settings.LogNow, ProblemLog.DetailIn(folder)));
        Assert.Equal(LogDetail.Problems, App.Settings.Load(folder).LogNow);
        // One the person makes meanwhile counts at once.
        (settings = Damaged()).ChooseLog(LogDetail.Everything);
        Assert.Equal(LogDetail.Everything, settings.LogNow);
        // The file was only held for a moment: what it says counts, and stays.
        settings = Damaged();
        File.WriteAllText(file, """{ "LogDetail": "Actions" }""");
        Assert.Equal(LogDetail.Actions, settings.LogNow);
        settings = Damaged();
        File.WriteAllText(file, """{ "LogDetail": "Off" }""");
        settings.Save(folder);
        Assert.Equal(LogDetail.Off, App.Settings.Load(folder).LogDetail);
        Directory.Delete(folder, true);
    }

    [Fact]
    public async Task Settings_that_are_held_are_not_replaced_and_nothing_stays_nothing()
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        var file = Path.Combine(folder, "settings.json");
        const string saved = """{ "LogDetail": "Off", "Rings": true }""";
        File.WriteAllText(file, saved);
        FileStream Held() => new(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        App.Settings settings;
        using (Held())
        {
            settings = App.Settings.Load(folder);
            Assert.ThrowsAny<IOException>(() => settings.Save(folder));
            // Not even when the person chose meanwhile. It counts, but can't be saved.
            settings.ChooseLog(LogDetail.Actions);
            Assert.ThrowsAny<IOException>(() => settings.Save(folder));
            Assert.Equal(LogDetail.Actions, settings.LogNow);
        }
        Assert.Equal(saved, File.ReadAllText(file));
        settings.Save(folder);
        Assert.Equal(LogDetail.Actions, ProblemLog.DetailIn(folder));
        // Let go while it is being saved.
        File.WriteAllText(file, saved);
        var held = Held();
        settings = App.Settings.Load(folder);
        var saving = Task.Run(() => settings.Save(folder));
        await Task.Delay(300);
        held.Dispose();
        await saving;
        Assert.Equal(LogDetail.Off, ProblemLog.DetailIn(folder));
        Directory.Delete(folder, true);
    }

    [Fact]
    public void Settings_that_may_not_be_read_are_not_replaced()
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        var file = new FileInfo(Path.Combine(folder, "settings.json"));
        const string saved = """{ "LogDetail": "Off" }""";
        File.WriteAllText(file.FullName, saved);
        var rule = new System.Security.AccessControl.FileSystemAccessRule(System.Security.Principal.WindowsIdentity.GetCurrent().User!, System.Security.AccessControl.FileSystemRights.ReadData, System.Security.AccessControl.AccessControlType.Deny);
        var rights = file.GetAccessControl(System.Security.AccessControl.AccessControlSections.Access);
        rights.AddAccessRule(rule);
        file.SetAccessControl(rights);
        try
        {
            var settings = App.Settings.Load(folder);
            Assert.Equal(LogDetail.Off, settings.LogNow);
            Assert.Throws<UnauthorizedAccessException>(() => settings.Save(folder));
        }
        finally { rights.RemoveAccessRule(rule); file.SetAccessControl(rights); }
        Assert.Equal(saved, File.ReadAllText(file.FullName));
        Directory.Delete(folder, true);
    }
}
