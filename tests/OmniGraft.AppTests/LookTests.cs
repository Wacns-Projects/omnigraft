using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// The clock, the form of numbers and the size are the same for the whole app, so nothing else may run while these change them.
[CollectionDefinition("Look", DisableParallelization = true)]
public sealed class Look;

/// <summary>The choices about how the app looks to the person's eyes.</summary>
[Collection("Look")]
public sealed partial class LookTests : IDisposable
{
    private readonly double scale = TextSize.Scale;

    public LookTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    public void Dispose() => Reset();
    private void Reset()
    {
        (ClockTime.Choice, Numbers.Choice, TextSize.Scale) = (ClockFormat.Windows, NumberForm.Windows, scale);
        AppFont.Choose("", LineSpace.Normal);
    }

    /// Some languages have a narrow space before AM.
    private static string Plain(string text) => text.Replace('\u202f', ' ').Replace('\u00a0', ' ');

    private static async Task Idle(Window window) => await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);

    private static async Task<(MainModel Model, PageWindow Window, SettingsPage Page)> Settings(double width = 1000)
    {
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        var page = new SettingsPage(model);
        var window = new PageWindow(page) { Left = -20_000, Top = 0, Width = width, Height = 700, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        await Idle(window);
        return (model, window, page);
    }

    [Theory]
    [InlineData("de-DE", "14:30", "14:30", "2:30 PM")]
    [InlineData("en-US", "2:30 PM", "14:30", "2:30 PM")]
    // Its own way to write what was chosen stays.
    [InlineData("fi-FI", "14.30", "14.30", "2.30 ip.")]
    // The h between quotes is only a letter.
    [InlineData("fr-CA", "14 h 30", "14 h 30", "2:30 p.m.")]
    public void A_time_follows_the_chosen_clock_in_every_language(string language, string windows, string hours24, string hours12)
    {
        var culture = new CultureInfo(language);
        var at = new DateTimeOffset(2026, 7, 21, 14, 30, 5, TimeSpan.FromHours(2));
        foreach (var (choice, wanted) in new[] { (ClockFormat.Windows, windows), (ClockFormat.Hours24, hours24), (ClockFormat.Hours12, hours12) })
        {
            ClockTime.Choice = choice;
            Assert.Equal(wanted, Plain(ClockTime.Text(at, culture)));
            Assert.Equal(wanted, Plain(ClockTime.Text(new TimeOnly(14, 30), culture)));
            Assert.Equal("tomorrow " + wanted, Plain(Wording.When(at, at.AddDays(-1), culture)));
            Assert.Equal("yesterday " + wanted, Plain(Wording.At(at, at.AddDays(1), culture)));
        }
    }

    [Fact]
    public void Dates_with_a_time_and_with_seconds_follow_it_too()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new("de-DE");
            var at = new DateTime(2026, 7, 21, 14, 30, 5);
            ClockTime.Choice = ClockFormat.Hours12;
            Assert.Equal(("21.07.2026 2:30 PM", "21.07.2026 2:30:05 PM"), (Plain(at.ToString("g", Wording.Dates)), Plain(at.ToString("G", Wording.Dates))));
            ClockTime.Choice = ClockFormat.Windows;
            Assert.Equal("21.07.2026 14:30:05", at.ToString("G", Wording.Dates));
            // The date boxes write and read it with the same one.
            Assert.Equal("21.07.2026", at.ToString("d", Wording.Dates));
            Assert.DoesNotContain("tt", CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern);
        }
        finally { CultureInfo.CurrentCulture = before; }
    }

    [Fact]
    public void No_time_is_written_past_the_one_place_that_knows_the_clock()
    {
        var past = Directory.GetFiles(Source(), "*.cs").Where(f => Path.GetFileName(f) != "ClockTime.cs")
            .SelectMany(f => File.ReadLines(f).Select((line, i) => (Where: $"{Path.GetFileName(f)}:{i + 1}", Line: line)))
            .Where(l => Regex.IsMatch(l.Line, """ToString\("[tT]"|:[tTgGfF]\}|ToString\("[gGfF]"(?!, Wording\.Dates)|ToShortTimeString|ToLongTimeString|"[^"]*(h|H):mm""")).ToList();
        // The log for problems is a file with a form that never changes, and is written in Core.
        Assert.Empty(past);
        Assert.DoesNotContain(Directory.GetFiles(Source(), "*.xaml"), f => Regex.IsMatch(File.ReadAllText(f), @"StringFormat=[^""]*(\{0:[tTgGfF]\}|:mm)"));
    }

    private static string Source([System.Runtime.CompilerServices.CallerFilePath] string here = "") => Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "OmniGraft.App");

    [Fact]
    public void The_lists_of_quiet_hours_are_written_anew_and_keep_what_was_chosen() => TokensWindowTests.OnWindowThread(async () =>
    {
        var (model, window, page) = await Settings();
        page.Choose(page.Notifications);
        await Idle(window);
        string Chosen(ComboBox box) => Plain(((Choice<int>)box.SelectedItem).Value);
        Assert.Equal(("22:00", "07:00"), (Chosen(page.QuietFromChoice), Chosen(page.QuietToChoice)));
        model.Clock = ClockFormat.Hours12;
        await Idle(window);
        Assert.Equal(("10:00 PM", "7:00 AM"), (Chosen(page.QuietFromChoice), Chosen(page.QuietToChoice)));
        Assert.Equal((22 * 60, 7 * 60), (model.QuietFrom, model.QuietTo));
        page.QuietFromChoice.SelectedIndex = 0;
        await Idle(window);
        Assert.Equal(0, model.QuietFrom);
        window.Close();
    }, "de-DE");

    [Fact]
    public void Another_clock_shows_at_once_on_every_page_that_is_open() => TokensWindowTests.OnWindowThread(async () =>
    {
        var (model, window) = await TokensWindowTests.OpenFrame();
        // Each is made at its first visit, and stays.
        var places = new[] { Place.Accounts, Place.Usage, Place.Conversations, Place.Agents, Place.Settings };
        List<string> Seen() => [.. TimesIn(TokensWindowTests.Inside<TextBlock>(window).Where(t => t.IsVisible).Select(t => t.Text))];
        // A page can take long to fill on a slow PC.
        async Task<List<string>> Times(bool waits)
        {
            for (var i = 0; i < 10 || waits && i < 150 && Seen().Count == 0; i++) { await Task.Delay(100); await Idle(window); }
            return Seen();
        }
        var before = new Dictionary<Place, List<string>>();
        var after = new Dictionary<Place, List<string>>();
        foreach (var place in places)
        {
            model.Clock = ClockFormat.Windows;
            window.GoTo(place);
            before[place] = await Times(waits: true);
            // While it is on screen, as a page that is opened writes everything anew by itself.
            model.Clock = ClockFormat.Hours12;
            after[place] = await Times(waits: false);
        }
        Assert.All(before.Values.SelectMany(t => t), t => Assert.False(t.EndsWith('M'), t));
        Assert.True(before.Count(b => b.Value.Count > 0) >= 4, string.Join(", ", before.Select(b => $"{b.Key} {b.Value.Count}")));
        foreach (var (place, now) in after)
        {
            Assert.All(now, t => Assert.True(t.EndsWith('M'), $"{place}: {t}"));
            Assert.Equal(before[place].Count > 0, now.Count > 0);
        }
        window.Close();
    }, "de-DE", minutes: 2);

    [Fact]
    public void The_time_of_a_health_check_follows_another_clock_and_is_not_read_out_again() => TokensWindowTests.OnWindowThread(async () =>
    {
        var (model, window, page) = await Settings();
        page.Choose(page.Help);
        await model.Health.CheckOrStopAsync();
        await Idle(window);
        string Shown() => Plain(page.HelpPart.HealthPart.CheckLine.Note);
        var before = Shown();
        Assert.Matches(@"Checked at \d\d:\d\d\.$", before);
        var told = new List<string>();
        MainWindow.Told += told.Add;
        model.Clock = ClockFormat.Hours12;
        await Idle(window);
        MainWindow.Told -= told.Add;
        Assert.Matches(@"Checked at \d{1,2}:\d\d [AP]M\.$", Shown());
        Assert.Empty(told);
        window.Close();
    }, "de-DE");

    [Fact]
    public void The_choice_of_the_clock_has_an_example_beside_it() => TokensWindowTests.OnWindowThread(async () =>
    {
        var (model, window, page) = await Settings();
        Assert.Equal("Times then look like “Updated 14:30”.", model.ClockExample);
        // Limits say how long it takes when that was chosen, so the example is no limit.
        model.ShowCountdown = true;
        page.SizeAndTime.ClockChoice.SelectedValue = ClockFormat.Hours12;
        await Idle(window);
        Assert.Contains(TokensWindowTests.Inside<TextBlock>(page.SizeAndTime), t => Plain(t.Text) == "Times then look like “Updated 2:30 PM”.");
        Assert.Equal(ClockFormat.Hours12, model.Settings.Clock);
        window.Close();
    }, "de-DE");

    [Fact]
    public void Settings_of_another_version_still_load_and_a_wrong_choice_costs_only_itself()
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            App.Settings Read(string json) { File.WriteAllText(Path.Combine(root, "settings.json"), json); return App.Settings.Load(root); }
            var old = Read("""{"Theme":"Dark","Rings":true}""");
            Assert.Equal((Theme.Dark, true, ClockFormat.Windows), (old.Theme, old.Rings, old.Clock));
            foreach (var wrong in new[] { "7", "-1", "\"no\"", "{}" })
                Assert.Equal((ClockFormat.Windows, true), (Read($$"""{"Clock":{{wrong}},"Rings":true}""").Clock, App.Settings.Load(root).Rings));
            new App.Settings { Clock = ClockFormat.Hours12 }.Save(root);
            Assert.Equal(ClockFormat.Hours12, App.Settings.Load(root).Clock);
        }
        finally { Directory.Delete(root, true); }
    }
}
