using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using OmniGraft.App;
using Xunit;

namespace OmniGraft.AppTests;

public sealed partial class TokensWindowTests
{
    private const string Shared = DemoBackend.DemoSync.Folder;

    [Fact]
    public void Setting_up_the_sync_shows_first_what_happens_and_the_state_stands_beside_it() => OnWindowThread(async () =>
    {
        var (window, backup, model) = await BackupPage();
        var box = backup.SyncPart;
        Assert.False(model.Sync.IsOn || box.LookButton.IsVisible || box.OffButton.IsVisible || box.BackLine.IsVisible || box.RemoveLine.IsVisible || box.StateText.IsVisible);
        Assert.Equal("Set up…", box.SetUpButton.Content);
        SyncDialog? shown = null;
        box.Ask = dialog => { shown = (SyncDialog)dialog; return false; };
        Press(box.SetUpButton);
        await Seen(window, () => shown is not null);
        Assert.False(model.Sync.IsOn || shown!.Accept.IsEnabled);
        Assert.Equal(SyncGroups.All.Where(g => g.IsUsual).Select(g => g.Key), shown!.Groups);

        shown.Take(Shared);
        await shown.Read;
        Assert.True(shown.Accept.IsEnabled);
        Assert.Contains(shown.ChangesList.Items.Cast<SettingChange>(), c => c.Name == "Size of the panel by the clock");
        Assert.Contains($"1 other PC has a file there. {shown.ChangesList.Items.Count} choices change", shown.Status.Text);
        Assert.False(model.Sync.IsOn);
        Assert.NotEqual(PanelSize.Compact, model.Settings.PanelSize);
        foreach (var line in shown.GroupList.Items.Cast<SyncGroupLine>()) line.Chosen = false;
        shown.Take(Shared);
        await shown.Read;
        Assert.False(shown.Accept.IsEnabled);
        Assert.Contains("at least one", shown.Status.Text);

        // A file that can't be read holds it back until the person goes on without it.
        var demo = (DemoBackend.DemoSync)model.SyncFiles;
        demo.IsDamaged = true;
        foreach (var line in shown.GroupList.Items.Cast<SyncGroupLine>()) line.Chosen = true;
        shown.Take(Shared);
        await shown.Read;
        Assert.False(shown.Accept.IsEnabled);
        Assert.Equal((Visibility.Visible, 0), (shown.GoesWithout.Visibility, shown.Without.Count));
        shown.GoesWithout.IsChecked = true;
        shown.GoesWithout.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        await shown.Read;
        Assert.True(shown.Accept.IsEnabled);
        Assert.Single(shown.Without);
        Assert.Contains("told less on this PC: ", shown.FewerNote.Text);
        Assert.Contains("warnings about agents", shown.FewerNote.Text);
        demo.IsDamaged = false;
        shown.Take(Shared);
        await shown.Read;
        Assert.Equal((Visibility.Collapsed, 0), (shown.GoesWithout.Visibility, shown.Without.Count));

        box.Ask = dialog => { ((SyncDialog)dialog).Take(Shared); return true; };
        Press(box.SetUpButton);
        await Seen(window, () => box.BackLine.IsVisible && box.StateText.Text.Contains("1 other PC has a file there"));
        Assert.True(box.LookButton.IsVisible && box.OffButton.IsVisible);
        Assert.Equal(PanelSize.Compact, model.Settings.PanelSize);
        // It has a new time every minute, which nobody wants to hear.
        Assert.Equal(AutomationLiveSetting.Off, AutomationProperties.GetLiveSetting(box.StateText));
        window.Close();
    });

