using System.IO;
using System.Windows;
using System.Windows.Controls;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// In the same class as the other windows, as they all set the text size.
public sealed partial class TokensWindowTests
{
    private static async Task<(FakeBackend, MainModel, TerminalsWindow)> ShownTerminals(bool hasPage = false)
    {
        var backend = new FakeBackend();
        var model = await ModelOf(backend);
        return (backend, model, Off(new TerminalsWindow(model, hasPage)));
    }

    /// Without WebView2, which has no screen here. The test answers for the page.
    private static async Task<FakeTerminal> Run(FakeBackend backend, MainModel model, TerminalsWindow window, AccountRow? row)
    {
        var count = backend.Started.Count;
        await window.OpenAsync(row);
        model.OwnTerminals.Heard($$"""{"type":"opened","id":{{model.OwnTerminals.Tabs[^1].Id}},"columns":80,"rows":25}""");
        await Soon(window, () => backend.Started.Count > count && model.OwnTerminals.Tabs[^1].IsRunning);
        return backend.Started[count].Its;
    }

    [Fact]
    public void The_window_lists_its_terminals_and_asks_before_it_ends_one() => OnWindowThread(async () =>
    {
        var (backend, model, window) = await ShownTerminals();
        await Settle(window);
        Assert.Equal((Visibility.Visible, false, false), (window.EmptyPart.Visibility, window.SplitButton.IsEnabled, window.CommandsButton.IsEnabled));
        var menu = window.NewMenu();
        Assert.Equal("PowerShell", ((TextBlock)((MenuItem)menu.Items[0]!).Header).Text);
        Assert.Equal(model.AllRows.Count(r => r.OpensApart), menu.Items.OfType<MenuItem>().Count() - 1);
        await Run(backend, model, window, null);
        var session = await Run(backend, model, window, model.AllRows.First(r => r.OpensApart));
        await Settle(window);
        Assert.Equal((Visibility.Collapsed, 2, true), (window.EmptyPart.Visibility, window.List.Items.Count, window.SplitButton.IsEnabled));
        Assert.Same(model.OwnTerminals.Tabs[1], window.List.SelectedItem);
        window.SplitButton.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.True(model.OwnTerminals.IsSplit);
        var (asked, answer) = (new List<string>(), false);
        model.OwnTerminals.Asks = text => { asked.Add(text); return answer; };
        Assert.False(await window.CloseAsync(model.OwnTerminals.Tabs[1]));
        window.Close();
        Assert.True(window.IsVisible);
        Assert.StartsWith("Close this window? 1 terminal in it is in use.", asked[^1]);
        // Names are hidden: it is covered, and nobody is asked.
        Covered.Close(window);
        Assert.True(Covered.Is(window) && !session.IsClosed && asked.Count == 2);
        Covered.Show(window);
        answer = true;
        window.Close();
        Assert.True(session.IsClosed && model.OwnTerminals.IsEmpty);
    });

