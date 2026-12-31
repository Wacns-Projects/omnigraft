using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using OmniGraft.App;
using Xunit;

namespace OmniGraft.AppTests;

/// The window over an update that is installed while it is left behind others.
public sealed partial class TokensWindowTests
{
    private static LeftWindow? Seen(MainWindow window) => window.LeftNow(_ => new LeftWindow());

    private static async Task<MainWindow> OpenSmall(MainModel model, LeftWindow? left = null, string page = "")
    {
        var window = Unshown(model);
        (window.Width, window.Height) = (900, 420);
        window.ComeBackTo(page);
        if (left is not null) window.ComeBackAs(left);
        window.Show();
        await Settle(window);
        return window;
    }

    private static async Task Until(Func<bool> done, string what) { for (var i = 0; !done(); i++) { Assert.True(i < 1500, what); await Task.Delay(10); } }

    [Fact]
    public void Search_choice_filters_and_scrolling_come_back_on_each_page() => OnWindowThread(async () =>
    {
        var model = await Demo();
        var window = await OpenSmall(model);
        var accounts = window.Accounts;
        var row = model.Rows.Last();
        accounts.Choose(row);
        window.Go(Place.Usage);
        await Settle(window);
        var tokens = (TokensPage)window.Page;
        var usage = (TokensModel)tokens.DataContext;
        await Until(() => usage.CanFilter, "counted");
        (usage.Period, usage.Split, usage.ByPrice, usage.IsFilterOpen) = (Period.Month, SplitBy.Project, true, true);
        usage.Models[0].IsChosen = true;
        await Settle(window);
        tokens.Scroller.ScrollToVerticalOffset(90);
        window.Go(Place.Conversations);
        await Settle(window);
        var chats = (ChatsModel)window.Page.DataContext;
        await Until(() => chats.Rows.Count > 2, "read");
        chats.Selected = chats.Rows[2];
        var chosen = chats.Rows[2].Chat.Key;
        window.Go(Place.Settings);
        await Settle(window);
        window.SettingsHere.Choose(window.SettingsHere.WindowsAndUpdates);
        await Settle(window);
        window.SettingsHere.Scroller.ScrollToVerticalOffset(150);
        await Settle(window);
        foreach (var page in new AppPage[] { accounts, tokens, window.SettingsHere }) { Assert.False(TypedText.IsIn(page), page.GetType().Name); Assert.NotNull(page.Noted()); }
        var left = Seen(window);
        Assert.NotNull(left);
        Assert.Equal(["Accounts", "Conversations", "Settings", "Usage"], left.Pages.Keys.Order());
        window.Close();

        // What the new version reads.
        left = System.Text.Json.JsonSerializer.Deserialize<LeftWindow>(System.Text.Json.JsonSerializer.Serialize(left))!;
        window = await OpenSmall(await Demo(), left, "Settings");
        await Until(() => window.SettingsHere.Scroller.VerticalOffset == 150, "Settings scrolled");
        Assert.Same(window.SettingsHere.WindowsAndUpdates, window.SettingsHere.Category);
        // Pages that nobody opened yet still wait, also for one more update.
        Assert.Equal(["Accounts", "Conversations", "Settings", "Usage"], Seen(window)!.Pages.Keys.Order());
        window.Go(Place.Usage);
        tokens = (TokensPage)window.Page;
        usage = (TokensModel)tokens.DataContext;
        await Until(() => usage.IsFiltered && tokens.Scroller.VerticalOffset == 90, "Usage filtered and scrolled");
        Assert.Equal((Period.Month, SplitBy.Project, true, true), (usage.Period, usage.Split, usage.ByPrice, usage.IsFilterOpen));
        window.Go(Place.Conversations);
        chats = (ChatsModel)window.Page.DataContext;
        await Until(() => chats.Selected?.Chat.Key == chosen, "chat chosen");
        window.Go(Place.Accounts);
        await Until(() => window.Accounts.Chosen is { } its && MainModel.Key(its.Account) == MainModel.Key(row.Account), "account chosen");
        window.Close();
    });

