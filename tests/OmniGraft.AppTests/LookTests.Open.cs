using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// What is open already when another clock, zoom or look is chosen, or when a window comes back.
public sealed partial class LookTests
{
    private static string[] TimesIn(IEnumerable<string> texts) => [.. texts.SelectMany(t => Regex.Matches(Plain(t), @"\b\d{1,2}:\d\d\b( [AP]M)?").Select(m => m.Value))];

    /// The same times as before, and each on the new clock.
    private static void AreAnew(string[] before, string[] after)
    {
        Assert.NotEmpty(before);
        Assert.All(before, t => Assert.False(t.EndsWith('M'), t));
        Assert.Equal(before.Length, after.Length);
        Assert.All(after, t => Assert.EndsWith("M", t));
    }

    [Fact]
    public void An_open_conversation_and_its_helper_agents_follow_the_clock() => TokensWindowTests.OnWindowThread(async () =>
    {
        var backend = new DemoBackend();
        var (model, window) = await TokensWindowTests.OpenFrame(backend);
        var chat = backend.LoadChats(backend.Accounts().First(a => a is { Provider: Provider.Claude, IsDefault: true }), default).Chats[0];
        await window.OpenLinkAsync(ChatLink.To(chat)!);
        var reader = Assert.Single(window.Readers);
        var talk = (ChatModel)reader.DataContext;
        await TokensWindowTests.Until(reader, () => talk.HelpersText.Length > 0);
        await Idle(reader);
        ((Button)reader.FindName("HelpersButton")).RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        var list = Assert.Single(reader.OwnedWindows.OfType<HelpersWindow>());
        // The list of the page is another one.
        var page = (ChatsPage)window.Go(Place.Conversations);
        var chats = (ChatsModel)page.DataContext;
        await TokensWindowTests.Until(window, () => chats.Rows.Count > 0);
        chats.Search = "discount";
        await TokensWindowTests.Until(window, () => ((Button)page.FindName("HelpersButton")).IsVisible);
        ((Button)page.FindName("HelpersButton")).RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        await TokensWindowTests.Until(window, () => chats.Rows.Any(r => r.Helpers.Count > 0) && !chats.IsSearching);
        page.OpenHelpers(chats.Rows.First(r => r.Helpers.Count > 0));
        var others = Assert.Single(window.OwnedWindows.OfType<HelpersWindow>());
        await Idle(others);

        var goTo = (ComboBox)reader.FindName("GoToBox");
        var steps = (ListBox)reader.FindName("List");
        await talk.GoAsync(talk.Rows[^1].Step.Place);
        await Idle(reader);
        var (chosen, at) = (((PromptChoice)goTo.SelectedItem).Row, talk.Selected);
        string[] Seen(Window of) => TimesIn(TokensWindowTests.Inside<TextBlock>(of).Select(t => t.Text));
        string[] Told() => TimesIn([.. talk.Rows.SelectMany(r => new[] { r.Time, r.Spoken, r.MoreSpoken, r.EarlierSpoken }), talk.About, talk.Memory, talk.Midway, .. talk.Prompts.Select(p => p.Text), .. talk.Others.Select(o => o.Text),
            .. ((HelpersModel)list.DataContext).Rows.Select(r => r.Spoken)]);
        var before = (Reader: Seen(reader), List: Seen(list), Others: Seen(others), Told: Told());
        model.Clock = ClockFormat.Hours12;
        await Idle(reader);
        await Idle(list);
        await Idle(others);
        AreAnew(before.Reader, Seen(reader));
        AreAnew(before.List, Seen(list));
        AreAnew(before.Others, Seen(others));
        AreAnew(before.Told, Told());
        // The person is where they were.
        Assert.Same(at, talk.Selected);
        Assert.Same(at, steps.SelectedItem);
        Assert.Same(chosen, ((PromptChoice)goTo.SelectedItem).Row);
        window.Close();
    }, "de-DE", minutes: 2);

