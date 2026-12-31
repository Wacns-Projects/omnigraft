using System.IO;
using System.Text.Json.Nodes;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;
using Settings = OmniGraft.App.Settings;

namespace OmniGraft.AppTests;

/// <summary>What the app does while OmniGraft stays offline, and which proxy it uses.</summary>
public sealed class OfflineTests
{
    public OfflineTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());
    private static readonly System.Reflection.Assembly Its = typeof(MainModel).Assembly;

    /// Whoever adds a connection has to come through Internet, and whoever starts a program has to say here for whom. The same for the core is in InternetPlacesTests.
    [Fact]
    public void The_app_connects_only_through_the_one_place()
    {
        Assert.Empty(Connections.OfItself(Its));
        var (all, stoppable) = Connections.Clients(Its);
        Assert.Equal(["SpeechModels.DownloadAsync", "UpdateDownloads.CreateHttpClient"], all);
        Assert.Equal(all, stoppable);
    }

    /// Each opens what the person just chose: a link, a folder, a file of a conversation, a page of Windows or the browser, a terminal, an editor, an update of a command, the demo, or OmniGraft again.
    [Fact]
    public void Every_program_that_the_app_starts_is_known() =>
        Assert.Equal("AppLinkStart.OpenTerminal, DemoProcess.Start, LiveBackend.AskForLinks, LiveBackend.EditTool, LiveBackend.InstallCommandAsync, LiveBackend.MarkInExplorer, LiveBackend.OpenInEditor, LiveBackend.OpenMade, LiveBackend.Select, LiveBackend.ShowDefaultApps, LiveBackend.ShowHealthPlace, LiveBackend.ShowLeftFolder, LiveBackend.ShowSecretFile, LiveBackend.ShowStartupApps, LiveBackend.ShowStatusLineFile, LiveBackend.ShowTool, LiveBackend.UpdateCommandAsync, News.OpenPage, Program.StartAgain, TerminalOpener.ctor, WithWinget.InstallAsync",
            string.Join(", ", Connections.Starts(Its)));

    private static async Task<(FakeBackend Backend, MainModel Model, Clock Clock)> Loaded(Action<Settings>? change = null, FakeBackend? made = null)
    {
        var (backend, clock) = (made ?? new() { NewVersion = "9.0.0" }, new Clock());
        change?.Invoke(backend.LoadSettings());
        var model = new MainModel(backend, () => clock.Now);
        await model.LoadAsync();
        return (backend, model, clock);
    }

    [Fact]
    public async Task Offline_nothing_is_read_and_nothing_counts_as_failed()
    {
        var (backend, model, clock) = await Loaded(s => s.Offline = true);
        for (var i = 0; i < 3; i++)
        {
            await model.WindowShownAsync();
            await model.RefreshAsync();
            await model.Faults.LookAsync();
            await model.CheckForUpdateAsync();
            clock.Now += TimeSpan.FromHours(13);
        }
        Assert.Equal((0, 0, 0, 0, 0), (backend.Reads.Count, backend.UpdateChecks, backend.Looks, backend.Downloads, backend.FaultReads.Count));
        Assert.DoesNotContain(model.Rows, r => r.UsageFailed);
        Assert.DoesNotContain(backend.Logged, l => l.Error is not null);
        Assert.Contains(model.Rows, r => r.UsageNote == "Usage isn’t read while OmniGraft is offline.");
        Assert.StartsWith("Offline.", model.RefreshState);
        await model.RefreshAsync(asked: true);
        Assert.StartsWith("Nothing was read. ", model.RefreshState);
        Assert.Contains("under Windows and updates", model.RefreshState);
        Assert.EndsWith("Offline, so no updates are looked for.", model.UpdateStatus);
        Assert.StartsWith("Paused now. ", model.OfflineNote);
    }

    [Fact]
    public async Task Asked_for_it_says_why_and_reads_nothing()
    {
        var (backend, model, _) = await Loaded(s => s.Offline = true);
        await model.RefreshAsync();
        var row = model.Rows.Single(r => r.SignIn?.SignedIn == true);
        Assert.False(await model.RefreshOneAsync(row));
        Assert.StartsWith("Nothing was read. ", row.Asked);
        await model.CheckForUpdateAsync(asked: true);
        Assert.StartsWith("Updates weren’t looked for. ", model.UpdateStatus);
        Assert.Equal((0, 0), (backend.Reads.Count, backend.UpdateChecks));
    }

    [Fact]
    public async Task Online_again_it_reads_at_once()
    {
        var (backend, model, _) = await Loaded(s => s.Offline = true);
        await model.WindowShownAsync();
        await model.CheckForUpdateAsync(asked: true);
        model.StaysOffline = false;
        for (var i = 0; backend.Reads.Count == 0 && i < 200; i++) await Task.Delay(10);
        Assert.NotEmpty(backend.Reads);
        Assert.Equal("", model.OfflineNote);
        Assert.DoesNotContain("weren’t looked for", model.UpdateStatus);
        Assert.DoesNotContain(model.Rows, r => r.UsageNote.Contains("offline"));
        // The list isn't on screen, and only that asks for faults.
        await Task.Delay(50);
        Assert.Empty(backend.FaultReads);
        // Turning it on and off again asks nobody a second time within a minute.
        var reads = backend.Reads.Count;
        for (var i = 0; i < 3; i++) { model.StaysOffline = true; model.StaysOffline = false; await Task.Delay(50); }
        Assert.Equal(reads, backend.Reads.Count);
    }

    /// The settings could be read again after the start, which nobody tells the window.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task What_is_learned_late_is_shown_and_read_at_once(bool isChosen)
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            var file = Path.Combine(folder, "settings.json");
            File.WriteAllText(file, $$"""{ "Offline": {{(isChosen ? "true" : "false")}}, "RefreshEvery": 60 }""");
            var backend = new FakeBackend { SettingsIn = folder };
            var clock = new Clock();
            MainModel model;
            using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                model = new(backend, () => clock.Now);
                await model.LoadAsync();
                await model.RefreshAsync();
                Assert.True(model.StaysOffline && model.IsOffline);
            }
            Assert.Empty(backend.Reads);
            var (all, saves) = (0, backend.SettingsSaves);
            model.PropertyChanged += (_, e) => { if (e.PropertyName == "") Interlocked.Increment(ref all); };
            // As a connection asks, on a thread of its own.
            Assert.Equal(isChosen, await Task.Run(() => model.Settings.Internet.Refusal is not null));
            for (var i = 0; (all == 0 || !isChosen && backend.Reads.Count == 0) && i < 300; i++) await Task.Delay(10);
            Assert.NotEqual(0, all);
            Assert.Equal(isChosen, model.StaysOffline);
            if (isChosen) { Assert.Equal(saves, backend.SettingsSaves); Assert.Empty(backend.Reads); Assert.Contains("set to stay offline", model.OfflineNote); return; }
            Assert.NotEmpty(backend.Reads);
            Assert.Equal("", model.OfflineNote);
            var reads = backend.Reads.Count;
            await model.WindowShownAsync();
            Assert.Equal(reads, backend.Reads.Count);
        }
        finally { Directory.Delete(folder, true); }
    }

    /// Turned on while a reading is under way, which then finds it out by itself.
    [Fact]
    public async Task A_reading_that_is_stopped_by_it_has_not_failed()
    {
        var (backend, model, _) = await Loaded();
        backend.UsageProblem = new OfflineException("OmniGraft stays offline.");
        await model.RefreshAsync();
        Assert.NotEmpty(backend.Reads);
        Assert.DoesNotContain(model.Rows, r => r.UsageFailed);
        Assert.DoesNotContain(backend.Logged, l => l.Error is not null);
    }

    [Fact]
    public async Task A_proxy_that_can_not_be_used_is_never_gone_past()
    {
        var (backend, model, _) = await Loaded(s => s.ProxyUse = ProxyUse.Own);
        await model.RefreshAsync();
        Assert.Empty(backend.Reads);
        Assert.False(model.StaysOffline);
        Assert.Equal(("Set up…", "It has no address yet, so nothing is read from the internet."), (model.ProxyButton, model.ProxyNote));
        model.SaveProxy(OwnProxy.Read("proxy.example.com:8080").Its!, "a.example  *.b.example", "sam", "hunter");
        Assert.Equal(("Change…", "http://proxy.example.com:8080, with a name and a password, except for 2 sites"), (model.ProxyButton, model.ProxyNote));
        Assert.Null(model.Settings.Internet.Refusal);
        Assert.DoesNotContain("hunter", System.Text.Json.JsonSerializer.Serialize(model.Settings));
        // The same again keeps the password.
        var hidden = model.Settings.ProxyPassword;
        model.SaveProxy(OwnProxy.Read("proxy.example.com:8080").Its!, "", "sam", null);
        Assert.Equal((hidden, ""), (model.Settings.ProxyPassword, model.Settings.ProxyExcept));
        Assert.Null(model.Settings.Internet.Refusal);
    }

    /// The proxy is fine then, and isn't blamed.
    [Fact]
    public async Task Offline_by_choice_a_press_on_test_says_nothing_about_the_proxy()
    {
        var (_, model, _) = await Loaded(s => (s.ProxyUse, s.ProxyAddress, s.Offline) = (ProxyUse.Own, "http://proxy.example.com:8080", true));
        Assert.False(await model.TestConnectionAsync());
        Assert.Equal("", model.ConnectionState);
        Assert.Equal("http://proxy.example.com:8080", model.ProxyNote);
    }

    /// Both stand beside the button that corrects it.
    [Theory]
    [InlineData("password")]
    [InlineData("exceptions")]
    [InlineData("address")]
    public async Task What_is_wrong_with_the_proxy_sends_nobody_to_the_page_they_are_on(string wrong)
    {
        var (backend, model, _) = await Loaded(s => (s.ProxyUse, s.ProxyAddress, s.ProxyExcept, s.ProxyUser, s.ProxyPassword) =
            (ProxyUse.Own, wrong == "address" ? "" : "http://proxy.example.com:8080", wrong == "exceptions" ? "http://a/b c" : "", "sam", wrong == "password" ? "-" : ""));
        Assert.NotNull(model.Settings.Internet.Refusal);
        // As the real test answers.
        backend.Testing = () => Task.FromResult(new HealthFinding(HealthLevel.NeedsYou, "Your own proxy can't be used", $"Nothing was asked. {model.Settings.Internet.Refusal}"));
        await model.TestConnectionAsync();
        Assert.StartsWith("Your own proxy can’t be used. Nothing was asked.", model.ConnectionState);
        foreach (var text in new[] { model.ProxyNote, model.ConnectionState })
        {
            Assert.DoesNotContain("Windows and updates", text);
            Assert.DoesNotContain("settings of OmniGraft", text);
            Assert.Contains(wrong, text);
            if (wrong != "address") Assert.Contains("Choose Change", text);
        }
    }

    [Fact]
    public async Task The_speech_model_is_not_downloaded_while_offline()
    {
        var (_, model, _) = await Loaded(s => s.Offline = true);
        await model.Dictation.ChangeModelAsync();
        Assert.False(model.Dictation.IsDownloading);
        Assert.StartsWith("It can’t be downloaded now. ", model.Dictation.ModelState);
    }

    [Fact]
    public async Task A_download_of_an_update_stops_when_it_is_turned_on()
    {
        var (backend, model, _) = await Loaded(made: new() { NewVersion = "9.0.0", DownloadEnds = new() });
        var work = model.CheckForUpdateAsync();
        for (var i = 0; !model.CanCancelDownload; i++) { Assert.True(i < 1000); await Task.Delay(5); }
        model.StaysOffline = true;
        await work.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal((false, false, 1), (model.IsDownloading, model.UpdateIsReady, backend.Downloads));
    }

    /// It was no choice of the person against this version.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_download_that_the_switch_stopped_says_why_and_goes_on_once_online(bool byItself)
    {
        var (backend, model, _) = await Loaded(s => s.DownloadUpdates = byItself, new() { NewVersion = "9.0.0", DownloadEnds = new() });
        List<string> told = [];
        var ends = 0;
        model.Alert += (title, _) => { if (title.StartsWith("OmniGraft", StringComparison.Ordinal)) told.Add(title); };
        model.ReadyToUpdate += () => ends++;
        if (!byItself) { await model.CheckForUpdateAsync(asked: true); }
        var work = byItself ? model.CheckForUpdateAsync() : model.UpdateAsync();
        for (var i = 0; !model.CanCancelDownload; i++) { Assert.True(i < 1000); await Task.Delay(5); }
        model.StaysOffline = true;
        await work.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.DoesNotContain("cancelled", model.UpdateStatus);
        Assert.Contains("set to stay offline", model.UpdateStatus);
        Assert.Equal((false, 1, 0), (model.UpdateIsReady, backend.Downloads, told.Count));
        backend.DownloadEnds = null;
        model.StaysOffline = false;
        for (var i = 0; !model.UpdateIsReady && i < 300; i++) await Task.Delay(10);
        for (var i = 0; !model.CanUpdate && i < 300; i++) await Task.Delay(10);
        Assert.Equal((true, 2), (model.UpdateIsReady, backend.Downloads));
        Assert.Equal("OmniGraft 9.0.0 is ready. Restart to install it.", model.UpdateStatus);
        // Whoever wanted to install it some time ago may be at work by now.
        Assert.Equal((0, false), (ends, backend.Installing));
        Assert.Equal(["OmniGraft 9.0.0 is ready"], told);
    }

    /// What was chosen while it waited counts.
    [Theory]
    [InlineData("only when I ask", 0)]
    [InlineData("no downloads", 0)]
    [InlineData("skipped", 0)]
    [InlineData("only when I ask, chosen during the download", 0)]
    [InlineData("only when I ask, chosen while it stops", 0)]
    [InlineData("no downloads, chosen during the download", 0)]
    [InlineData("only when I ask, and it was asked for", 1)]
    [InlineData("as before, after a check that was asked for", 1)]
    public async Task A_download_that_waits_goes_on_only_if_it_is_still_wanted(string what, int more)
    {
        var (installs, before) = (what.EndsWith("it was asked for", StringComparison.Ordinal), what.StartsWith("as before", StringComparison.Ordinal));
        var (backend, model, _) = await Loaded(s => (s.DownloadUpdates, s.CheckForUpdates) = (!installs, !before), new() { NewVersion = "9.0.0", DownloadEnds = new() });
        if (installs) await model.CheckForUpdateAsync(asked: true);
        List<string> told = [];
        model.Alert += (title, _) => { if (title.StartsWith("OmniGraft", StringComparison.Ordinal)) told.Add(title); };
        var work = installs ? model.UpdateAsync() : model.CheckForUpdateAsync(asked: before);
        for (var i = 0; !model.CanCancelDownload; i++) { Assert.True(i < 1000); await Task.Delay(5); }
        void Choose()
        {
            if (what.StartsWith("only", StringComparison.Ordinal)) model.LooksForUpdates = Settings.OnlyWhenAsked;
            if (what.StartsWith("no downloads", StringComparison.Ordinal)) model.DownloadsUpdates = false;
        }
        if (what.EndsWith("during the download", StringComparison.Ordinal)) Choose();
        model.StaysOffline = true;
        if (what.EndsWith("while it stops", StringComparison.Ordinal)) Choose();
        await work.WaitAsync(TimeSpan.FromSeconds(20));
        if (!what.Contains("chosen")) Choose();
        // It would have to be downloaded, which can't be done now.
        Assert.Empty(told);
        if (what == "skipped") model.SkipUpdate();
        var (checks, downloads) = (backend.UpdateChecks, backend.Downloads);
        backend.DownloadEnds = null;
        model.StaysOffline = false;
        for (var i = 0; i < 40 && !model.UpdateIsReady; i++) await Task.Delay(10);
        Assert.Equal((more, more), (backend.UpdateChecks - checks, backend.Downloads - downloads));
        Assert.DoesNotContain("waits", model.UpdateStatus);
    }

    /// With downloads off nothing else would bring it.
    [Fact]
    public async Task ADownloadThatWasAskedForGoesOnAlsoAfterASecondPause()
    {
        var (backend, model, _) = await Loaded(s => s.DownloadUpdates = false, new() { NewVersion = "9.0.0", DownloadEnds = new() });
        await model.CheckForUpdateAsync(asked: true);
        var work = model.UpdateAsync();
        for (var pause = 1; pause <= 2; pause++)
        {
            for (var i = 0; !model.CanCancelDownload || backend.Downloads < pause; i++) { Assert.True(i < 1000); await Task.Delay(5); }
            model.StaysOffline = true;
            for (var i = 0; !model.CanUpdate; i++) { Assert.True(i < 1000); await Task.Delay(5); }
            Assert.Contains("waits", model.UpdateStatus);
            if (pause == 2) backend.DownloadEnds = null;
            model.StaysOffline = false;
        }
        await work.WaitAsync(TimeSpan.FromSeconds(20));
        for (var i = 0; !model.UpdateIsReady && i < 300; i++) await Task.Delay(10);
        Assert.Equal((true, 3), (model.UpdateIsReady, backend.Downloads));
    }

    /// Otherwise the next one would be up to a week away after a restart.
    [Fact]
    public async Task ADownloadThatWaitsIsLookedForAgainAfterARestart()
    {
        var (backend, model, _) = await Loaded(s => s.UpdatesEvery = 7, new() { NewVersion = "9.0.0", DownloadEnds = new() });
        var work = model.CheckForUpdateAsync();
        for (var i = 0; !model.CanCancelDownload; i++) { Assert.True(i < 1000); await Task.Delay(5); }
        Assert.NotNull(model.Settings.UpdatesChecked);
        var saves = backend.SettingsSaves;
        model.StaysOffline = true;
        await work.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Null(model.Settings.UpdatesChecked);
        Assert.True(backend.SettingsSaves > saves);
        Assert.Equal("9.0.0", model.Settings.FoundVersion);
    }

    [Fact]
    public async Task On_and_off_again_before_the_download_has_stopped_it_still_goes_on()
    {
        var (backend, model, _) = await Loaded(made: new() { NewVersion = "9.0.0", DownloadEnds = new(), IgnoresCancel = true });
        var work = model.CheckForUpdateAsync();
        for (var i = 0; !model.CanCancelDownload; i++) { Assert.True(i < 1000); await Task.Delay(5); }
        (model.StaysOffline, var ends) = (true, backend.DownloadEnds!);
        model.StaysOffline = false;
        backend.DownloadEnds = null;
        ends.SetResult();
        await work.WaitAsync(TimeSpan.FromSeconds(20));
        for (var i = 0; !model.UpdateIsReady && i < 300; i++) await Task.Delay(10);
        Assert.Equal((true, 2), (model.UpdateIsReady, backend.Downloads));
    }

    /// The one from before may take many seconds, and says nothing about the proxy that is chosen now.
    [Fact]
    public async Task After_a_change_the_connection_can_be_tested_again_at_once()
    {
        var (backend, model, _) = await Loaded();
        TaskCompletionSource<HealthFinding> first = new(), second = new();
        var began = false;
        backend.Testing = () => { began = true; return first.Task; };
        var old = model.TestConnectionAsync();
        // It asks on another thread, and would get the second answer if that came late.
        for (var i = 0; !Volatile.Read(ref began) && i < 1000; i++) await Task.Delay(10);
        model.ProxyUse = ProxyUse.None;
        Assert.Equal((false, ""), (model.IsTesting, model.ConnectionState));
        var asked = 0;
        backend.Testing = () => { asked++; return second.Task; };
        var test = model.TestConnectionAsync();
        for (var i = 0; asked == 0 && i < 300; i++) await Task.Delay(10);
        Assert.Equal((1, "Testing…", true), (asked, model.ConnectionState, model.IsTesting));
        first.SetResult(new(HealthLevel.Fine, "Old", ""));
        await old;
        Assert.Equal(("Testing…", true), (model.ConnectionState, model.IsTesting));
        second.SetResult(new(HealthLevel.Fine, "New", "a.example answered."));
        await test;
        Assert.Equal(("New. a.example answered.", false), (model.ConnectionState, model.IsTesting));
    }

    [Fact]
    public async Task The_test_says_what_it_found_beside_its_button()
    {
        var (backend, model, _) = await Loaded();
        Assert.Equal("Asks status.claude.com, status.openai.com and github.com, without a sign-in", model.TestNote);
        await model.TestConnectionAsync();
        Assert.Equal(("\uE73E", "The internet connection works. a.example answered.", false), (model.ConnectionSign, model.ConnectionState, model.IsTesting));
        backend.Testing = () => throw new GraftException("It broke.");
        await model.TestConnectionAsync();
        Assert.Equal("\uE7BA", model.ConnectionSign);
        // An answer about a proxy that isn't chosen any more says nothing.
        var answer = new TaskCompletionSource<HealthFinding>();
        backend.Testing = () => answer.Task;
        var test = model.TestConnectionAsync();
        Assert.Equal("Testing…", model.ConnectionState);
        model.ProxyUse = ProxyUse.None;
        answer.SetResult(new(HealthLevel.Fine, "The internet connection works", ""));
        await test;
        Assert.Equal(("", false), (model.ConnectionState, model.IsTesting));
        model.StaysOffline = true;
        Assert.False(model.CanTest);
        backend.Testing = () => throw new InvalidOperationException("Asked while offline.");
        await model.TestConnectionAsync();
        Assert.Equal("", model.ConnectionState);
    }

    [Fact]
    public void What_was_chosen_is_not_known_while_the_file_is_held_and_counts_as_soon_as_it_is()
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            var file = Path.Combine(folder, "settings.json");
            File.WriteAllText(file, """{ "ProxyUse": "Own", "ProxyAddress": "http://proxy.example.com:8080", "Zoom": 125 }""");
            Settings settings;
            using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                settings = Settings.Load(folder);
                Assert.Equal((true, true), (settings.Offline, settings.Internet.IsUnknown));
                Assert.NotNull(settings.Internet.Refusal);
            }
            Assert.Equal((false, false, ProxyUse.Own, "http://proxy.example.com:8080"), (settings.Offline, settings.Internet.IsUnknown, settings.ProxyUse, settings.ProxyAddress));
            settings.Save(folder);
            var saved = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
            Assert.Equal(("Own", "http://proxy.example.com:8080", 125), ((string?)saved["ProxyUse"], (string?)saved["ProxyAddress"], (int?)saved["Zoom"]));
            Assert.NotEqual(true, (bool?)saved["Offline"]);

            // Nobody can know it from a damaged one, so it waits for the person.
            File.WriteAllText(file, """{ "Offline": tru""");
            settings = Settings.Load(folder);
            Assert.True(settings.Offline && settings.Internet.IsUnknown);
            settings.Offline = false;
            Assert.Null(settings.Internet.Refusal);
        }
        finally { Directory.Delete(folder, true); }
    }
}