    [Fact]
    public void Words_that_were_looked_for_come_back() => OnWindowThread(async () =>
    {
        var model = await Demo();
        var window = await OpenSmall(model);
        model.Search = "wor";
        window.Go(Place.Conversations);
        await Settle(window);
        var chats = (ChatsModel)window.Page.DataContext;
        await Until(() => chats.Rows.Count > 0, "read");
        chats.Search = "report";
        await chats.SearchNowAsync();
        window.Go(Place.Settings);
        window.SettingsHere.SearchBox.Text = "update";
        await Settle(window);
        var left = Seen(window)!;
        window.Close();

        model = await Demo();
        window = await OpenSmall(model, left, "Settings");
        await Until(() => window.SettingsHere.SearchBox.Text == "update", "Settings");
        window.Go(Place.Conversations);
        await Until(() => ((ChatsModel)window.Page.DataContext).Search == "report", "Conversations");
        window.Go(Place.Accounts);
        await Until(() => model.Search == "wor", "Accounts");
        window.Close();
    });

    [Fact]
    public void Tools_and_projects_come_back_as_they_were() => OnWindowThread(async () =>
    {
        var window = await OpenSmall(await Demo());
        window.Go(Place.Tools);
        var tools = (ToolsModel)window.Page.DataContext;
        await Until(() => tools.Rows.Count > 1, "tools");
        tools.Kind = tools.Rows[^1].Kind.ToString();
        var tool = (tools.Selected = tools.Rows[^1]).Key;
        window.Go(Place.Projects);
        var projects = (ProjectsModel)window.Page.DataContext;
        await Until(() => projects.Rows.Count > 1, "projects");
        projects.Search = projects.Rows[^1].Name;
        var folder = projects.Selected!.Project.Folder;
        await Settle(window);
        var left = System.Text.Json.JsonSerializer.Deserialize<LeftWindow>(System.Text.Json.JsonSerializer.Serialize(Seen(window)!))!;
        window.Close();

        window = await OpenSmall(await Demo(), left, "Projects");
        projects = (ProjectsModel)window.Page.DataContext;
        await Until(() => projects.Search.Length > 0 && projects.Selected?.Project.Folder == folder, "project chosen");
        window.Go(Place.Tools);
        tools = (ToolsModel)window.Page.DataContext;
        await Until(() => tools.IsFiltered && tools.Selected?.Key == tool, "tool chosen");
        window.Close();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_calendar_of_resets_comes_back_as_it_was(bool touched) => OnWindowThread(async () =>
    {
        var window = await OpenSmall(await Demo());
        window.Go(Place.Usage);
        var page = (TokensPage)window.Page;
        await Until(() => ((TokensModel)page.DataContext).CanFilter, "counted");
        page.Tabs.SelectedItem = page.LimitsTab;
        page.Resets!.PeriodChoice.SelectedIndex = 2;
        await Settle(window);
        page.Resets.Lines.SelectedIndex = 2;
        var chosen = ((ResetRow)page.Resets.Lines.SelectedItem).Key;
        page.Resets.FormChoice.SelectedIndex = 1;
        await Settle(window);
        page.Scroller.ScrollToVerticalOffset(120);
        await Settle(window);
        Assert.Equal(120, page.Scroller.VerticalOffset);
        var left = System.Text.Json.JsonSerializer.Deserialize<LeftWindow>(System.Text.Json.JsonSerializer.Serialize(Seen(window)!))!;
        window.Close();

        window = await OpenSmall(await Demo(), left);
        window.Go(Place.Usage);
        page = (TokensPage)window.Page;
        if (touched) { page.Resets!.PeriodChoice.SelectedIndex = 0; page.Resets.Lines.SelectedIndex = 0; }
        var own = (page.Resets!.Lines.SelectedItem as ResetRow)?.Key;
        await Until(() => page.Resets!.FormChoice.SelectedIndex == 1, "list");
        if (!touched) await Until(() => page.Scroller.VerticalOffset == 120, "scrolled");
        Assert.Same(page.LimitsTab, page.Tabs.SelectedItem);
        Assert.Equal((touched ? 0 : 2, touched ? own : chosen), (page.Resets.PeriodChoice.SelectedIndex, (page.Resets.Lines.SelectedItem as ResetRow)?.Key));
        window.Close();
    });

    [Fact]
    public void What_was_chosen_of_Kimi_and_Grok_comes_back() => OnWindowThread(async () =>
    {
        async Task<MainModel> Newer() { var its = new MainModel(new DemoBackend { HasNewer = true }); await its.LoadAsync(); await Task.WhenAll(its.PollAsync(), its.RefreshAsync()); return its; }
        var model = await Newer();
        var window = await OpenSmall(model);
        window.Go(Place.Usage);
        var usage = (TokensModel)window.Page.DataContext;
        await Until(() => usage.CanFilter && usage.AccountChoices.Any(a => a.Key.StartsWith("Grok/")), "counted");
        var grok = usage.AccountChoices.First(a => a.Key.StartsWith("Grok/")).Key;
        usage.Account = grok;
        window.Go(Place.Conversations);
        var chats = (ChatsModel)window.Page.DataContext;
        await Until(() => chats.Rows.Count > 2, "read");
        var kimi = chats.AccountChoices.First(a => a.Key.StartsWith("Kimi/")).Key;
        chats.Account = kimi;
        await Until(() => chats.Rows.Count > 0 && chats.Rows.All(r => r.Chat.Home.Provider == Core.Provider.Kimi), "of Kimi");
        chats.Selected = chats.Rows[1];
        var chosen = chats.Rows[1].Chat.Key;
        await Settle(window);
        var left = Seen(window)!;
        window.Close();

        window = await OpenSmall(await Newer(), left);
        window.Go(Place.Usage);
        await Until(() => ((TokensModel)window.Page.DataContext).Account == grok, "Usage");
        window.Go(Place.Conversations);
        chats = (ChatsModel)window.Page.DataContext;
        await Until(() => chats.Selected?.Chat.Key == chosen, "Conversations");
        Assert.Equal(kimi, chats.Account);
        window.Close();
    });

    private static void Touch(UIElement page) =>
        page.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, 120) { RoutedEvent = UIElement.PreviewMouseWheelEvent });