    [Fact]
    public void The_versions_of_a_conversation_follow_the_clock_and_the_chosen_one_stays() => TokensWindowTests.OnWindowThread(async () =>
    {
        var chat = ChatModelTests.Made with { File = @"C:\new.jsonl" };
        ChatStep Prompt(string text, string after, long offset, string file = @"C:\new.jsonl") => new(StepKind.Prompt, AppTests.Now, "", text, new(file, offset, 0)) { After = after };
        var backend = new FakeBackend
        {
            Reading = _ => new([Prompt("One", "", 0, @"C:\old.jsonl"), Prompt("Two", "x", 1), Prompt("Two!", "x", 2), Prompt("Two?", "x", 3)], false) { Memory = new(1000, null, false, 0, 0, 0, 1, AppTests.Now, null) },
            Others = _ => [chat with { Id = "2", Title = "Shop" }],
        };
        var talk = new ChatModel(backend, chat, now: () => AppTests.Now);
        await talk.ReadAsync();
        for (var i = 0; i < 500 && talk.OthersText.Length == 0; i++) await Task.Delay(10);
        talk.Version = talk.Versions[^1];
        var rows = talk.Rows;
        string[] Told() => TimesIn([.. talk.Versions.Select(v => v.Text), .. talk.Others.Select(o => o.Text), talk.Memory, talk.Midway, talk.About, .. rows.Select(r => r.Time)]);
        var before = Told();
        ClockTime.Choice = ClockFormat.Hours12;
        talk.TimesChanged();
        AreAnew(before, Told());
        Assert.Same(talk.Versions[^1], talk.Version);
        // Nothing is filled anew, or the list would jump.
        Assert.Same(rows, talk.Rows);
    }, "de-DE");

