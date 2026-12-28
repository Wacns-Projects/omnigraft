using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

[Collection("Windows")]
public class FaultsTests
{
    public FaultsTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    private static readonly ServiceFault One = new("Errors_in a_model", "major", AppTests.Now.AddMinutes(-5), false);

    /// Only Claude is installed there.
    private static async Task<(MainModel Model, FakeBackend Backend, Clock Clock, AppGroup Claude)> Loaded()
    {
        var (backend, clock) = (new FakeBackend { Faults = [One] }, new Clock());
        var model = new MainModel(backend, () => clock.Now);
        await model.LoadAsync();
        return (model, backend, clock, model.Groups.First(g => g.Provider == Provider.Claude));
    }

    [Fact]
    public async Task Only_apps_with_an_account_are_asked_about_every_ten_minutes_whatever_the_person_presses()
    {
        var (model, backend, clock, claude) = await Loaded();
        for (var minute = 0; minute < 10; minute++)
        {
            await model.Faults.LookAsync();
            await model.RefreshAsync(asked: true);
            Assert.Equal([Provider.Claude], backend.FaultReads);
            clock.Now += TimeSpan.FromMinutes(1);
        }
        await model.Faults.LookAsync();
        Assert.Equal([Provider.Claude, Provider.Claude], backend.FaultReads);
        Assert.StartsWith("Anthropic reports a fault since ", claude.Fault);
        Assert.EndsWith(": Errors_in a_model", claude.Fault);
        Assert.Equal("", model.Message);
        Assert.All(model.Groups.Where(g => g != claude), g => Assert.Equal("", g.Fault));

        model.Show(Provider.Claude, false);
        clock.Now += TimeSpan.FromHours(1);
        await model.Faults.LookAsync();
        Assert.Equal(2, backend.FaultReads.Count);
    }

    [Fact]
    public async Task Turned_off_it_asks_nothing_and_shows_nothing()
    {
        var (model, backend, clock, claude) = await Loaded();
        await model.Faults.LookAsync();
        model.ShowFaults = false;
        Assert.Equal((false, ""), (model.Settings.ShowFaults, claude.Fault));
        clock.Now += TimeSpan.FromMinutes(25);
        await model.Faults.LookAsync();
        Assert.Single(backend.FaultReads);
        model.ShowFaults = true;
        // Settings are on screen then, and not the list.
        Assert.Single(backend.FaultReads);
        await model.Faults.LookAsync();
        Assert.Equal(2, backend.FaultReads.Count);
        // Turning it off and on is no way around the wait.
        (model.ShowFaults, model.ShowFaults) = (false, true);
        await model.Faults.LookAsync();
        Assert.Equal(2, backend.FaultReads.Count);
        Assert.NotEqual("", claude.Fault);
    }

    [Fact]
    public async Task A_page_that_cannot_be_read_is_not_mentioned_and_an_old_answer_goes()
    {
        var (model, backend, clock, claude) = await Loaded();
        backend.Faults = null;
        await model.Faults.LookAsync();
        Assert.Equal(("", ""), (claude.Fault, model.Message));
        backend.Faults = [One];
        clock.Now += TimeSpan.FromMinutes(10);
        await model.Faults.LookAsync();
        Assert.NotEqual("", claude.Fault);
        backend.Faults = null;
        clock.Now += TimeSpan.FromMinutes(10);
        await model.Faults.LookAsync();
        Assert.NotEqual("", claude.Fault);
        clock.Now += TimeSpan.FromMinutes(20);
        await model.Faults.LookAsync();
        Assert.Equal(("", ""), (claude.Fault, model.Message));
        backend.Faults = [];
        clock.Now += TimeSpan.FromMinutes(10);
        await model.Faults.LookAsync();
        Assert.Equal("", claude.Fault);
    }

    [Fact]
    public async Task Without_a_connection_it_tries_again_a_minute_later()
    {
        var (model, backend, clock, claude) = await Loaded();
        backend.FaultsError = new HttpRequestException(HttpRequestError.NameResolutionError);
        await model.Faults.LookAsync();
        Assert.Equal(("", ""), (claude.Fault, model.Message));
        backend.FaultsError = null;
        clock.Now += TimeSpan.FromMinutes(1);
        await model.Faults.LookAsync();
        Assert.Equal(2, backend.FaultReads.Count);
        Assert.NotEqual("", claude.Fault);
        clock.Now += TimeSpan.FromMinutes(1);
        await model.Faults.LookAsync();
        Assert.Equal(2, backend.FaultReads.Count);
    }