    [Theory]
    [InlineData(1)] [InlineData(2.25)]
    public void A_narrow_window_still_has_all_of_its_buttons(double scale) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var (backend, model, window) = await ShownTerminals();
            for (var i = 0; i < 6; i++) await Run(backend, model, window, null);
            window.Width = window.MinWidth;
            await Settle(window);
            foreach (var button in new FrameworkElement[] { window.NewButton, window.CommandsButton, window.SplitButton })
                Assert.InRange(button.TranslatePoint(new(button.ActualWidth, 0), window.Root).X, 1, window.Root.ActualWidth);
            Assert.True(window.Site.ActualHeight > 60 * scale, $"{window.Site.ActualHeight}");
            window.Close();
        }
        finally { TextSize.Scale = before; }
    });

    [Fact]
    public void Saved_commands_are_added_changed_and_typed() => OnWindowThread(async () =>
    {
        var (backend, model, window) = await ShownTerminals();
        var run = await Run(backend, model, window, null);
        var dialog = Off(new SavedCommandsDialog(null, model.OwnTerminals));
        await Settle(dialog);
        Assert.False(dialog.SaveButton.IsEnabled);
        dialog.CommandBox.Text = " git status ";
        Assert.True(dialog.SaveButton.IsEnabled);
        await dialog.SaveAsync();
        Assert.Equal(("git status", "", ""), (Assert.Single(backend.SavedLines).Text, backend.SavedLines[0].Name, dialog.CommandBox.Text));
        await Settle(dialog);
        Press(Inside<Button>(dialog.List).First());
        dialog.NameBox.Text = "State";
        await dialog.SaveAsync();
        Assert.Equal(("git status", "State"), (Assert.Single(backend.SavedLines).Text, backend.SavedLines[0].Name));
        // What was typed is not lost when names are hidden.
        dialog.CommandBox.Text = "half";
        Covered.Close(dialog);
        Assert.True(Covered.Is(dialog));
        Covered.Show(dialog);
        dialog.Close();
        var menu = (await window.CommandsMenuAsync())!;
        var line = (MenuItem)menu.Items[0]!;
        Assert.Equal(("State", "git status"), (((TextBlock)line.Header).Text, line.InputGestureText));
        line.RaiseEvent(new(MenuItem.ClickEvent));
        Assert.Equal("git status", Assert.Single(run.Typed));
        window.Close();
    });

    /// On a PC of GitHub only: the real page in the real window, with a real console behind it.
    [Fact]
    public void The_real_page_draws_a_real_terminal() => OnWindowThread(async () =>
    {
        if (!IsOnGitHub) return;
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        var backend = new FakeBackend { TerminalPageFolder = folder };
        backend.RealTerminal = (columns, rows, said) => PseudoTerminal.Start(new(Path.Combine(Environment.SystemDirectory, "cmd.exe")) { WorkingDirectory = folder, Arguments = "/d /q /k \"prompt $G\"" }, columns, rows, said);
        var model = await ModelOf(backend);
        Assert.True(TerminalsWindow.CanShow());
        var its = model.OwnTerminals;
        List<string> faults = [];
        its.Fault += faults.Add;
        await its.OpenAsync(null);
        var window = new TerminalsWindow(model) { Left = 0, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
        var asked = new List<string>();
        its.Asks = text => { asked.Add(text); return true; };
        window.Show();
        await window.Started;
        Assert.Equal("", its.Problem);
        async Task<string> Script(string script) => System.Text.Json.JsonDocument.Parse(await window.Page!.ExecuteScriptAsync(script)).RootElement.ToString();
        Task<string> Screen(int id) => Script($$"""(t => { const b = t.buffer.active; let s = ''; for (let i = 0; i < b.length; i++) s += b.getLine(i).translateToString(true) + '\n'; return s; })(terminals.get({{id}}).term)""");
        async Task Shows(int id, string text) { for (var i = 0; !(await Screen(id)).Contains(text); i++) { Assert.True(i < 150, $"{text} isn’t in: {await Screen(id)} / {string.Join(", ", faults)} / {its.Problem}"); await Task.Delay(100); } }
        for (var i = 0; !its.Tabs[0].IsRunning; i++) { Assert.True(i < 200, $"{its.Problem} {string.Join(", ", faults)}"); await Task.Delay(100); }
        // Typed as a person does, through the page.
        await Script("terminals.get(1).term.input('echo typed-%OS%\\r')");
        await Shows(1, "typed-Windows_NT");
        // Much at once: all of it is drawn, and nothing is left waiting.
        await Script("terminals.get(1).term.input('for /l %i in (1,1,20000) do @echo number %i\\r')");
        await Shows(1, "number 20000");
        await Until(window, () => its.Tabs[0].Sent == 0);
        // Pasting goes through the app.
        its.ReadClipboard = () => "echo pasted-\u001b%OS%\r\n";
        its.Paste();
        await Shows(1, "echo pasted-%OS%");
        Assert.DoesNotContain("pasted-Windows_NT", await Screen(1));
        // A second one beside it. Both get half the room.
        var wide = its.Tabs[0].Size.Columns;
        await its.OpenAsync(null);
        its.SwitchSplit();
        await Until(window, () => its.Tabs[1].IsRunning && its.Tabs[0].Size.Columns < wide * 0.6);
        await Script("terminals.get(2).term.input('title Made up & echo second\\r')");
        await Shows(2, "second");
        await Until(window, () => its.Tabs[1].Title.Contains("Made up"));
        // No other page, no clipboard for a program, and no address that isn't a web page.
        await Script("terminals.get(2).term.write('\\x1b]52;c;c3RvbGVu\\x07')");
        await Script("location.href = 'https://example.com/'; 1");
        await Script("window.open('https://example.com/'); 1");
        await Task.Delay(1000);
        Assert.Equal(TerminalsWindow.Address, window.Page!.Source);
        Assert.Empty(asked);
        // It can load nothing from elsewhere, and says so. The page itself never tries.
        Assert.Empty(faults);
        await Script("fetch('https://example.com/').catch(() => 0); 1");
        await Until(window, () => faults.Any(f => f.StartsWith("connect-src")));
        await Script("terminals.get(2).term.input('exit 5\\r')");
        await Until(window, () => its.Tabs[1].Code == 5);
        window.Close();
        Assert.True(its.IsEmpty);
    }, minutes: 3, isSeen: IsOnGitHub);
    private static bool IsOnGitHub => Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true";
}
