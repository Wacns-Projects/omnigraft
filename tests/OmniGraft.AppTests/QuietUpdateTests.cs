using System.Reflection;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// Installing an update without asking, and everything that keeps it from that.
public sealed partial class QuietUpdateTests
{
    public QuietUpdateTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    private readonly FakeBackend backend = new() { NewVersion = "9.0.0" };
    private readonly List<string> told = [];
    private DateTimeOffset time = AppTests.Now;
    private int ends;
    private bool hasWindow;

    private async Task<MainModel> Start(Action<Settings>? choose = null)
    {
        backend.LoadSettings().InstallUpdates = true;
        choose?.Invoke(backend.LoadSettings());
        var model = new MainModel(backend, () => time) { HasWindow = () => hasWindow };
        model.Alert += (title, _) => told.Add(title);
        model.UpdateAnswered += () => { if (model.UpdateStatus.Length > 0) told.Add("said: " + model.UpdateStatus); };
        model.ReadyToUpdate += () => ends++;
        // As in the running app, where it waits for an update that is being prepared.
        _ = model.Backup.IsFree;
        await model.LoadAsync();
        await model.CheckForUpdateAsync();
        return model;
    }

    /// As the running app does, every minute.
    private async Task Pass(MainModel model, int minutes)
    {
        for (var i = 0; i < minutes; i++, time = time.AddMinutes(1)) await model.InstallQuietlyAsync();
    }

    [Fact]
    public async Task It_installs_when_nothing_was_open_for_a_while_and_comes_back_without_a_window()
    {
        var model = await Start();
        Assert.True(model.UpdateIsReady);
        await Pass(model, 5);
        Assert.Equal(0, ends);
        await Pass(model, 1);
        Assert.Equal((1, true, false, "9.0.0", "9.0.0"), (ends, backend.Installing, backend.CameBackWithWindow, model.Settings.Installing, model.Settings.QuietTried));
        Assert.True(backend.WasByItself);
        // Nobody was disturbed.
        Assert.Empty(told);
    }

    [Fact]
    public async Task Minimized_to_the_taskbar_it_installs_too_and_comes_back_minimized()
    {
        var model = await Start();
        model.WaitsInTaskbar = () => true;
        await Pass(model, 6);
        Assert.Equal((1, false, true), (ends, backend.CameBackWithWindow, backend.CameBackMinimized));
    }