    /// A touch while the page still loads means that nothing may move under it, and no more.
    [Fact]
    public void Somebody_who_is_quicker_stops_the_scrolling_but_keeps_what_was_looked_for() => OnWindowThread(async () =>
    {
        var model = await Demo();
        var window = await OpenSmall(model, new() { Pages = new Dictionary<string, LeftPage>
        {
            ["Settings"] = new() { Part = "Notifications", Scrolled = 100 }, ["Accounts"] = new() { Search = "wor", ShowsFilters = true, Scrolled = 50 },
            ["Conversations"] = new() { Search = "report", ShowsFilters = true }, ["Usage"] = new() { Part = "1", ShowsFilters = true, Usage = new() { Period = Period.All, Split = SplitBy.Project, ByPrice = true } },
        } });
        Touch(window.Accounts);
        await Until(() => model.Search == "wor", "Accounts");
        foreach (var place in new[] { Place.Settings, Place.Conversations, Place.Usage }) { window.Go(place); Touch(window.Page); await Settle(window); }
        var usage = (TokensModel)window.Page.DataContext;
        await Until(() => usage is { Period: Period.All, Split: SplitBy.Project, IsFilterOpen: true }, "Usage");
        Assert.Equal(1, ((TokensPage)window.Page).Tabs.SelectedIndex);
        window.Go(Place.Conversations);
        await Until(() => ((ChatsModel)window.Page.DataContext).Search == "report", "Conversations");
        window.Go(Place.Settings);
        await Until(() => window.SettingsHere.Category == window.SettingsHere.Notifications, "Settings");
        await Task.Delay(400);
        Assert.Equal(0, window.SettingsHere.Scroller.VerticalOffset);
        window.Close();
    });