public sealed partial class BackupsTests
{
    /// While nobody knows whether OmniGraft may connect, no backup, restore or reset makes a choice of that.
    [Fact]
    public void That_nobody_chose_to_be_offline_is_in_no_backup_and_stays_so()
    {
        Directory.CreateDirectory(store.Root);
        File.WriteAllText(System.IO.Path.Combine(store.Root, "settings.json"), """{ "Zoom": 125, "Offline": null }""");
        void IsOpen() { Assert.True(Now.Internet.IsUnknown); Assert.Equal(InternetChoice.Unknown, InternetChoice.In(store.Root).Refusal); }
        IsOpen();
        Assert.False(SettingsBackup.Of(Now, []).ContainsKey("Offline"));
        var file = Saved();
        Restore(file);
        Its.Start();
        IsOpen();
        Assert.Equal(125, Now.Zoom);
        Its.Prepare(NextKind.Reset);
        Its.Start();
        IsOpen();
        Its.Prepare(NextKind.Undo);
        Its.Start();
        IsOpen();
        // Chosen meanwhile, the undo doesn't turn it into another choice.
        Set(s => s.Offline = false);
        Assert.False(Now.Internet.IsUnknown);
    }

    /// The backup has what the person chose before the file was damaged.
    [Theory]
    [InlineData("{ \"Offline\": tru")]
    [InlineData("{ \"Offline\": null }")]
    public void A_backup_brings_back_that_somebody_chose_to_stay_offline(string damaged)
    {
        Directory.CreateDirectory(store.Root);
        Set(s => s.Offline = true);
        var file = Saved();
        File.WriteAllText(System.IO.Path.Combine(store.Root, "settings.json"), damaged);
        Assert.True(Now.Internet.IsUnknown);
        Restore(file);
        Its.Start();
        Assert.Equal((true, false), (Now.Offline, Now.Internet.IsUnknown));
        Assert.Equal(InternetChoice.IsOffline, InternetChoice.In(store.Root).Refusal);
        Assert.True((bool)SettingsBackup.Of(Now, [])["Offline"]!);
    }