    [Theory]
    [InlineData("not chosen")]
    [InlineData("no download")]
    [InlineData("no checks")]
    [InlineData("skipped")]
    [InlineData("a window")]
    [InlineData("a command")]
    [InlineData("signing in")]
    [InlineData("reading usage")]
    [InlineData("opening an account")]
    [InlineData("the PC is kept awake")]
    [InlineData("work of a page")]
    [InlineData("a budget that is typed")]
    [InlineData("a dictation")]
    [InlineData("dictated words that wait")]
    [InlineData("a speech model being downloaded")]
    [InlineData("a backup or a restore")]
    [InlineData("an erase")]
    [InlineData("work on several accounts")]
    [InlineData("tried before")]
    [InlineData("settings are not saved")]
    [InlineData("a notification whose details were hidden")]
    public async Task It_never_installs_with(string what)
    {
        var model = await Start(s =>
        {
            if (what == "not chosen") s.InstallUpdates = false;
            if (what == "no download") s.DownloadUpdates = false;
            if (what == "no checks") s.CheckForUpdates = false;
            if (what == "skipped") s.SkippedVersion = "9.0.0";
            if (what == "tried before") s.QuietTried = "9.0.0";
        });
        if (what == "a notification whose details were hidden") model.Withhold("Claude has finished", "Send the report");
        if (what == "a window") hasWindow = true;
        if (what == "a command") backend.InUse = () => true;
        if (what == "signing in") model.AllRows.First().SigningIn = true;
        if (what == "reading usage") model.AllRows.First().Reading = true;
        if (what == "opening an account") model.AllRows.First().Busy = true;
        if (what == "the PC is kept awake") model.Awake.Choice = 2;
        if (what == "work of a page") model.Watched(0, _ => true);
        if (what == "a budget that is typed") model.Tokens().MonthBudget.Text = "250";
        if (what == "a dictation") model.Dictation.Example("");
        if (what == "dictated words that wait") model.Dictation.Example("Hello.");
        if (what == "a speech model being downloaded") model.Dictation.ExampleSetup();
        if (what == "a backup or a restore") typeof(BackupModel).GetField("isBusy", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(model.Backup, true);
        if (what == "an erase") typeof(BackupModel).GetProperty(nameof(BackupModel.IsErasing))!.SetValue(model.Backup, true);
        if (what == "work on several accounts") typeof(SeveralWork).GetProperty(nameof(SeveralWork.IsIdle))!.SetValue(model.Several, false);
        if (what == "settings are not saved") backend.SettingsProblem = new System.IO.IOException("The disk is full.");
        await Pass(model, 60);
        Assert.Equal((0, false), (ends, backend.Installing));
        if (what is "not chosen" or "no download" or "tried before") Assert.NotEmpty(told);
        else if (what != "no checks") Assert.Empty(told);
    }

    /// It is only in memory then, and after a restart the other PCs would win over it.
    [Fact]
    public async Task A_change_that_could_not_be_noted_for_the_other_PCs_is_waited_for()
    {
        var sync = new Unnoted();
        backend.Sync = sync;
        var model = await Start();
        model.Settings.Theme = Theme.Dark;
        model.SaveSettings();
        await Pass(model, 30);
        Assert.Equal(0, ends);
        sync.IsStuck = false;
        await model.Sync.LookAsync();
        Assert.Equal("\"Dark\"", sync.State.Entries["Theme"].Value.ToJsonString());
        await Pass(model, 30);
        Assert.Equal(1, ends);
    }

    /// It doesn't hold the update back, as nobody may come for days. So it has to be there afterwards.
    [Fact]
    public async Task What_came_from_another_PC_is_still_said_after_the_update()
    {
        var sync = new Unnoted("quiet") { IsStuck = false };
        backend.Sync = sync;
        var model = await Start();
        sync.Others = [new(new('d', 32), "", new Dictionary<string, SyncEntry> { ["MuteSounds"] = new(true, time.ToUnixTimeMilliseconds(), new('d', 32)) })];
        await model.Sync.LookAsync();
        Assert.Contains("You are told less on this PC now", model.Message);
        await Pass(model, 30);
        Assert.Equal(1, ends);

        var next = new MainModel(backend, () => time);
        Assert.Equal((model.Message, false), (next.Message, next.MessageIsError));
        // Said once in the list, however often it starts.
        Assert.Single(backend.Notices, n => n.Text == model.Message);
        // What else is said and answered meanwhile isn't an answer to this.
        next.Say("Added “spare”.");
        next.Say("");
        Assert.Equal(model.Message, new MainModel(backend, () => time).Message);
    }

    /// Another program can hold that file for seconds.
    [Fact]
    public async Task What_is_being_added_to_the_past_notifications_is_there_before_it_installs()
    {
        var model = await Start();
        await Pass(model, 4);
        using var free = new ManualResetEventSlim();
        backend.SavingNotices = () => free.Wait(TimeSpan.FromSeconds(20));
        Assert.True(model.MayTellOfUpdate(Provider.Claude));
        time = time.AddMinutes(10);
        var installing = model.InstallQuietlyAsync();
        await Task.Delay(500);
        Assert.Equal((0, 0), (ends, backend.Notices.Count));
        free.Set();
        await installing;
        Assert.Equal((1, 1), (ends, backend.Notices.Count));
    }

    private sealed class Unnoted(string group = "look") : ISettingsSync
    {
        public bool IsStuck { get; set; } = true;
        public SyncState State { get; private set; } = new() { On = true, Folder = @"D:\Cloud", Id = new('a', 32), Groups = [group], Active = SyncGroups.Of([group]) };
        public IReadOnlyList<SyncFile> Others { get; set; } = [];
        public SyncState Load() => State;
        public void Save(SyncState state) { if (IsStuck) throw new System.IO.IOException("The disk is full."); State = state; }
        public string? Refuses(string folder) => null;
        public SyncRead Read(string folder, string own) => new(Others.Count > 0, Others);
        public void Write(string folder, SyncFile file) { }
        public void Remove(string folder, SyncState state) { }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_begins_during_the_last_check_keeps_it_from_installing(bool isWindow)
    {
        var model = await Start();
        var checks = backend.UpdateChecks;
        backend.InUse = () => { if (isWindow) hasWindow = true; else model.AllRows.First().Busy = true; return false; };
        await Pass(model, 10);
        Assert.Equal((checks + 1, 0, false, ""), (backend.UpdateChecks, ends, backend.Installing, model.Settings.QuietTried));
        Assert.True(model is { CanUpdate: true, OffersInstall: true });
    }

    [Fact]
    public async Task The_time_without_a_window_begins_again_with_each_one()
    {
        var model = await Start();
        await Pass(model, 4);
        hasWindow = true;
        await Pass(model, 1);
        hasWindow = false;
        await Pass(model, 5);
        Assert.Equal(0, ends);
        await Pass(model, 1);
        Assert.Equal(1, ends);
    }

    [Fact]
    public async Task A_window_that_was_used_between_two_looks_counts_too()
    {
        var model = await Start();
        await Pass(model, 5);
        // Restored, used and minimized again within the minute.
        time = time.AddSeconds(-20);
        model.WasUsed();
        time = time.AddSeconds(20);
        await Pass(model, 5);
        Assert.Equal(0, ends);
        await Pass(model, 1);
        Assert.Equal(1, ends);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task A_window_that_is_opened_while_an_update_is_prepared_comes_back(bool wasMinimized, bool isOpened)
    {
        var model = await Start(s => s.InstallUpdates = false);
        model.WaitsInTaskbar = () => wasMinimized;
        backend.Preparing = () => hasWindow = isOpened;
        await model.UpdateAsync();
        Assert.Equal((1, isOpened, wasMinimized), (ends, backend.CameBackWithWindow, backend.CameBackMinimized));
    }

    [Theory]
    [InlineData(false, false, "It is by the clock, as before.")]
    [InlineData(true, false, "It is in the taskbar, as before.")]
    [InlineData(false, true, "It is in the taskbar, as before.")]
    public async Task What_is_told_after_an_update_says_where_OmniGraft_is(bool minimized, bool noIcon, string expected)
    {
        var model = await Start(s => (s.Installing, s.HideTrayIcon) = (MainModel.VersionNumber, noIcon));
        List<string> texts = [];
        model.Alert += (_, text) => texts.Add(text);
        model.SayIfUpdateFailed(noWindow: true, minimized);
        Assert.Equal([expected], texts);
    }

    [Fact]
    public void The_new_version_starts_as_the_old_one_was()
    {
        Assert.Null(Options.AfterUpdate(withWindow: true, minimized: false));
        Assert.True(Options.Parse(Options.AfterUpdate(false, true) ?? []) is { Minimized: true, NoWindow: true, Background: true });
        Assert.True(Options.Parse(Options.AfterUpdate(false, false) ?? []) is { Minimized: false, NoWindow: true, Background: true });
    }

    [Fact]
    public async Task A_version_that_fails_is_tried_once_and_told_once_and_the_next_one_is_tried()
    {
        backend.InstallProblem = new GraftException("The disk is full.");
        var model = await Start();
        await Pass(model, 200);
        Assert.Equal((0, "", "9.0.0"), (ends, model.Settings.Installing, model.Settings.QuietTried));
        Assert.Equal(["OmniGraft 9.0.0 couldn’t be installed by itself"], told);
        Assert.Contains("The disk is full.", model.UpdateStatus);
        // By hand it can still be done.
        Assert.True(model.OffersInstall);

        (backend.InstallProblem, backend.NewVersion) = (null, "9.1.0");
        time = time.AddHours(13);
        await model.CheckForUpdateAsync();
        await Pass(model, 1);
        Assert.Equal((1, "9.1.0"), (ends, model.Settings.QuietTried));
    }

    [Fact]
    public async Task When_the_updater_fails_the_next_start_says_so_and_does_not_try_again()
    {
        var model = await Start(s => (s.Installing, s.QuietTried) = ("9.0.0", "9.0.0"));
        told.Clear();
        model.SayIfUpdateFailed(noWindow: true);
        Assert.Equal(["OmniGraft 9.0.0 couldn’t be installed by itself"], told);
        Assert.True(model.UpdateFailed);
        await Pass(model, 200);
        Assert.Equal(0, ends);
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(false, "OmniGraft was updated to ")]
    public async Task One_that_worked_is_told_only_to_somebody_who_asked_for_it(bool byItself, string? expected)
    {
        var model = await Start(s => (s.Installing, s.QuietTried) = (MainModel.VersionNumber, byItself ? MainModel.VersionNumber : ""));
        told.Clear();
        model.SayIfUpdateFailed(noWindow: true);
        Assert.Equal(expected is null ? [] : [expected + MainModel.VersionNumber], told);
        Assert.Equal("", model.Settings.Installing);
    }

    [Fact]
    public async Task A_command_that_begins_at_the_last_moment_is_no_failure_and_it_is_tried_later()
    {
        var model = await Start();
        backend.InstallProblem = new StillRunsException("omnigraft");
        await Pass(model, 10);
        Assert.Equal((0, "", ""), (ends, model.Settings.Installing, model.Settings.QuietTried));
        Assert.Empty(told);
        backend.InstallProblem = null;
        await Pass(model, 5);
        Assert.Equal(0, ends);
        await Pass(model, 10);
        Assert.Equal(1, ends);
    }

    [Fact]
    public async Task Without_an_answer_from_GitHub_nothing_is_installed()
    {
        var model = await Start();
        backend.CheckAnswer = new();
        backend.CheckAnswer.SetException(new NoConnectionException("GitHub couldn't be reached."));
        await Pass(model, 30);
        Assert.Equal((0, true), (ends, model.UpdateIsReady));
        Assert.Empty(told);
        backend.CheckAnswer = null;
        await Pass(model, 15);
        Assert.Equal(1, ends);
    }

    [Fact]
    public async Task A_successor_is_downloaded_and_installed_in_its_place()
    {
        var model = await Start();
        backend.NewVersion = "9.0.1";
        await Pass(model, 30);
        Assert.Equal((1, "9.0.1"), (ends, model.Settings.QuietTried));
        Assert.Empty(told);
    }

    /// Nobody can ask then whether the version was withdrawn.
    [Fact]
    public async Task Offline_it_asks_nothing_and_goes_on_once_online()
    {
        var model = await Start();
        model.StaysOffline = true;
        var checks = backend.UpdateChecks;
        await Pass(model, 20);
        Assert.Equal((0, checks), (ends, backend.UpdateChecks));
        model.StaysOffline = false;
        // It then also reads the usage again. An installation that meets that is tried again 15 minutes later.
        for (var i = 0; ends == 0 && i < 500; i++) { await Pass(model, 1); await Task.Delay(10); }
        Assert.Equal(1, ends);
    }

    [Fact]
    public async Task A_successor_whose_download_was_stopped_goes_on_once_online()
    {
        var model = await Start();
        await Pass(model, 5);
        (backend.NewVersion, backend.DownloadEnds, backend.IgnoresCancel) = ("9.1.0", new(), true);
        var work = model.InstallQuietlyAsync();
        for (var i = 0; !model.CanCancelDownload; i++) { Assert.True(i < 1000); await Task.Delay(5); }
        // Off again before the download has ended.
        model.StaysOffline = true;
        model.StaysOffline = false;
        var held = backend.DownloadEnds;
        backend.DownloadEnds = null;
        held.SetResult();
        await work.WaitAsync(TimeSpan.FromSeconds(20));
        for (var i = 0; !model.UpdateIsReady && i < 300; i++) await Task.Delay(10);
        Assert.Equal((true, 3, 0), (model.UpdateIsReady, backend.Downloads, ends));
    }

    [Fact]
    public async Task Somebody_whose_update_cannot_be_installed_for_a_day_hears_of_it()
    {
        backend.InUse = () => true;
        var model = await Start();
        model.RemindOfUpdate();
        Assert.Empty(told);
        time = time.AddDays(1);
        model.RemindOfUpdate();
        model.RemindOfUpdate();
        Assert.Equal(["OmniGraft 9.0.0 is ready"], told);
    }

    [Theory]
    [InlineData("window", "is ready, but waits while its window is open. Restart now, or close or minimize the window for 5 minutes.", "waits until its window is closed, minimized or long out of sight")]
    [InlineData("window that quits", "is ready, but waits while its window is open. Restart now, or minimize the window for 5 minutes.", "waits until its window is minimized or long out of sight")]
    [InlineData("windows", "is ready, but waits while several of its windows are open. Restart now, or close them for 5 minutes.", "waits until its windows are closed")]
    [InlineData("windows that quit", "is ready, but waits while several of its windows are open. Restart now, or minimize this one and close the others for 5 minutes.", "waits until its windows are closed")]
    [InlineData("windows without the main one", "is ready, but waits while a page or dialog of it is open in a window. Restart now, or close that window for 5 minutes.", "waits until its windows are closed")]
    [InlineData("kept awake", "is ready, but waits while the PC is kept awake. Restart now, or end that.", "waits while the PC is kept awake")]
    [InlineData("web page", "is ready, but waits while Kimi’s web page is on. Restart now, or stop that page in the menu of its account.", "waits while Kimi’s web page is on")]
    public async Task While_it_waits_it_says_what_for_and_what_ends_that(string what, string text, string hint)
    {
        if (what == "web page") { backend.KimiGrok = true; backend.NewerOnes.Add((Provider.Kimi, "moon")); }
        var model = await Start(s => s.QuitOnClose = what.EndsWith("quits") || what.EndsWith("quit"));
        Assert.Equal(("OmniGraft 9.0.0 is ready. Restart to install it.", "OmniGraft 9.0.0 is waiting to be installed"), (model.UpdateStatus, model.UpdateHint));
        List<string?> changed = [];
        model.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        hasWindow = what.StartsWith("window");
        model.ShowsWindow = () => hasWindow && !what.EndsWith("without the main one");
        model.HasDialog = () => what.StartsWith("windows");
        if (what == "kept awake") model.Awake.Choice = 2;
        if (what == "web page") await model.OpenPageAsync(TokensWindowTests.RowOf(model, Provider.Kimi, "moon"));
        else await Pass(model, 1);
        Assert.Equal(("OmniGraft 9.0.0 " + text, "OmniGraft 9.0.0 " + hint), (model.UpdateStatus, model.UpdateHint));
        Assert.Contains(nameof(MainModel.UpdateStatus), changed);
        Assert.Contains(nameof(MainModel.UpdateHint), changed);
        // Without the choice nothing waits by itself, and nothing is promised.
        model.InstallsUpdates = false;
        Assert.Equal(("OmniGraft 9.0.0 is ready. Restart to install it.", "OmniGraft 9.0.0 is waiting to be installed"), (model.UpdateStatus, model.UpdateHint));
        Assert.Equal(0, ends);
    }

    [Fact]
    public async Task Only_work_that_lasts_is_named_as_the_reason_and_with_a_window_both_are()
    {
        var model = await Start();
        model.AllRows.First().Busy = true;
        await Pass(model, 1);
        Assert.Equal("OmniGraft 9.0.0 is waiting to be installed", model.UpdateHint);
        await Pass(model, 1);
        Assert.Equal("OmniGraft 9.0.0 waits for something that a restart would cut off", model.UpdateHint);
        hasWindow = true;
        model.ShowsWindow = () => true;
        await Pass(model, 1);
        Assert.EndsWith("minimize the window for 5 minutes. It also waits for something that a restart would cut off, such as a sign-in or a dictation.", model.UpdateStatus);
        model.AllRows.First().Busy = false;
        await Pass(model, 1);
        Assert.EndsWith("minimize the window for 5 minutes.", model.UpdateStatus);
        model.Awake.Choice = 2;
        await Pass(model, 1);
        Assert.EndsWith("minimize the window for 5 minutes. It also waits while the PC is kept awake.", model.UpdateStatus);
    }

    [Fact]
    public async Task With_a_window_open_the_web_page_is_named_too_until_it_is_stopped()
    {
        backend.KimiGrok = true;
        backend.NewerOnes.Add((Provider.Kimi, "moon"));
        var model = await Start();
        hasWindow = true;
        model.ShowsWindow = () => true;
        var row = TokensWindowTests.RowOf(model, Provider.Kimi, "moon");
        await model.OpenPageAsync(row);
        await Pass(model, 3);
        Assert.EndsWith("minimize the window for 5 minutes. It also waits while Kimi’s web page is on.", model.UpdateStatus);
        await model.StopPageAsync(row);
        Assert.EndsWith("minimize the window for 5 minutes.", model.UpdateStatus);
    }

    [Fact]
    public async Task A_terminal_that_was_in_the_way_is_named_until_a_try_without_it()
    {
        backend.InUse = () => true;
        var model = await Start();
        await Pass(model, 6);
        Assert.Equal("OmniGraft 9.0.0 waits for a terminal or session that uses it", model.UpdateHint);
        Assert.Contains("waits for a terminal or session that uses OmniGraft. Restart now, or close that.", model.UpdateStatus);
        model.ShowsWindow = () => true;
        model.LookWhyItWaits();
        Assert.EndsWith("minimize the window for 5 minutes. At the last try, a terminal or session that uses OmniGraft was in the way too.", model.UpdateStatus);
        model.ShowsWindow = () => false;
        backend.InUse = () => false;
        await Pass(model, 15);
        Assert.Equal(1, ends);
    }

    /// Whoever left a window behind others sees neither the text in it nor why nothing happens.
    [Fact]
    public async Task After_a_day_the_notification_says_that_an_open_window_holds_it_back()
    {
        var model = await Start();
        List<string> texts = [];
        model.Alert += (_, text) => texts.Add(text);
        hasWindow = true;
        model.ShowsWindow = () => true;
        await Pass(model, 1);
        time = time.AddDays(1);
        model.RemindOfUpdate();
        Assert.Equal(["It waits while its window is open. Restart OmniGraft, or close or minimize the window for 5 minutes. Your accounts stay open."], texts);
        Assert.Equal(["OmniGraft 9.0.0 is ready"], told);
    }

    [Theory]
    [InlineData("tried before")]
    [InlineData("offline")]
    [InlineData("portable")]
    public async Task Nothing_is_promised_when_it_would_not_install_by_itself(string what)
    {
        var model = await Start(s => { if (what == "tried before") s.QuietTried = "9.0.0"; });
        if (what == "offline") model.StaysOffline = true;
        if (what == "portable") backend.FromSetup = false;
        hasWindow = true;
        model.ShowsWindow = () => true;
        await Pass(model, 2);
        Assert.Equal(("OmniGraft 9.0.0 is ready. Restart to install it.", "OmniGraft 9.0.0 is waiting to be installed"), (model.UpdateStatus, model.UpdateHint));
    }

    [Fact]
    public async Task Turning_checks_or_downloads_off_turns_it_off_without_forgetting_the_choice()
    {
        var model = await Start();
        Assert.True(model.InstallsUpdates && model.CanInstallByItself);
        model.DownloadsUpdates = false;
        Assert.False(model.InstallsUpdates || model.CanInstallByItself);
        model.DownloadsUpdates = true;
        Assert.True(model.InstallsUpdates);
        Assert.False(new Settings().InstallUpdates);
    }

    [Fact]
    public async Task What_a_notification_left_out_is_waited_for_at_most_a_day_and_news_of_the_update_not_at_all()
    {
        var model = await Start();
        model.Withhold("OmniGraft 9.0.0 is ready", "Restart OmniGraft to install it.");
        await Pass(model, 1);
        model.Withhold("Claude has finished", "Send the report");
        await Pass(model, 24 * 60 - 1);
        Assert.Equal(0, ends);
        await Pass(model, 20);
        Assert.Equal(1, ends);
    }

    [Fact]
    public async Task NewsThatKeepsComingDoesNotKeepItFromInstalling()
    {
        var model = await Start();
        for (var i = 0; i < 40; i++)
        {
            model.Withhold("Claude has finished", $"Report {i}");
            await Pass(model, 30);
        }
        Assert.Equal(0, ends);
        for (var i = 40; i < 52; i++)
        {
            model.Withhold("Claude has finished", $"Report {i}");
            await Pass(model, 30);
        }
        Assert.Equal(1, ends);
    }

    [Fact]
    public async Task NewsFromBeforeTheWindowWasOpenIsNotWaitedFor()
    {
        var model = await Start();
        model.Withhold("Claude has finished", "Send the report");
        await Pass(model, 10);
        Assert.Equal(0, ends);
        hasWindow = true;
        model.WasUsed();
        await Pass(model, 2);
        hasWindow = false;
        await Pass(model, 20);
        Assert.Equal(1, ends);
    }

    [Fact]
    public async Task News_of_the_update_itself_does_not_keep_it_from_installing()
    {
        var model = await Start();
        model.Withhold("OmniGraft 9.0.0 is ready", "Restart OmniGraft to install it.");
        await Pass(model, 6);
        Assert.Equal(1, ends);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_window_whose_agent_finished_keeps_its_mark_over_an_update(bool byItself)
    {
        backend.Windows["a"] = 7;
        var model = await Start(s => (s.MarkAgents, s.InstallUpdates) = (true, byItself));
        var home = model.AllRows.First().Account;
        foreach (var state in new[] { AgentState.Working, AgentState.Idle })
        {
            backend.Sessions = _ => [new(home, "a", state, null)];
            await model.AgentAlerts.LookAsync();
        }
        Assert.Equal(7, Assert.Single(backend.Marks).Key);
        if (byItself) await Pass(model, 6); else await model.UpdateAsync();
        Assert.Equal(1, ends);
        model.AgentAlerts.Close();
        Assert.Empty(backend.Marks);

        // The next start looks before the accounts are there, too.
        var next = new MainModel(backend, () => time);
        await next.AgentAlerts.LookAsync();
        await next.LoadAsync();
        next.SayIfUpdateFailed(noWindow: true);
        await next.AgentAlerts.LookAsync();
        Assert.Equal(7, Assert.Single(backend.Marks).Key);
        Assert.Empty(next.Settings.Finished);
    }

    [Fact]
    public async Task When_nothing_is_installed_after_all_no_note_of_finished_agents_stays()
    {
        backend.Windows["a"] = 7;
        var model = await Start(s => s.MarkAgents = true);
        var home = model.AllRows.First().Account;
        foreach (var state in new[] { AgentState.Working, AgentState.Idle })
        {
            backend.Sessions = _ => [new(home, "a", state, null)];
            await model.AgentAlerts.LookAsync();
        }
        IReadOnlyList<string>? noted = null;
        backend.Preparing = () => noted = model.Settings.Finished;
        backend.InstallProblem = new StillRunsException("omnigraft");
        await Pass(model, 10);
        Assert.Single(noted!);
        Assert.Empty(model.Settings.Finished);
        Assert.Equal(7, Assert.Single(backend.Marks).Key);
    }

    [Fact]
    public async Task A_day_of_waiting_goes_on_over_a_restart()
    {
        backend.InUse = () => true;
        await Start();
        time = time.AddHours(20);
        var next = await Start();
        Assert.Empty(told);
        time = time.AddHours(4);
        next.RemindOfUpdate();
        next.RemindOfUpdate();
        Assert.Equal(["OmniGraft 9.0.0 is ready"], told);
    }
}