    [Fact]
    public void What_the_person_chose_meanwhile_stays() => OnWindowThread(async () =>
    {
        var model = await Demo();
        var window = await OpenSmall(model, new() { Pages = new Dictionary<string, LeftPage>
        {
            ["Settings"] = new() { Part = "Notifications", Search = "update" }, ["Conversations"] = new() { Search = "report", ShowsFilters = true },
            ["Usage"] = new() { Usage = new() { Period = Period.All, Split = SplitBy.Project, ByPrice = true } },
        } });
        window.Go(Place.Settings);
        window.SettingsHere.Choose(window.SettingsHere.Help);
        window.Go(Place.Settings);
        await Settle(window);
        await Task.Delay(400);
        Assert.Equal((window.SettingsHere.Help, ""), (window.SettingsHere.Category, window.SettingsHere.SearchBox.Text));
        window.Go(Place.Conversations);
        var chats = (ChatsModel)window.Page.DataContext;
        chats.Search = "bill";
        await Until(() => ((ChatsPage)window.Page).FilterButton.IsChecked == true, "filters");
        await Task.Delay(400);
        Assert.Equal("bill", chats.Search);
        window.Go(Place.Usage);
        var usage = (TokensModel)window.Page.DataContext;
        usage.Period = Period.Week;
        await Until(() => usage.Split == SplitBy.Project, "Usage");
        Assert.Equal(Period.Week, usage.Period);
        window.Close();
    });

    [Fact]
    public void The_place_in_the_list_of_conversations_is_kept_from_another_page_too() => OnWindowThread(async () =>
    {
        var window = await OpenSmall(await Demo());
        window.Go(Place.Conversations);
        await Settle(window);
        var page = (ChatsPage)window.Page;
        var chats = (ChatsModel)page.DataContext;
        await Until(() => chats.Rows.Count > 5, "read");
        await Settle(window);
        page.List.ScrollIntoView(chats.Rows[^1]);
        await Settle(window);
        var here = page.Noted()!;
        Assert.NotEqual("", here.First);
        window.Go(Place.Settings);
        await Settle(window);
        var there = page.Noted()!;
        Assert.Equal((here.First, Math.Round(here.FirstTop)), (there.First, Math.Round(there.FirstTop)));
        window.Close();
    });