    [Fact]
    public void What_came_can_be_put_back_and_turning_it_off_offers_to_remove_the_file() => OnWindowThread(async () =>
    {
        var (window, backup, model) = await BackupPage();
        var box = backup.SyncPart;
        await model.Sync.TurnOnAsync(Shared, ["lists", "limits"]);
        await Seen(window, () => box.BackLine.IsVisible);
        Assert.Equal((PanelSize.Compact, true), (model.Settings.PanelSize, model.Settings.Rings));
        box.Ask = dialog =>
        {
            var back = (SyncBackDialog)dialog;
            Assert.False(back.Accept.IsEnabled);
            back.List.Items.Cast<SyncBackLine>().Single(l => l.Its.Property == "PanelSize").Chosen = true;
            return true;
        };
        Press(box.BackButton);
        await Seen(window, () => model.Settings.PanelSize == PanelSize.Roomy);
        Assert.True(model.Settings.Rings);
        // Its answer gives the keyboard back, and on a slow PC that would come after what follows.
        await Seen(window, () => System.Windows.Input.FocusManager.GetFocusedElement(window) == box.BackButton);

        box.OffButton.Focus();
        Press(box.OffButton);
        await Seen(window, () => box.RemoveLine.IsVisible);
        // What came can still be put back.
        Assert.True(box.BackLine.IsVisible);
        Assert.True(model.Settings.Rings);
        Assert.Contains("stay as they are", box.EndedText.Text);
        // The button that was pressed is gone.
        await Seen(window, () => System.Windows.Input.FocusManager.GetFocusedElement(window) == box.SetUpButton);
        // Whoever chooses another folder now is told that this file stays, and how to remove it.
        SyncDialog? shown = null;
        box.Ask = dialog => { shown = (SyncDialog)dialog; return false; };
        Press(box.SetUpButton);
        await Seen(window, () => shown is not null);
        shown!.Take(@"E:\Other");
        await shown.Read;
        Assert.Contains("stays there. To remove it, cancel and choose Remove first.", shown.SentNote.Text);
        Press(box.RemoveButton);
        await Seen(window, () => !box.RemoveLine.IsVisible);
        Assert.Contains("gone from the folder", box.EndedText.Text);
        window.Close();
    });

    [Fact]
    public void Settings_from_another_PC_count_at_once_in_the_open_window() => OnWindowThread(async () =>
    {
        var (window, _, model) = await BackupPage();
        var page = (SettingsPage)window.Page;
        var themes = 0;
        model.ThemeChanged += () => themes++;
        var file = new SyncFile(new('d', 32), "", new Dictionary<string, SyncEntry>
        {
            ["Theme"] = New("Light"), ["Zoom"] = New(110), ["AppOrder"] = New(new System.Text.Json.Nodes.JsonArray("Grok", "Kimi", "Antigravity", "ChatGpt", "Claude")), ["HiddenApps"] = New(new System.Text.Json.Nodes.JsonArray("Kimi")),
        });
        ((DemoBackend.DemoSync)model.SyncFiles).More = file;
        var before = TextSize.Zoom;
        try
        {
            await model.Sync.TurnOnAsync(Shared, [.. SyncGroups.All.Select(g => g.Key)]);
            await Idle(window);
            Assert.Equal((Theme.Light, 110, 1.1, 1), (model.Theme, model.Settings.Zoom, TextSize.Zoom, themes));
            Assert.Equal(["Grok", "Kimi", "Antigravity", "ChatGpt", "Claude"], page.AppList.Items.Cast<object>().Select(l => ((AppLine)l).App.ToString()));
        }
        finally { TextSize.Zoom = before; }
        window.Close();
        static SyncEntry New(System.Text.Json.Nodes.JsonNode value) => new(value, DateTimeOffset.Now.ToUnixTimeMilliseconds(), new('d', 32));
    });

