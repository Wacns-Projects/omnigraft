using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed partial class TokensWindowTests
{
    [Fact]
    public void Levels_are_saved_and_the_usual_one_follows_that_of_every_account() => OnWindowThread(async () =>
    {
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        var dialog = new LevelsDialog(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
        dialog.Show();
        async Task Settle() => await dialog.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        await Settle();
        ComboBox Box(string name) => Inside<ComboBox>(dialog).Single(b => AutomationProperties.GetName(b) == name);
        var (every, work) = (Box("Every account, weekly and longer limits"), Box($"{model.Rows.First(r => r.Name == "work").FullName}, weekly and longer limits"));
        Assert.Equal("Usual: below 10% left", ((LevelText)work.SelectedItem).Text);
        every.SelectedValue = "20 5";
        await Settle();
        Assert.Equal(("", "Usual: below 20% and 5%"), (work.SelectedValue, ((LevelText)work.SelectedItem).Text));
        work.SelectedValue = "0";
        await Settle();
        Assert.Equal(["20 5", "0"], model.Settings.OwnLevels.Select(l => l.Below));
        work.SelectedValue = "";
        Assert.Single(model.Settings.OwnLevels);
        dialog.Close();
    });

    [Fact]
    public void Sound_and_quiet_hours_are_chosen_in_Settings_and_the_program_keeps_what_was_typed() => OnWindowThread(async () =>
    {
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        List<string> played = [];
        model.PlaySound = played.Add;
        var window = new PageWindow(new SettingsPage(model)) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
        window.Show();
        window.PageAs<SettingsPage>().Choose(window.PageAs<SettingsPage>().Notifications);
        async Task Settle() => await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        await Settle();
        ((ComboBox)window.FindName("LimitSoundChoice")).SelectedValue = App.Settings.Silent;
        await Settle();
        var play = Inside<Button>(window).Single(b => AutomationProperties.GetName(b) == "Play the sound");
        Assert.False(play.IsEnabled);
        // Not every Windows has the sounds.
        if (model.LimitSoundChoices.Select(c => c.Key).FirstOrDefault(k => k.EndsWith(".wav")) is { } file)
        {
            ((ComboBox)window.FindName("LimitSoundChoice")).SelectedValue = file;
            await Settle();
            play.RaiseEvent(new(ButtonBase.ClickEvent));
            Assert.EndsWith(file, Assert.Single(played));
        }
        var (from, to) = ((ComboBox)window.FindName("QuietFromChoice"), (ComboBox)window.FindName("QuietToChoice"));
        Assert.False(from.IsEnabled);
        ((CheckBox)window.FindName("QuietSwitch")).IsChecked = true;
        await Settle();
        Assert.True(from.IsEnabled);
        (from.SelectedValue, to.SelectedValue) = (540, 540);
        await Settle();
        Assert.StartsWith("Choose two different times.", ((TextBlock)window.FindName("QuietState")).Text);
        window.Close();

        var dialog = new CommandDialog(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
        dialog.Show();
        ((CheckBox)dialog.FindName("Switch")).IsChecked = true;
        Assert.Equal("Choose a program first.", ((TextBlock)dialog.FindName("State")).Text);
        var box = (TextBox)dialog.FindName("ArgumentsBox");
        box.Focus();
        box.Text = "-File\r\nC:\\a b.ps1\r\n";
        // A refresh that is due comes also while somebody types.
        await model.RefreshAsync();
        Assert.Equal("-File\r\nC:\\a b.ps1\r\n", box.Text);
        dialog.Close();
        Assert.Equal("-File\nC:\\a b.ps1", model.Settings.CommandArguments);
    });

    /// What a screen reader calls the choices of a list. Until it is first opened, there is only the chosen one.
    private static async Task<List<string>> Spoken(ComboBox box)
    {
        var peer = UIElementAutomationPeer.CreatePeerForElement(box);
        var chosen = (ItemAutomationPeer)typeof(ItemsControlAutomationPeer).GetMethod("FindOrCreateItemAutomationPeer", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(peer, [box.SelectedItem])!;
        Assert.Equal(box.Text, chosen.GetName());
        box.IsDropDownOpen = true;
        await box.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        var names = (peer.GetChildren() ?? []).OfType<ItemAutomationPeer>().Select(p => p.GetName()).ToList();
        box.IsDropDownOpen = false;
        return names;
    }

    [Fact]
    public void Every_choice_in_the_lists_for_alerts_has_a_name_of_its_own() => OnWindowThread(async () =>
    {
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        var dialog = new LevelsDialog(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
        dialog.Show();
        await dialog.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        var levels = await Spoken(Inside<ComboBox>(dialog).First());
        Assert.Equal(["Usual: below 10% left", "Never", "Below 5% left"], levels.Take(3));
        dialog.Close();
        var window = new PageWindow(new SettingsPage(model)) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
        window.Show();
        window.PageAs<SettingsPage>().Choose(window.PageAs<SettingsPage>().Notifications);
        model.QuietAtNight = true;
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        foreach (var name in new[] { "QuietFromChoice", "QuietToChoice" })
            Assert.Contains(model.QuietTimes[0].Value, await Spoken((ComboBox)window.FindName(name)));
        Assert.Equal(model.LimitSoundChoices.Select(c => c.Value), await Spoken((ComboBox)window.FindName("LimitSoundChoice")));
        var page = window.PageAs<SettingsPage>();
        page.Choose(page.Look);
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        Assert.Equal(model.TrayChoices.Select(c => c.Value), await Spoken(page.TrayChoice));
        page.Choose(page.Agents);
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        Assert.Equal(model.SoundChoices.Select(c => c.Value), await Spoken(page.SoundChoice));
        window.Close();
    });

    [Fact]
    public void An_entry_whose_limits_are_shown_at_another_one_offers_no_levels_of_its_own() => OnWindowThread(async () =>
    {
        const string whose = "team|YOU@EXAMPLE.COM";
        var model = new MainModel(new FakeBackend { ChatGpts = { ["first"] = whose, ["second"] = whose } });
        await model.LoadAsync();
        await model.RefreshAsync();
        var second = model.Rows.Single(r => r.Name == "second");
        Assert.Equal("first", second.ListedAt?.Name);
        async Task<(List<string> Boxes, List<string> Texts)> Shown()
        {
            var dialog = new LevelsDialog(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
            dialog.Show();
            await dialog.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            var found = (Inside<ComboBox>(dialog).Where(b => b.IsVisible).Select(AutomationProperties.GetName).ToList(), Inside<TextBlock>(dialog).Where(t => t.IsVisible).Select(t => t.Text).ToList());
            dialog.Close();
            return found;
        }
        var (boxes, texts) = await Shown();
        Assert.Contains(boxes, b => b.StartsWith(second.ListedAt!.FullName + ","));
        Assert.DoesNotContain(boxes, b => b.StartsWith(second.FullName + ","));
        Assert.Contains("Same account as “first”, so the levels of “first” count.", texts);
        // Only one of the two is read, so the levels are those of one also when both show their limits.
        model.ListOnce = false;
        (boxes, texts) = await Shown();
        Assert.DoesNotContain(boxes, b => b.StartsWith(second.FullName + ","));
        Assert.Contains("Same account as “first”, so the levels of “first” count.", texts);
    });

    [Fact]
    public void A_search_moves_the_bars_to_an_entry_that_is_on_screen() => OnWindowThread(async () =>
    {
        const string whose = "team|YOU@EXAMPLE.COM";
        var (model, window) = await OpenFrame(new FakeBackend { ChatGpts = { ["first"] = whose, ["second"] = whose } });
        var second = model.Rows.Single(r => r.Name == "second");
        window.Accounts.Choose(second);
        await Settle(window);
        List<string> Bars() => Inside<TextBlock>(window.Accounts).Where(t => t.IsVisible && t.DataContext is LimitRow l && t.Text == l.LeftText && Whose(t) == second).Select(t => t.Text).ToList();
        Assert.Empty(Bars());
        model.Search = "second";
        await Settle(window);
        // In the list and in the details.
        Assert.Equal(2 * second.AllLimits.Count, Bars().Count);
        model.Search = "";
        await Settle(window);
        Assert.Empty(Bars());
        window.Close();

        static AccountRow? Whose(DependencyObject? part)
        {
            for (; part is not null; part = VisualTreeHelper.GetParent(part)) if (part is FrameworkElement { DataContext: AccountRow row }) return row;
            return null;
        }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void What_is_searched_for_does_not_change_whose_levels_count(bool once) => OnWindowThread(async () =>
    {
        const string whose = "team|YOU@EXAMPLE.COM";
        var model = new MainModel(new FakeBackend { ChatGpts = { ["first"] = whose, ["second"] = whose } }) { ListOnce = once };
        await model.LoadAsync();
        await model.RefreshAsync();
        var (first, second) = (model.AllRows.Single(r => r.Name == "first"), model.AllRows.Single(r => r.Name == "second"));
        model.Search = "second";
        Assert.False(first.IsMatch);
        // Its limits have to be on screen somewhere, but that is another matter.
        Assert.Null(second.ListedAt);
        Assert.Null(first.LevelsAt);
        Assert.Same(first, second.LevelsAt);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Only_the_own_order_changes_whose_levels_count(bool once) => OnWindowThread(async () =>
    {
        const string whose = "team|YOU@EXAMPLE.COM";
        var backend = new FakeBackend { ChatGpts = { ["first"] = whose, ["second"] = whose }, Tags = { ["second"] = ("Client", "Berlin") } };
        backend.Open.Add("second");
        var model = new MainModel(backend) { ListOnce = once };
        await model.LoadAsync();
        await model.RefreshAsync();
        await model.PollAsync();
        AccountRow Named(string name) => model.AllRows.Single(r => r.Name == name);
        void Check(AccountRow counts, AccountRow other)
        {
            foreach (var sort in Enum.GetValues<SortBy>())
                foreach (var shown in Enum.GetValues<Filter>().Select(f => f.ToString()).Append("#Client").Append("#Berlin"))
                    foreach (var search in new[] { "", "first", "second", "nobody" })
                    {
                        (model.Sort, model.Shown, model.Search) = (sort, shown, search);
                        Assert.True(counts.LevelsAt is null && other.LevelsAt == counts, $"{sort}, {shown}, “{search}”");
                    }
            (model.Sort, model.Shown, model.Search) = (SortBy.MyOrder, "All", "");
        }
        Check(Named("first"), Named("second"));
        await model.MoveAsync(Named("second"), up: true);
        Check(Named("second"), Named("first"));
        // They are still a pair.
        var (own, other) = (Named("second"), Named("first"));
        Assert.Same(own.Shares, other.Shares);
        Assert.NotNull(own.Shares);
        Assert.Equal((once ? "Also used by “first”." : "Uses the same allowance as “first”.", (once ? "Same account as" : "Uses the same allowance as") + " “second”."), (own.SharedText, other.SharedText));
        Assert.Same(once ? own : null, other.ListedAt);
        Assert.Null(own.ListedAt);
    });

    [Fact]
    public void Settings_say_whether_the_program_runs_and_how_it_went() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { CommandEnds = () => 7 };
        var model = new MainModel(backend);
        await model.LoadAsync();
        var window = new PageWindow(new SettingsPage(model)) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
        window.Show();
        window.PageAs<SettingsPage>().Choose(window.PageAs<SettingsPage>().Notifications);
        async Task Settle() => await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        await Settle();
        var state = (TextBlock)window.FindName("CommandSummary");
        Assert.Equal("Off", state.Text);
        model.CommandProgram = Environment.ProcessPath!;
        model.RunsCommand = true;
        await Settle();
        Assert.Equal("On", state.Text);
        await model.TryCommandAsync();
        await Settle();
        Assert.StartsWith("On. Ran at ", state.Text);
        Assert.Contains("code 7", state.Text);
        model.RunsCommand = false;
        await Settle();
        Assert.Equal("Off", state.Text);
        window.Close();
    });

    [Fact]
    public void Trying_the_program_keeps_the_keyboard_on_its_button_and_starts_it_once() => OnWindowThread(async () =>
    {
        using var ends = new ManualResetEventSlim();
        var backend = new FakeBackend { CommandEnds = () => { ends.Wait(TimeSpan.FromSeconds(30)); return 0; } };
        var model = new MainModel(backend);
        await model.LoadAsync();
        var dialog = new CommandDialog(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
        dialog.Show();
        var button = (Button)dialog.FindName("TryButton");
        button.Focus();
        int Runs() { lock (backend.LimitEvents) return backend.LimitEvents.Count; }
        async Task Until(Func<bool> done) { for (var i = 0; !done(); i++) { Assert.True(i < 2000); await Task.Delay(5); } }
        button.RaiseEvent(new(ButtonBase.ClickEvent));
        await Until(() => Runs() == 1);
        await dialog.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        Assert.Equal((true, button), (button.IsEnabled, System.Windows.Input.FocusManager.GetFocusedElement(dialog)));
        button.RaiseEvent(new(ButtonBase.ClickEvent));
        ends.Set();
        await Until(() => model.CommandState.StartsWith("Ran at"));
        await dialog.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        Assert.Equal(1, Runs());
        // One that works when tried is easily taken for one that is on.
        Assert.EndsWith("turn it on above.", model.CommandState);
        model.RunsCommand = true;
        await model.TryCommandAsync();
        Assert.DoesNotContain("turn it on", model.CommandState);
        button.RaiseEvent(new(ButtonBase.ClickEvent));
        await Until(() => Runs() == 3);
        dialog.Close();
    });
}