    /// Each is only in memory. That it is on another page, in another category or on another tab now changes nothing.
    [Theory]
    [InlineData("a message in the strip")]
    [InlineData("a file for another PC")]
    [InlineData("a copy")]
    [InlineData("a link that led nowhere")]
    [InlineData("a health check")]
    [InlineData("a backup")]
    [InlineData("deleted caches")]
    [InlineData("deleted files of its own")]
    [InlineData("a theme to go back from")]
    [InlineData("a colour that wasn't taken")]
    [InlineData("a key that wasn't taken")]
    [InlineData("a sound that wasn't taken")]
    [InlineData("a budget that wasn't taken")]
    [InlineData("erased counts")]
    [InlineData("a message to a session")]
    [InlineData("an opened terminal")]
    [InlineData("a message that nobody thought of")]
    [InlineData("a calendar that was saved")]
    [InlineData("a calendar that is being saved")]
    [InlineData("a day that is no date")]
    [InlineData("counting that couldn't be turned on")]
    [InlineData("a connection test")]
    [InlineData("several chosen accounts")]
    [InlineData("a folder that stayed")]
    [InlineData("settings that are no longer kept the same")]
    [InlineData("settings that couldn't be put back")]
    [InlineData("a search that waits for the names")]
    public void What_only_this_run_can_say_holds_the_update_back(string what) => OnWindowThread(async () =>
    {
        var model = await Demo();
        var window = await OpenSmall(model);
        static void Set(object its, string name, object to) => its.GetType().GetProperty(name)!.SetValue(its, to);
        static void Field(object its, string name, object to) => its.GetType().GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(its, to);
        static void Call(object its, string name, params object[] with) => its.GetType().GetMethod(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(its, with);
        foreach (var place in new[] { Place.Usage, Place.Agents, Place.Conversations, Place.Settings }) { window.Go(place); await Settle(window); }
        var page = window.SettingsHere;
        foreach (var category in new[] { page.Look, page.Notifications, page.Storage, page.BackupAndReset, page.WindowsAndUpdates, page.Help }) { page.Choose(category); await Settle(window); }
        Assert.Equal("", Offenders(window));
        Assert.True(Seen(window) is not null && window.CanBeLeft, "before");
        switch (what)
        {
            case "a message in the strip": model.Say("Added “spare”."); break;
            case "a health check": await model.Health.CheckOrStopAsync(); break;
            case "a backup": await model.Backup.SaveAsync(System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"), "none", "OmniGraft.backup")); break;
            case "deleted caches": Call(model.Storage, "SayClean", (Func<string>)(() => "1 GB is free now.")); break;
            case "deleted files of its own": Call(model.Storage, "SayOwn", (Func<string>)(() => "1 file couldn’t be deleted.")); break;
            case "a theme to go back from":
                var file = System.IO.Path.GetTempFileName();
                ThemeFile.Save(file, "#102030", "#405060");
                await model.OpenThemeAsync(file);
                System.IO.File.Delete(file);
                Assert.True(model.CanPutThemeBack, model.ThemeState);
                break;
            case "a calendar that was saved" or "a calendar that is being saved" or "a day that is no date" or "counting that couldn't be turned on":
                window.Go(Place.Usage);
                await Settle(window);
                var tokens = (TokensPage)window.Page;
                await Until(() => ((TokensModel)tokens.DataContext).CanFilter, "counted");
                if (what == "a day that is no date") { ((TokensModel)tokens.DataContext).RefuseDate("32"); break; }
                if (what.StartsWith("counting")) { Set(tokens.DataContext, "OnAnswer", "It couldn’t be turned on."); Call(tokens.DataContext, "Changed", ""); break; }
                if (what == "a calendar that is being saved") { tokens.Resets!.SaveButton.IsEnabled = false; break; }
                // On a tab that isn't chosen any more.
                tokens.Tabs.SelectedItem = tokens.LimitsTab;
                await Settle(window);
                var ics = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".ics");
                tokens.Resets!.ChooseFile = () => ics;
                tokens.Resets.SaveButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                await Until(() => tokens.Resets.SaveAnswer.Text.StartsWith("Saved"), "saved");
                System.IO.File.Delete(ics);
                tokens.Tabs.SelectedIndex = 0;
                break;
            case "a connection test": await model.TestConnectionAsync(); Assert.NotEqual("", model.ConnectionState); break;
            case "several chosen accounts":
                window.Go(Place.Accounts);
                await Settle(window);
                window.Accounts.Pick(model.Rows.First());
                break;
            // The list was made anew while nobody saw it.
            case "a folder that stayed":
                page.Choose(page.Look);
                await Settle(window);
                await model.Storage.MeasureOrStopAsync();
                model.Storage.Left[0].Say(() => "It couldn’t be put into the Recycle Bin.");
                break;
            case "settings that are no longer kept the same" or "settings that couldn't be put back":
                await model.Sync.TurnOnAsync(DemoBackend.DemoSync.Folder, ["look"]);
                await Settle(window);
                // How it stands is found out again.
                Assert.Contains("Last looked", model.Sync.State);
                Assert.True(Seen(window) is not null, Offenders(window));
                if (what.EndsWith("same")) model.Sync.TurnOff(); else Call(model.Sync, "Answer", (Func<string>)(() => "This couldn’t be saved, so nothing was put back."));
                break;
            case "a search that waits for the names": model.Search = "wor"; model.Hiding = Hiding.Names; Assert.True(model.HasSearchAside); break;
            case "a colour that wasn't taken": model.Scheme = Scheme.Own; await Settle(window); Assert.NotNull(Seen(window)); model.OwnPage = "blue-ish"; break;
            case "a key that wasn't taken": model.UsageKey.Choosing = () => { }; Assert.True(model.UsageKey.IsDictationKey("F8")); break;
            case "a sound that wasn't taken": await model.Sound.TakeAsync(@"C:\nowhere\none.wav"); break;
            case "an opened terminal": model.Rows.Last().Opened = "Opened a terminal."; break;
            case "a message that nobody thought of":
                var said = new TextBlock { Text = "It didn’t work.", Visibility = Visibility.Collapsed };
                System.Windows.Automation.AutomationProperties.SetLiveSetting(said, System.Windows.Automation.AutomationLiveSetting.Polite);
                ((Panel)window.Accounts.Content).Children.Add(said);
                break;
            case "a budget that wasn't taken" or "erased counts":
                window.Go(Place.Usage);
                await Settle(window);
                var usage = (TokensModel)window.Page.DataContext;
                await Until(() => usage.CanFilter, "counted");
                var tabs = ((TokensPage)window.Page).Tabs;
                for (var i = tabs.Items.Count - 1; i >= 0; i--)
                {
                    tabs.SelectedIndex = i;
                    await Settle(window);
                    if (i > 0) continue;
                    if (what == "erased counts") Field(usage, "answer", "The counts are erased."); else Call(usage.MonthBudget, "Say", "That is no amount.", true);
                }
                break;
            case "a message to a session":
                window.Go(Place.Agents);
                await Settle(window);
                var sessions = (AgentsModel)window.Page.DataContext;
                await Until(() => sessions.Rows.Count > 1, "sessions");
                sessions.Selected = sessions.Rows[0];
                sessions.Messages.Of(sessions.Rows[1].Agent).Problem = "It wasn’t taken.";
                break;
            default:
                window.Go(Place.Conversations);
                await Settle(window);
                var chats = (ChatsModel)window.Page.DataContext;
                await Until(() => chats.Rows.Count > 0, "read");
                if (what == "a copy") Set(chats, "Kept", "That didn’t work. The disk is full.");
                else if (what == "a file for another PC") chats.TellOfImport("2 conversations were added.");
                else Field(chats, "unfound", "The conversation in this link wasn’t found.");
                break;
        }
        await Settle(window);
        Assert.True(Seen(window) is null && !window.CanBeLeft, "now");
        // What the page forgets when it is left is read by then.
        if (window.Page is ChatsPage) { window.Close(); return; }
        window.Go(Place.Accounts);
        await Settle(window);
        Assert.True(Seen(window) is null, "from another page");
        window.Close();
    });

    private static string Offenders(MainWindow window) => string.Join(" | ", OnlyHere.In(window).Select(t => $"{t.Name}: {Messages.Words(t)}").Distinct());

    [Fact]
    public void Typed_text_a_dialog_or_a_message_holds_the_update_back() => OnWindowThread(async () =>
    {
        var model = await Demo();
        var window = await OpenSmall(model);
        Assert.NotNull(Seen(window));
        Assert.Null(window.LeftNow(_ => null));
        // A box that nobody thought of.
        var typed = new TextBox();
        var root = (Panel)window.Accounts.Content;
        root.Children.Add(typed);
        await Settle(window);
        Assert.NotNull(Seen(window));
        typed.Text = "a note";
        Assert.Null(Seen(window));
        typed.IsReadOnly = true;
        Assert.NotNull(Seen(window));
        root.Children.Remove(typed);
        var secret = new PasswordBox { Password = "made up" };
        root.Children.Add(secret);
        await Settle(window);
        Assert.Null(Seen(window));
        root.Children.Remove(secret);
        await Settle(window);
        Assert.NotNull(Seen(window));
        // Also on a page that isn't shown now.
        window.Go(Place.Usage);
        await Settle(window);
        window.Go(Place.Settings);
        await Settle(window);
        Assert.NotNull(Seen(window));
        window.SettingsHere.Choose(window.SettingsHere.Agents);
        await Settle(window);
        Assert.NotNull(Seen(window));
        window.SettingsHere.WordsBox.Text = "half a sent";
        window.Go(Place.Usage);
        await Settle(window);
        Assert.Null(Seen(window));
        window.Close();
        Assert.Null(Seen(window));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void It_comes_back_behind_the_window_it_was_behind(bool fills) => OnWindowThread(async () =>
    {
        var model = await Demo();
        var box = new WindowPlace(Area.Left + 40, Area.Top + 30, 700, 420, fills);
        model.Settings.WindowPlace = box;
        Window Other(int at) => new() { Left = at, Top = 10, Width = 500, Height = 300, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false };
        var (under, cover, top) = (Other(10), Other(20), Other(30));
        under.Show(); cover.Show(); top.Show();
        top.Activate();
        await Settle(top);
        var active = GetForegroundWindow();
        var window = Unshown(model);
        var activated = 0;
        window.Activated += (_, _) => activated++;
        var its = WindowFamily.Handle(cover);
        await new WindowKeeper(window, model).ShowBehind(new() { Above = [new(12345678, Environment.ProcessId), new(its, Environment.ProcessId), new(WindowFamily.Handle(top), Environment.ProcessId)] });
        await Settle(window);
        Assert.Equal((0, active, true), (activated, GetForegroundWindow(), window.IsVisible));
        Assert.Equal(fills ? WindowState.Maximized : WindowState.Normal, window.WindowState);
        if (!fills) Assert.Equal((box.Left, box.Top), (At(window).Left, At(window).Top));
        List<nint> order = [];
        for (var w = GetTopWindow(0); w != 0; w = GetWindow(w, 2)) order.Add(w);
        int Of(Window w) => order.IndexOf(WindowFamily.Handle(w));
        Assert.True(Of(top) < Of(cover) && Of(cover) < Of(window) && Of(window) < Of(under), $"{Of(top)} {Of(cover)} {Of(window)} {Of(under)}");
        // Afterwards it is a window like any other.
        WindowFamily.Bring(WindowFamily.Handle(window));
        await Settle(window);
        Assert.True(activated > 0);
        foreach (var w in new[] { under, cover, top, window }) w.Close();
    });

    /// The person clicked one of them during the restart, or keeps one above all others. Behind only such a one it was the first of the rest, unless another is in use now.
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void It_goes_behind_all_of_them_in_the_order_they_have_now(bool staysOnTop, bool usesOther) => OnWindowThread(async () =>
    {
        var model = await Demo();
        Window Other(int at) => new() { Left = at, Top = 10, Width = 500, Height = 300, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false };
        var (cover, top) = (Other(20), Other(30));
        cover.Show(); top.Show();
        top.Topmost = staysOnTop;
        await Settle(top);
        OtherAbove Now(Window w) => new(WindowFamily.Handle(w), Environment.ProcessId);
        var window = Unshown(model);
        await new WindowKeeper(window, model) { InFront = () => usesOther ? WindowFamily.Handle(cover) : 0 }.ShowBehind(new() { Above = staysOnTop ? [Now(top)] : [Now(top), Now(cover)] });
        await Settle(window);
        List<nint> order = [];
        for (var w = GetTopWindow(0); w != 0; w = GetWindow(w, 2)) order.Add(w);
        int Of(Window w) => order.IndexOf(WindowFamily.Handle(w));
        Assert.True(Of(top) < Of(cover) && Of(top) < Of(window) && Of(cover) < Of(window) == (!staysOnTop || usesOther), $"{Of(top)} {Of(cover)} {Of(window)}");
        const int extendedStyle = -20, onTop = 8;
        Assert.Equal(0, GetWindowLong(WindowFamily.Handle(window), extendedStyle) & onTop);
        foreach (var w in new[] { cover, top, window }) w.Close();
    });

    /// Or the update would wait for ever in a window that somebody only looked around in. In every situation that the demo has, as each says something else.
    [Theory]
    [InlineData("")]
    [InlineData("everyday")]
    [InlineData("update")]
    [InlineData("fault")]
    [InlineData("used-up")]
    [InlineData("unpaid")]
    [InlineData("settings-lost")]
    [InlineData("many")]
    public void Nothing_that_is_only_looked_at_holds_the_update_back(string scene) => OnWindowThread(async () =>
    {
        var model = scene.Length == 0 ? await Demo() : new MainModel(DemoScenes.Backend(DemoScenes.Of(scene)!));
        if (scene.Length > 0) { await model.LoadAsync(); await Task.WhenAll(model.PollAsync(), model.RefreshAsync(), model.CheckForUpdateAsync(), model.Faults.LookAsync()); }
        if (scene == "update") Assert.NotEqual("", model.UpdateStatus);
        var window = await OpenSmall(model);
        SortedSet<string> found = [];
        async Task Look(string at)
        {
            await Settle(window);
            if (Offenders(window) is { Length: > 0 } said) found.Add(said);
            else if (TypedText.IsIn(window)) found.Add("typed: " + at);
            else if (Seen(window) is null) found.Add("a page: " + at);
            // Reading for a moment is fine, but not each time that somebody looks.
            if (scene.Length == 0) await Until(() => !model.IsAtWork, "At work: " + at);
        }
        foreach (var place in Enum.GetValues<Place>())
        {
            window.Go(place);
            await Look(place.ToString());
            if (window.Page is AgentsPage agents)
            {
                var sessions = (AgentsModel)agents.DataContext;
                await Until(() => sessions.Rows.Count > 0, "sessions");
                foreach (var row in sessions.Rows.ToList()) { sessions.Selected = row; await Look("Session " + row.Agent.Key); }
            }
            if (window.Page is TokensPage tokens)
            {
                await Until(() => ((TokensModel)tokens.DataContext).CanCount, "counted");
                foreach (var tab in tokens.Tabs.Items.OfType<TabItem>()) { tab.IsSelected = true; await Look("Tab " + tab.Header); }
            }
            if (window.Page is SettingsPage settings)
                foreach (var category in settings.Categories.Children.OfType<SettingCategory>().ToList()) { settings.Choose(category); await Look("Settings, " + category.Title); }
        }
        foreach (var one in found) Assert.Equal("", one);
        window.Close();
    }, minutes: 4);

    /// The figures are there, and what waits for them hasn't gone on yet.
    [Fact]
    public void Storage_can_be_left_in_the_moment_it_was_measured() => OnWindowThread(async () =>
    {
        var model = await Demo();
        var left = 0;
        model.Storage.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == "" && left++ == 0)
                _ = System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Send, () => { Assert.True(model.Storage.IsMeasuring); model.Storage.Leave(); });
        };
        var ended = 0;
        model.Storage.Ended += _ => ended++;
        await model.Storage.ComeAsync();
        await Until(() => left > 0 && !model.Storage.IsBusy, "measured");
        Assert.Equal(1, ended);
    });