    [Fact]
    public void What_is_typed_and_not_saved_yet_stays_when_settings_come_from_another_PC() => OnWindowThread(async () =>
    {
        var model = await Demo();
        var window = await OpenSmall(model);
        window.Go(Place.Settings);
        var (page, before) = (window.SettingsHere, TextSize.Zoom);
        page.Choose(page.Agents);
        await Settle(window);
        try
        {
            page.WordsBox.Text = "deploy";
            await model.Sync.TurnOnAsync(Shared, ["lists"]);
            Assert.Equal(("deploy", PanelSize.Roomy), (page.WordsBox.Text, model.Settings.PanelSize));
            Assert.Equal("Waits until what you typed in OmniGraft is saved or cleared.", model.Sync.State);
            void Save() => page.WordsBox.GetBindingExpression(TextBox.TextProperty).UpdateSource();
            Save();
            await model.Sync.LookAsync();
            Assert.Equal(("deploy", PanelSize.Compact), (model.Settings.WarnOfWords, model.Settings.PanelSize));

            // Later too, and in any box.
            var other = new TextBox();
            ((Panel)window.Accounts.Content).Children.Add(other);
            foreach (var box in new[] { page.WordsBox, other })
            {
                var size = model.Settings.PanelSize;
                var next = size == PanelSize.Roomy ? PanelSize.Compact : PanelSize.Roomy;
                ((DemoBackend.DemoSync)model.SyncFiles).More = new(new('d', 32), "", new Dictionary<string, SyncEntry> { ["PanelSize"] = new($"{next}", DateTimeOffset.Now.ToUnixTimeMilliseconds(), new('d', 32)) });
                box.Text = "deploy\r\nrelease";
                await model.Sync.LookAsync();
                Assert.Equal(("deploy\r\nrelease", size), (box.Text, model.Settings.PanelSize));
                Assert.Contains("Settings from another PC wait until what you typed in OmniGraft is saved or cleared.", model.Sync.State);
                if (box == page.WordsBox) Save(); else box.Text = "";
                await model.Sync.LookAsync();
                Assert.Equal(next, model.Settings.PanelSize);
                Assert.DoesNotContain("typed", model.Sync.State);
            }
            Assert.Equal("deploy\r\nrelease", model.Settings.WarnOfWords);
        }
        finally { TextSize.Zoom = before; }
        window.Close();
    });

    [Fact]
    public void What_the_other_PCs_changed_is_said_until_it_is_dismissed_and_holds_no_update() => OnWindowThread(async () =>
    {
        var backend = new DemoBackend { HasNotices = true };
        var model = new MainModel(backend);
        await model.LoadAsync();
        var window = await OpenSmall(model);
        await model.Sync.TurnOnAsync(Shared, ["quiet"]);
        ((DemoBackend.DemoSync)model.SyncFiles).More = new(new('d', 32), "", new Dictionary<string, SyncEntry> { ["MuteSounds"] = new(true, DateTimeOffset.Now.ToUnixTimeMilliseconds(), new('d', 32)) });
        await model.Sync.LookAsync();
        await Settle(window);
        var said = window.MessageText.Text;
        Assert.Contains("You are told less on this PC now", said);
        // The next start says it again.
        Assert.True(window.CanBeLeft, Offenders(window));
        Assert.Equal(said, new MainModel(backend).Message);
        // Another message is known only to this run, and dismissing that one isn't about this.
        model.Say("Added “spare”.");
        await Settle(window);
        Assert.False(window.CanBeLeft);
        var dismiss = Inside<Button>(window.Strip).Single();
        Press(dismiss);
        Assert.Equal(("", said), (model.Message, new MainModel(backend).Message));

        // The past notifications lead to where it can be put back.
        var past = new PastNoticesModel(model);
        await past.LoadAsync();
        var (go, answer) = await past.LeadAsync(past.Rows.First(r => r.Notice.Text == said).Notice);
        Assert.Equal("", answer);
        go!(window);
        await Settle(window);
        Assert.Same(((SettingsPage)window.Page).BackupAndReset, ((SettingsPage)window.Page).Category);

        // The same again, and dismissed.
        model = new(backend);
        await model.LoadAsync();
        var second = await OpenSmall(model);
        Assert.Equal(said, second.MessageText.Text);
        Press(Inside<Button>(second.Strip).Single());
        Assert.Equal(("", ""), (model.Message, new MainModel(backend).Message));
        second.Close();
        window.Close();
    });

    [Fact]
    public void A_page_in_a_window_of_its_own_holds_nothing_back_but_a_dialog_does() => OnWindowThread(async () =>
    {
        var (window, _, model) = await BackupPage();
        // As the app says it while a page or a conversation has a window of its own, which can be for days.
        model.HasDialog = () => true;
        var dialog = new Window { Left = -20_000, Top = 0, Width = 100, Height = 100, WindowStartupLocation = WindowStartupLocation.Manual };
        dialog.Loaded += async (_, _) =>
        {
            await model.Sync.TurnOnAsync(Shared, ["lists"]);
            dialog.Close();
        };
        dialog.ShowDialog();
        Assert.Equal(PanelSize.Roomy, model.Settings.PanelSize);
        Assert.Contains("dialog", model.Sync.State);
        await model.Sync.LookAsync();
        Assert.Equal(PanelSize.Compact, model.Settings.PanelSize);
        window.Close();
    });
}