    [Fact]
    public void Answers_with_a_time_follow_the_clock() => TokensWindowTests.OnWindowThread(async () =>
    {
        var time = AppTests.Now;
        var backend = new FakeBackend();
        var model = new MainModel(backend, () => time);
        await model.LoadAsync();
        await model.PollAsync();
        var row = model.Rows.Single(r => r.Account.Name == "work");
        async Task Anew(Func<string> text)
        {
            model.Clock = ClockFormat.Windows;
            var before = text();
            model.Clock = ClockFormat.Hours12;
            AreAnew(TimesIn([before]), TimesIn([text()]));
            model.Clock = ClockFormat.Windows;
            Assert.Equal(before, text());
            await Task.CompletedTask;
        }
        await model.TryCommandAsync();
        await Anew(() => model.CommandState);
        time += TimeSpan.FromMinutes(5);
        Assert.True(await model.RefreshOneAsync(row));
        await Anew(() => row.Asked);
        var told = 0;
        row.PropertyChanged += (_, _) => told++;
        model.Clock = ClockFormat.Hours12;
        Assert.True(told > 0);
        time += TimeSpan.FromMinutes(5);
        backend.UsageProblem = new BusyException("Busy.", TimeSpan.FromHours(1));
        await model.RefreshOneAsync(row);
        await Anew(() => row.Problem);
        await Anew(() => row.OwnNote);
        time += TimeSpan.FromMinutes(5);
        await model.RefreshOneAsync(row);
        await Anew(() => row.Asked);
    }, "de-DE");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_rings_are_narrow_too_when_a_full_screen_program_was_there_first(bool byKey) => TokensWindowTests.OnWindowThread(async () =>
    {
        TextSize.Scale = 1;
        var model = await TokensWindowTests.AtEdge();
        var before = FullScreen.Fills;
        var window = new EdgeWindow(model) { ShowActivated = false };
        try
        {
            FullScreen.Fills = _ => true;
            window.Open();
            await Idle(window);
            Assert.False(window.IsVisible);
            if (byKey) model.GoToRings!();
            else
            {
                FullScreen.Fills = _ => false;
                window.Look();
            }
            await Idle(window);
            Assert.True(window.IsVisible);
            Assert.InRange(window.ActualWidth, 64, 67);
            Assert.InRange(window.Left + window.ActualWidth, SystemParameters.WorkArea.Right - 1.5, SystemParameters.WorkArea.Right + 1.5);
        }
        finally { window.Close(); FullScreen.Fills = before; }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_saved_window_below_the_least_size_opens_inside_the_screen(bool isMaximized) => TokensWindowTests.OnWindowThread(async () =>
    {
        TextSize.Scale = 2;
        var model = await TokensWindowTests.AtEdge();
        var screen = ScreenNow.All()[0];
        var (width, height) = ((int)(450 * screen.Scale), (int)(430 * screen.Scale));
        model.Settings.WindowPlace = new(screen.Area.Right - width, screen.Area.Bottom - height, 450, 430, isMaximized) { Scale = screen.Scale, On = screen.Name };
        var window = new MainWindow(model) { ShowInTaskbar = false };
        new WindowKeeper(window, model) { Screens = () => [screen] }.Show();
        await Idle(window);
        if (isMaximized)
        {
            Assert.Equal(WindowState.Maximized, window.WindowState);
            window.WindowState = WindowState.Normal;
            await Idle(window);
        }
        Assert.True(BoxOf(window).Width >= Math.Min(800 * screen.Scale, screen.Area.Width) - 1 && BoxOf(window).Height >= Math.Min(680 * screen.Scale, screen.Area.Height) - 1, $"{BoxOf(window)}");
        IsInside(window);
        window.Close();
    });

    [Fact]
    public void Zooming_in_and_out_again_gives_open_windows_the_size_they_had() => TokensWindowTests.OnWindowThread(async () =>
    {
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        var most = SystemParameters.WorkArea.Height;
        foreach (var from in new[] { 100, 200 })
        {
            TextSize.Scale = 1;
            model.Zoom = from;
            // Opened with a large zoom, it never had its own height.
            var ask = new AskWindow(AskModel.Of(AskModelTests.Request("Bash", new { command = string.Join('\n', Enumerable.Range(0, 200)) }), () => "work")!, 0);
            ask.Show();
            await Idle(ask);
            foreach (var zoom in new[] { 200, 150, 100 })
            {
                model.Zoom = zoom;
                await Idle(ask);
                Assert.Equal(Math.Min(620 * zoom / 100.0, most), ask.MaxHeight, 1);
                Assert.Equal(Math.Min(480 * zoom / 100.0, SystemParameters.WorkArea.Width), ask.ActualWidth, 1.0);
                // In its corner, or from the top when it is as high as the screen.
                Assert.Equal(Math.Max(0, most - ask.ActualHeight - 12), ask.Top, 1.0);
            }
            ask.Close();
        }
        TextSize.Scale = 1;
        model.Zoom = 100;
        var keys = new KeysDialog(model) { WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
        var free = new Window { Width = 700, Height = 500, MinWidth = 300, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
        var root = new Border { LayoutTransform = new ScaleTransform(1, 1) };
        free.Content = root;
        NameScope.SetNameScope(free, new NameScope());
        free.RegisterName("Root", root);
        keys.Show();
        free.Show();
        await Idle(keys);
        var (limit, width) = (keys.MaxHeight, keys.ActualWidth);
        foreach (var zoom in new[] { 200, 175, 100 }) { model.Zoom = zoom; await Idle(keys); }
        Assert.Equal((limit, width), (keys.MaxHeight, keys.ActualWidth));
        Assert.Equal((700.0, 500.0, 300.0), (free.ActualWidth, free.ActualHeight, free.MinWidth));
        // What the person made of it counts from then on.
        model.Zoom = 125;
        await Idle(free);
        (free.Width, free.Height) = (500, 375);
        await Idle(free);
        foreach (var zoom in new[] { 200, 100 }) { model.Zoom = zoom; await Idle(free); }
        Assert.Equal((400.0, 300.0), (Math.Round(free.ActualWidth), Math.Round(free.ActualHeight)));
        keys.Close();
        free.Close();
    });

    [Fact]
    public void Dialogs_that_opened_cut_by_the_screen_get_their_own_size_with_smaller_text() => TokensWindowTests.OnWindowThread(async () =>
    {
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        // The most there is, or the narrowest of them would fit.
        TextSize.Scale = 2.25;
        var (most, widest) = (SystemParameters.WorkArea.Height, SystemParameters.WorkArea.Width);
        Window[] dialogs = [new KeysDialog(model), new NewsWindow(model), new TrayMenuDialog(model)];
        foreach (var dialog in dialogs) (dialog.WindowStartupLocation, dialog.ShowActivated) = (WindowStartupLocation.Manual, false);
        foreach (var dialog in dialogs) dialog.Show();
        await Idle(dialogs[1]);
        Assert.Equal((Math.Min(1710, most), Math.Min(1260, most)), (dialogs[0].MaxHeight, dialogs[1].Height));
        Assert.Equal((Math.Min(1080, widest), most), (dialogs[2].Width, dialogs[2].MaxHeight));
        TextSize.Windows = 1;
        await Idle(dialogs[1]);
        Assert.Equal((480.0, most), (dialogs[2].Width, dialogs[2].MaxHeight));
        Assert.Equal((Math.Min(760, most), Math.Min(560, most), 320.0), (dialogs[0].MaxHeight, dialogs[1].Height, dialogs[1].MinWidth));
        foreach (var dialog in dialogs) dialog.Close();
    });

    [Fact]
    public void An_open_report_follows_the_zoom_and_keeps_its_buttons_on_the_screen() => TokensWindowTests.OnWindowThread(async () =>
    {
        TextSize.Scale = 1;
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        model.Zoom = 200;
        var room = SystemParameters.WorkArea;
        var report = new ReportDialog(model) { WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
        report.Show();
        await report.Looked;
        foreach (var zoom in new[] { 200, 100, 150 })
        {
            model.Zoom = zoom;
            await Idle(report);
            Assert.Equal((zoom / 100.0, Math.Min(5.2 * zoom, room.Width)), (((ScaleTransform)report.Root.LayoutTransform).ScaleX, report.Width));
            Assert.InRange(report.ActualHeight, 200, room.Height);
            var end = report.CloseButton.TranslatePoint(new(0, report.CloseButton.ActualHeight), report);
            Assert.InRange(end.Y, 0, report.ActualHeight);
        }
        report.Close();
        model.Zoom = 100;
    });

    /// The screen says another scale than the window has, as when most of a new one lies on the next screen.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_window_is_where_it_was_also_when_it_was_made_for_another_scale(bool isMaximized) => TokensWindowTests.OnWindowThread(async () =>
    {
        TextSize.Scale = 1;
        var model = await TokensWindowTests.AtEdge();
        var screen = ScreenNow.All()[0];
        var other = screen with { Scale = screen.Scale * 2 };
        var saved = new WindowPlace(screen.Area.Left + 60, screen.Area.Top + 50, 640, 520, isMaximized) { Scale = screen.Scale, On = other.Name };
        model.Settings.WindowPlace = saved;
        var window = new MainWindow(model) { ShowInTaskbar = false };
        new WindowKeeper(window, model) { Screens = () => [other] }.Show();
        await Idle(window);
        if (isMaximized) { window.WindowState = WindowState.Normal; await Idle(window); }
        Assert.Equal((saved.Box.Left, saved.Box.Top, saved.Box.Width, saved.Box.Height), (BoxOf(window).Left, BoxOf(window).Top, BoxOf(window).Width, BoxOf(window).Height));
        window.Close();
    });

    [Fact]
    public void What_covers_a_window_follows_the_zoom() => TokensWindowTests.OnWindowThread(async () =>
    {
        TextSize.Scale = 1;
        var window = new Window { Left = -20_000, Top = 0, Width = 600, Height = 400, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, Content = new Border() };
        window.Show();
        Covered.Cover(window);
        TextSize.Zoom = 1.5;
        await Idle(window);
        Assert.Equal(1.5, ScaleOf((FrameworkElement)window.Content));
        Covered.Show(window);
        window.Close();
    });

    private static ResourceDictionary InContrast()
    {
        _ = System.IO.Packaging.PackUriHelper.UriSchemePack;
        _ = Application.ResourceAssembly;
        var colours = new ResourceDictionary { Source = new Uri("/PresentationFramework.Fluent;component/Themes/Fluent.HC.xaml", UriKind.Relative) };
        AppColours.Dress(colours, isDark: true, isHighContrast: true);
        return colours;
    }

    /// Only the names of Windows' own contrast colours are sure to be seen. An accent can be as dark as the page.
    [Fact]
    public void In_high_contrast_no_colour_is_the_accent_of_Windows()
    {
        var colours = InContrast();
        var inWindows = typeof(SystemColors).GetProperties().Where(p => p.PropertyType == typeof(Color)).ToLookup(p => p.Name.StartsWith("Accent"), p => (Color)p.GetValue(null)!);
        // The accent can happen to be one of the contrast colours, as on a new Windows.
        var accents = inWindows[true].Except(inWindows[false]).ToHashSet();
        Assert.NotEmpty(accents);
        var names = Directory.GetFiles(Source(), "*.*").Where(f => f.EndsWith(".xaml") || f.EndsWith(".cs")).SelectMany(f => Regex.Matches(File.ReadAllText(f), @"\b[A-Z][A-Za-z]+Brush\b").Select(m => m.Value))
            // The theme's own buttons, links and text boxes have more.
            .Concat(KeysOf(colours)).Distinct().Where(n => colours[n] is SolidColorBrush).Order().ToList();
        Assert.Contains("AccentTextFillColorTertiaryBrush", names);
        Assert.Equal([], names.Where(n => accents.Contains(((SolidColorBrush)colours[n]).Color)));

        static IEnumerable<string> KeysOf(ResourceDictionary its) => its.Keys.OfType<string>().Where(k => k.EndsWith("Brush")).Concat(its.MergedDictionaries.SelectMany(KeysOf));
    }

    /// Those have the colour of a button in high contrast, which is that of the window.
    [Fact]
    public void Nothing_that_has_to_be_seen_has_the_colour_of_a_button()
    {
        Assert.All(Directory.GetFiles(Source(), "*.xaml"), f => Assert.False(Regex.IsMatch(File.ReadAllText(f), @"ControlStrongFillColor\w+Brush"), Path.GetFileName(f)));
        var colours = InContrast();
        Assert.All(new[] { AppColours.Track, AppColours.QuietTrack }, k => Assert.Equal(SystemColors.WindowTextColor, ((SolidColorBrush)colours[k]).Color));
        var usual = new ResourceDictionary { Source = new Uri("/PresentationFramework.Fluent;component/Themes/Fluent.Light.xaml", UriKind.Relative) };
        AppColours.Dress(usual, isDark: false, isHighContrast: false);
        Assert.Equal(((SolidColorBrush)usual["ControlStrongFillColorDisabledBrush"]).Color, ((SolidColorBrush)usual[AppColours.QuietTrack]).Color);
    }
}