    /// The person opens it while Windows still takes it to its other desktop.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Opened_while_it_comes_back_it_is_there(bool moves) => OnWindowThread(async () =>
    {
        var model = await Demo();
        model.Settings.WindowPlace = new(Area.Left + 40, Area.Top + 30, 700, 420);
        var window = Unshown(model);
        var activated = 0;
        window.Activated += (_, _) => activated++;
        var (gate, goesOn) = (new TaskCompletionSource<bool>(), (Func<bool>)(() => true));
        var keeper = new WindowKeeper(window, model) { ToDesktop = (_, _, goes) => { goesOn = goes; return gate.Task; } };
        var comes = keeper.ShowBehind(new() { Desktop = Guid.NewGuid() });
        await Settle(window);
        Assert.Equal((0, true), (activated, goesOn()));
        keeper.Show();
        await Settle(window);
        // Windows lets a test bring its window forward only this way, and not even so while ours refuses it.
        WindowFamily.Bring(WindowFamily.Handle(window));
        await Settle(window);
        Assert.True(activated > 0, "It didn't come forward.");
        Assert.False(goesOn());
        gate.SetResult(moves);
        await comes;
        Assert.Equal((true, WindowState.Normal), (window.IsVisible, window.WindowState));
        window.Close();
    });

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern nint GetTopWindow(nint of);
}
