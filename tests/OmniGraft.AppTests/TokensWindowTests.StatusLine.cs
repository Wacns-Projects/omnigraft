using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed partial class TokensWindowTests
{
    private static async Task<StatusLineDialog> OpenStatusLine(FakeBackend backend, Provider app, List<string> copied, List<string> said)
    {
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        var dialog = new StatusLineDialog(null, model, model.Rows.First(r => r.Account.Provider == app))
        {
            Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual,
            Copy = copied.Add, Announce = part => said.Add(((TextBlock)part).Text),
        };
        dialog.Show();
        await StatusLineSettled(dialog);
        return dialog;
    }

    private static async Task StatusLineSettled(StatusLineDialog dialog)
    {
        for (var i = 0; ((TextBlock)dialog.FindName("State")).Text.StartsWith("Looking", StringComparison.Ordinal); i++) { Assert.True(i < 1000); await Task.Delay(5); }
        await dialog.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        var body = (FrameworkElement)dialog.FindName("Root");
        foreach (var part in Inside<FrameworkElement>(body).Where(p => p is Button { IsVisible: true } or TextBox { IsVisible: true } or TextBlock { Text.Length: > 0, IsVisible: true }))
            Assert.InRange(part.TransformToAncestor(body).TransformBounds(new(0, 0, part.ActualWidth, 1)).Right, 1, body.ActualWidth + 0.5);
    }

    private static StatusLineSetup SetupOf(StatusLineState state, string program = @"C:\Users\Zoë Ünal\cli\omnigraft.exe", Provider app = Provider.Claude) =>
        StatusLineSetup.Of(app, @"C:\Users\Zoë Ünal\.claude\settings.json", state, program, new(), true, AppTests.Now);

    [Theory]
    [InlineData(1)]
    [InlineData(2.25)]
    public void The_status_line_is_copied_and_what_came_of_it_is_beside_the_button(double scale) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var state = StatusLineState.Other;
            var backend = new FakeBackend { StatusLines = _ => SetupOf(state) };
            var (copied, said) = (new List<string>(), new List<string>());
            var dialog = await OpenStatusLine(backend, Provider.Claude, copied, said);
            var body = (FrameworkElement)dialog.FindName("Root");
            Assert.StartsWith("They replace “statusLine”", AutomationProperties.GetHelpText(Inside<TextBox>(body).Last(b => b.IsVisible)));
            Button Named(string spoken) => Inside<Button>(body).Single(b => b.IsVisible && AutomationProperties.GetName(b) == spoken);
            void Press(Button button) => button.RaiseEvent(new(ButtonBase.ClickEvent));
            Assert.Equal(["This account has another status line. There can be only one.", "If you want to go back to it later, keep a copy of its lines."], said);

            // Two shells, two texts, and each button says which one it is for.
            var first = Named("Copy the lines for the settings, with Git for Windows installed (found on this PC)");
            var second = Named("Copy the lines for the settings, without Git for Windows");
            foreach (var button in new[] { first, second, first })
            {
                Press(button);
                await StatusLineSettled(dialog);
                var block = (StatusLineBlock)button.DataContext;
                Assert.Equal((block.Text, "Copied."), (copied[^1], block.Answer));
                Assert.Single(((IEnumerable<StatusLineBlock>)((ItemsControl)dialog.FindName("Texts")).ItemsSource), b => b.Answer.Length > 0);
            }
            Assert.Equal(["Copied.", "Copied.", "Copied."], said.Skip(2));
            Press(Named("Copy the path of the settings file"));
            Assert.Equal(@"C:\Users\Zoë Ünal\.claude\settings.json", copied[^1]);
            Press(Named("Show the settings file in its folder"));
            for (var i = 0; said[^1] != "The folder isn’t there yet."; i++) { Assert.True(i < 1000); await Task.Delay(5); }

            // Every box and button is reached by the keyboard, and says what it is.
            var controls = Inside<Control>(body).Where(c => c is Button or TextBox && c.IsVisible).ToList();
            Assert.All(controls, c => Assert.True(c.Focusable && c.IsTabStop && (AutomationProperties.GetName(c).Length > 0 || c is Button { Content: string })));
            Assert.Equal(controls.Count, controls.Select(c => AutomationProperties.GetName(c)).Distinct().Count());

            // The person comes back from the editor. The button they used is gone, and the keyboard is somewhere.
            first.Focus();
            state = StatusLineState.Ours;
            await dialog.LookAsync();
            await StatusLineSettled(dialog);
            Assert.Equal(["It is set up for this account.", "If the line stays empty, try the other lines below."], said.TakeLast(2));
            Assert.True(FocusManager.GetFocusedElement(dialog) is Button { IsVisible: true });
            dialog.Close();
        }
        finally { TextSize.Scale = before; }
    });

    [Fact]
    public void The_status_line_says_where_the_lines_go() => OnWindowThread(async () =>
    {
        foreach (var (state, start) in new[]
        {
            (StatusLineState.NoFile, "They are the whole file."), (StatusLineState.Blank, "They replace everything"), (StatusLineState.None, "They go right after the first {"),
            (StatusLineState.Moved, "They replace “statusLine”"), (StatusLineState.Unreadable, "They go between"),
        })
        {
            var dialog = await OpenStatusLine(new() { StatusLines = _ => SetupOf(state, @"C:\cli\omnigraft.exe") }, Provider.Claude, [], []);
            Assert.StartsWith(start, ((TextBlock)dialog.FindName("TextHelp")).Text);
            Assert.DoesNotContain("Git", ((TextBlock)dialog.FindName("TextHelp")).Text);
            if (state == StatusLineState.Unreadable) Assert.Contains("If “statusLine” is there already, replace it", ((TextBlock)dialog.FindName("TextHelp")).Text);
            dialog.Close();
        }
        // With one text there is nothing left to do.
        var done = await OpenStatusLine(new() { StatusLines = _ => SetupOf(StatusLineState.Ours, @"C:\cli\omnigraft.exe") }, Provider.Claude, [], []);
        Assert.False(((UIElement)done.FindName("TextPart")).IsVisible);
        Assert.True(((UIElement)done.FindName("FilePart")).IsVisible);
        done.Close();
        var network = await OpenStatusLine(new() { Antigravity = true, StatusLines = _ => SetupOf(StatusLineState.None, @"\\server\a b\omnigraft.exe", Provider.Antigravity) }, Provider.Antigravity, [], []);
        Assert.StartsWith("Not possible", ((TextBlock)network.FindName("State")).Text);
        Assert.False(((UIElement)network.FindName("TextPart")).IsVisible || ((UIElement)network.FindName("FilePart")).IsVisible);
        network.Close();

        // What went wrong is said, and it is looked at again when the person comes back.
        var works = false;
        var failing = await OpenStatusLine(new() { StatusLines = _ => works ? SetupOf(StatusLineState.None) : throw new GraftException("It is missing.") }, Provider.Claude, [], []);
        Assert.Equal("It is missing.", ((TextBlock)failing.FindName("State")).Text);
        works = true;
        await failing.LookAsync();
        Assert.StartsWith("Not set up", ((TextBlock)failing.FindName("State")).Text);
        // The same as before it went wrong again.
        works = false;
        await failing.LookAsync();
        Assert.Equal("It is missing.", ((TextBlock)failing.FindName("State")).Text);
        works = true;
        await failing.LookAsync();
        Assert.StartsWith("Not set up", ((TextBlock)failing.FindName("State")).Text);
        failing.Close();
    });

    [Fact]
    public void The_status_line_window_keeps_up_with_what_changes() => OnWindowThread(async () =>
    {
        // Git for Windows is installed while it is open.
        var hasGit = false;
        var backend = new FakeBackend { StatusLines = _ => StatusLineSetup.Of(Provider.Claude, @"C:\a\settings.json", StatusLineState.None, @"C:\a b\omnigraft.exe", new(), hasGit, AppTests.Now) };
        var dialog = await OpenStatusLine(backend, Provider.Claude, [], []);
        string First() => ((ItemsControl)dialog.FindName("Texts")).Items.Cast<StatusLineBlock>().First().When;
        Assert.Equal("Without Git for Windows (not found on this PC)", First());
        hasGit = true;
        await dialog.LookAsync();
        Assert.Equal("With Git for Windows installed (found on this PC)", First());
        dialog.Close();

        // What keeps the line from showing is said too.
        var said = new List<string>();
        var blocked = await OpenStatusLine(new() { StatusLines = _ => SetupOf(StatusLineState.Ours, @"C:\cli\omnigraft.exe") with { Blocked = "It is off." } }, Provider.Claude, [], said);
        Assert.Equal(["It is set up for this account.", "It is off."], said);
        blocked.Close();
    });

    [Fact]
    public void The_status_line_window_stays_on_the_screen_when_it_grows() => OnWindowThread(async () =>
    {
        var model = new MainModel(new FakeBackend { StatusLines = _ => SetupOf(StatusLineState.None) }, () => AppTests.Now);
        await model.LoadAsync();
        var end = SystemParameters.WorkArea.Bottom;
        var dialog = new StatusLineDialog(null, model, model.Rows.First(r => r.Account.Provider == Provider.Claude))
        {
            Left = 0, Top = end - 250, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, Announce = _ => { },
        };
        dialog.Show();
        await StatusLineSettled(dialog);
        Assert.True(dialog.ActualHeight > 250);
        Assert.InRange(dialog.Top + dialog.ActualHeight, 1, end + 1);
        dialog.Close();
    });

    [Fact]
    public void Codex_has_no_way_for_the_line_and_the_window_says_so() => OnWindowThread(async () =>
    {
        var copied = new List<string>();
        var dialog = await OpenStatusLine(new() { ChatGpts = { ["second"] = null }, StatusLines = _ => throw new InvalidOperationException() }, Provider.ChatGpt, copied, []);
        Assert.StartsWith("Codex can’t show OmniGraft’s line.", ((TextBlock)dialog.FindName("Intro")).Text);
        Inside<Button>((FrameworkElement)dialog.FindName("Root")).Single(b => AutomationProperties.GetName(b) == "Copy the command for Codex").RaiseEvent(new(ButtonBase.ClickEvent));
        Assert.Equal("/statusline", Assert.Single(copied));
        Assert.False(((UIElement)dialog.FindName("FilePart")).IsVisible);
        // The keyboard starts there, and a screen reader reads only that.
        Assert.StartsWith("Codex can’t show OmniGraft’s line.", AutomationProperties.GetHelpText((UIElement)dialog.FindName("CloseButton")));
        dialog.Close();
    });
}