    [Fact]
    public void A_proxy_and_its_password_are_in_no_backup_and_offline_is_never_turned_off_by_one()
    {
        var hidden = ProxyPassword.Hide("hunter", "http://proxy.example.com:8080", "sam");
        void Has(string file)
        {
            var text = File.ReadAllText(file);
            foreach (var secret in new[] { hidden, "hunter" }) Assert.DoesNotContain(secret, text);
        }
        Set(s => (s.ProxyUse, s.ProxyAddress, s.ProxyExcept, s.ProxyUser, s.ProxyPassword) = (ProxyUse.Own, "http://proxy.example.com:8080", "inside.example", "sam", hidden));
        var file = Saved();
        Has(file);
        foreach (var name in new[] { "proxy.example.com", "inside.example", "sam\"" }) Assert.DoesNotContain(name, File.ReadAllText(file));
        Its.SaveDaily();
        foreach (var daily in Directory.EnumerateFiles(store.Root, "*", SearchOption.AllDirectories).Where(f => Path.GetFileName(f) != "settings.json")) Has(daily);
        Set(s => s.Offline = true);
        Restore(file);
        Its.Start();
        foreach (var other in Directory.EnumerateFiles(store.Root, "*", SearchOption.AllDirectories).Where(f => Path.GetFileName(f) != "settings.json")) Has(other);
        Assert.True(Now.Offline);
        Assert.Equal(hidden, Now.ProxyPassword);
        Its.Prepare(NextKind.Reset);
        Its.Start();
        Assert.Equal((true, ProxyUse.Windows, ""), (Now.Offline, Now.ProxyUse, Now.ProxyPassword));
        foreach (var other in Directory.EnumerateFiles(store.Root, "*", SearchOption.AllDirectories)) Has(other);
        Its.Prepare(NextKind.Undo);
        Its.Start();
        // It isn't kept for the undo, and is asked for again instead of going without.
        Assert.Equal((ProxyUse.Own, "-"), (Now.ProxyUse, Now.ProxyPassword));
        Assert.Equal(ProxyPassword.Unreadable, (Now.Internet with { Offline = false }).Refusal);
    }
}