    [Fact]
    public void The_line_and_the_note_say_what_there_is()
    {
        Assert.Equal("", Faults.Say(Provider.Claude, [], AppTests.Now));
        Assert.Equal("OpenAI reports a fault that may be fixed by now: A (and 2 more)", Faults.Say(Provider.ChatGpt, [new("A", "minor", null, true), One, One], AppTests.Now));
        Assert.Equal("Anthropic reports a fault", Faults.Say(Provider.Claude, [new("", "minor", null, false)], AppTests.Now));
        Assert.Equal("Moonshot AI reports a fault: A", Faults.Say(Provider.Kimi, [new("A", "minor", null, false)], AppTests.Now));
        Assert.Contains(" status.claude.com for Claude, status.openai.com for ChatGPT, status.moonshot.cn for Kimi and status.x.ai for Grok, each only ", Faults.Note);
    }

    [Fact]
    public async Task Kimi_and_Grok_have_the_line_too_and_each_shows_only_its_own()
    {
        var model = new MainModel(new DemoBackend { HasNewer = true, HasFaults = true }, () => AppTests.Now);
        await model.LoadAsync();
        await model.Faults.LookAsync();
        AppGroup Of(Provider app) => model.Groups.First(g => g.Provider == app);
        Assert.StartsWith("Moonshot AI reports a fault", Of(Provider.Kimi).Fault);
        Assert.StartsWith("xAI reports a fault", Of(Provider.Grok).Fault);
        Assert.Equal(("status.moonshot.cn", "status.x.ai", "Open the status page of xAI, status.x.ai"), (Of(Provider.Kimi).FaultPage, Of(Provider.Grok).FaultPage, Of(Provider.Grok).FaultPageSpoken));
        Assert.Equal("", Of(Provider.Antigravity).Fault);
        Assert.Equal(4, model.Groups.Select(g => g.Fault.Split(": ")[^1]).Where(f => f.Length > 0).Distinct().Count());
    }
}

/// In the same class as the other windows, as they all set the text size.
public sealed partial class TokensWindowTests
{
    [Theory]
    [InlineData(440, 1)]
    [InlineData(860, 1)]
    [InlineData(990, 2.25)]
    public void A_fault_shows_under_the_heading_with_a_link_and_fits(double width, double scale) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var model = new MainModel(new DemoBackend { HasFaults = true });
            await model.LoadAsync();
            var window = new MainWindow(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false, Width = width };
            window.Show();
            await Settle(window);
            List<DockPanel> Lines() => Inside<DockPanel>(window.Accounts).Where(p => p.Name == "FaultLine" && p.IsVisible).ToList();
            Assert.Empty(Lines());
            await model.Faults.LookAsync();
            await Settle(window);
            var lines = Lines();
            Assert.Equal(["Claude", "ChatGPT"], lines.Select(l => ((AppGroup)l.DataContext).Label));
            var root = (FrameworkElement)window.FindName("Root");
            foreach (var line in lines)
            {
                Assert.InRange(line.TransformToAncestor(root).Transform(new(line.ActualWidth, 0)).X, 1, root.ActualWidth);
                var text = line.Children.OfType<TextBlock>().Last();
                Assert.InRange(text.ActualWidth, 1, line.ActualWidth);
                var link = Assert.Single(text.Inlines.OfType<Hyperlink>());
                Assert.StartsWith("Open the status page of ", AutomationProperties.GetName(link));
            }
            model.ShowFaults = false;
            await Settle(window);
            Assert.Empty(Lines());
            window.Close();

            var settings = new PageWindow(new SettingsPage(model)) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
            settings.Show();
            settings.PageAs<SettingsPage>().Choose(settings.PageAs<SettingsPage>().Limits);
            await Settle(settings);
            var choice = (CheckBox)settings.FindName("FaultsChoice");
            var note = Inside<TextBlock>((SettingCard)settings.FindName("FaultsCard")).Single(t => t.Text == Faults.Note);
            Assert.Equal(Faults.Note, AutomationProperties.GetHelpText(choice));
            Assert.Equal((false, Faults.Note), (choice.IsChecked, note.Text));
            var card = (SettingCard)settings.FindName("FaultsCard");
            foreach (var part in new FrameworkElement[] { choice, note }) Assert.InRange(part.TransformToAncestor(card).Transform(new(part.ActualWidth, 0)).X, 1, card.ActualWidth);
            settings.Close();
        }
        finally { TextSize.Scale = before; }
    });

    [Fact]
    public void The_list_is_not_on_screen_while_another_page_is() => OnWindowThread(async () =>
    {
        var (_, window) = await OpenFrame();
        Assert.True(window.ShowsAccounts);
        window.Go(Place.Settings);
        Assert.False(window.ShowsAccounts);
        window.Go(Place.Accounts);
        Assert.True(window.ShowsAccounts);
        window.Hide();
        Assert.False(window.ShowsAccounts);
        window.Close();
    });
}
