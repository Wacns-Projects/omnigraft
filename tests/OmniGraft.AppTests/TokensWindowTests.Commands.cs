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
    [Theory]
    [InlineData(1)]
    [InlineData(2.25)]
    public void Commands_are_updated_only_after_a_question_and_the_answer_is_beside_the_button(double scale) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var npm = new CommandCopy(Provider.Claude, @"C:\Users\somebody-with-a-long-name\AppData\Roaming\npm\claude.cmd", CommandSource.Npm) { IsOnPath = true, WindowsUses = true, Version = "2.1.0" };
            var own = new CommandCopy(Provider.Claude, @"C:\Users\somebody-with-a-long-name\.local\bin\claude.exe", CommandSource.Maker) { IsOnPath = true, OmniGraftUses = true, Version = "2.1.5" };
            var app = new CommandCopy(Provider.ChatGpt, @"C:\app\codex.exe", CommandSource.App) { OmniGraftUses = true };
            var backend = new FakeBackend { Commands = { [Provider.Claude] = [npm, own], [Provider.ChatGpt] = [app] } };
            var asked = new List<string>();
            var updated = new List<CommandCopy>();
            var terminal = new TaskCompletionSource();
            backend.Updating = c => { updated.Add(c); return terminal.Task; };
            var (agrees, copied, opened) = (false, "", "");
            var dialog = new CommandsDialog(new MainModel(backend, () => AppTests.Now))
            {
                Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual,
                Confirm = q => { asked.Add(q); return agrees; }, Copy = t => copied = t, OpenPage = p => opened = p,
            };
            dialog.Show();
            var (list, body) = ((ItemsControl)dialog.FindName("List"), (FrameworkElement)dialog.FindName("Root"));
            var parts = list.Items.Cast<CommandPart>().ToList();
            async Task Settled(Func<bool> done)
            {
                for (var i = 0; !done(); i++) { Assert.True(i < 1000); await Task.Delay(5); }
                await dialog.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                foreach (var part in Inside<FrameworkElement>(body).Where(p => p is Button { IsVisible: true } or TextBox { IsVisible: true } or TextBlock { Text.Length: > 0, IsVisible: true }))
                    Assert.InRange(part.TransformToAncestor(body).TransformBounds(new(0, 0, part.ActualWidth, 1)).Right, 1, body.ActualWidth + 0.5);
            }
            Button Named(string spoken) => Inside<Button>(body).Single(b => b.IsVisible && AutomationProperties.GetName(b) == spoken);
            void Press(Button button) => button.RaiseEvent(new(ButtonBase.ClickEvent));

            await Settled(() => parts.All(p => p.State != "Looking…"));
            Assert.StartsWith("2 copies are installed. Updating one leaves the others as they are. Windows uses the first one", parts[0].State);
            Assert.Equal(["Version 2.1.0 · Installed with npm · Windows uses this one", "Version 2.1.5 · Installed with Anthropic’s installer · Windows finds another one first · OmniGraft uses this one"], parts[0].Copies.Select(c => c.About));
            // The one in the app is updated and removed with the app.
            Assert.Equal(("", false, false), (parts[1].State, parts[1].Copies[0].CanBeUpdated, parts[1].Copies[0].IsOneOfSeveral));
            Assert.Equal((true, "Not installed."), (parts[2].IsMissing, parts[2].State));
            Assert.Empty(asked);

            var update = "Update claude in " + npm.File;
            Press(Named(update));
            Assert.Contains(@"npm install -g --prefix 'C:\Users\somebody-with-a-long-name\AppData\Roaming\npm' @anthropic-ai/claude-code@latest", Assert.Single(asked));
            Assert.Empty(updated);
            agrees = true;
            Press(Named(update));
            await Settled(() => updated.Count == 1);
            Assert.StartsWith("Running in a terminal.", parts[0].Copies[0].Answer);
            Assert.False(Named("Update claude in " + own.File).IsEnabled);
            backend.Commands[Provider.Claude] = [npm with { Version = "2.1.9" }, own];
            terminal.SetResult();
            await Settled(() => parts[0].Copies[0].Answer == "Updated from 2.1.0 to 2.1.9.");
            Assert.True(Named("Update claude in " + own.File).IsEnabled);

            backend.Updating = _ => throw new GraftException("No terminal.");
            Press(Named(update));
            await Settled(() => parts[0].Copies[0].Answer == "No terminal.");
            backend.Updating = _ => Task.CompletedTask;
            Press(Named(update));
            await Settled(() => parts[0].Copies[0].Answer.StartsWith("Still version 2.1.9."));

            foreach (var expander in Inside<Expander>(body).Where(x => x.IsVisible).ToList()) expander.IsExpanded = true;
            await Settled(() => true);
            Press(Named("Copy the command that removes " + npm.File));
            Assert.Equal((@"npm uninstall -g --prefix 'C:\Users\somebody-with-a-long-name\AppData\Roaming\npm' @anthropic-ai/claude-code", "Copied."), (copied, parts[0].Copies[0].RemoveAnswer));
            Press(Named("Copy the command that installs agy"));
            Assert.Equal("irm https://antigravity.google/cli/install.ps1 | iex", copied);
            Press(Named("Open Google’s page about agy"));
            Assert.Equal("https://antigravity.google/docs/cli/overview", opened);
            await Settled(() => true);
            dialog.Close();
        }
        finally { TextSize.Scale = before; }
    });

    private static readonly CommandCopy FirstClaude = new(Provider.Claude, @"C:\npm\claude.cmd", CommandSource.Npm) { IsOnPath = true, WindowsUses = true, Version = "2.1.0" };
    private static readonly CommandCopy SecondClaude = new(Provider.Claude, @"C:\own\claude.exe", CommandSource.Maker) { IsOnPath = true, Version = "2.1.5" };

    [Theory]
    [InlineData(CommandSource.Maker, "Still version 2.11.0. If Kimi Code downloaded a newer one, it is put in place the next time kimi starts.")]
    [InlineData(CommandSource.Npm, "Still version 2.11.0. It is the newest, or the update failed.")]
    public void An_update_of_Kimi_says_when_the_new_version_comes(CommandSource source, string expected) => OnWindowThread(async () =>
    {
        var copy = new CommandCopy(Provider.Kimi, @"C:\kimi\kimi.exe", source) { IsOnPath = true, WindowsUses = true, Version = "2.11.0" };
        var backend = new FakeBackend { Commands = { [Provider.Kimi] = [copy] } };
        backend.Updating = _ => Task.CompletedTask;
        var asked = "";
        var dialog = ShowCommands(new MainModel(backend, () => AppTests.Now));
        dialog.Confirm = q => { asked = q; return true; };
        Button? Button() => Inside<Button>(dialog).SingleOrDefault(b => b.IsVisible && AutomationProperties.GetName(b) == "Update kimi in " + copy.File);
        await UntilIdle(dialog, () => Button() is not null);
        Button()!.RaiseEvent(new(ButtonBase.ClickEvent));
        await UntilIdle(dialog, () => Shows(dialog, expected));
        Assert.EndsWith("While a session of kimi is open, it isn’t started.", asked);
        dialog.Close();
    });

    /// The texts that were read out go into the list.
    private static CommandsDialog ShowCommands(MainModel model, List<string>? announced = null)
    {
        var dialog = new CommandsDialog(model)
        {
            Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual,
            Confirm = _ => true, Announce = t => announced?.Add(((TextBlock)t).Text),
        };
        dialog.Show();
        return dialog;
    }
    private static async Task UntilIdle(Window window, Func<bool> done)
    {
        for (var i = 0; !done(); i++) { Assert.True(i < 1000); await Task.Delay(5); }
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
    }
    private static Button? UpdateOf(Window window, CommandCopy copy) => Inside<Button>(window).SingleOrDefault(b => b.IsVisible && AutomationProperties.GetName(b) == "Update claude in " + copy.File);
    private static bool Shows(Window window, string text) => Inside<TextBlock>(window).Any(t => t.IsVisible && t.Text == text);
    private static void PressUpdate(Window window, CommandCopy copy)
    {
        var button = UpdateOf(window, copy)!;
        button.Focus();
        Assert.Same(button, FocusManager.GetFocusedElement(window));
        button.RaiseEvent(new(ButtonBase.ClickEvent));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2.25)]
    public void A_missing_command_is_installed_after_a_question_that_shows_the_line(double scale) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var backend = new FakeBackend { Commands = { [Provider.Claude] = [SecondClaude] } };
            var (installed, asked, agrees) = (new List<Provider>(), new List<string>(), false);
            var terminal = new TaskCompletionSource();
            backend.InstallingCommand = app => { installed.Add(app); return terminal.Task; };
            var model = new MainModel(backend, () => AppTests.Now);
            var dialog = ShowCommands(model);
            dialog.Confirm = q => { asked.Add(q); return agrees; };
            Button? Install() => Inside<Button>(dialog).SingleOrDefault(b => b.IsVisible && AutomationProperties.GetName(b) == "Install codex");
            await UntilIdle(dialog, () => Install() is not null);
            void Press() { Install()!.Focus(); Install()!.RaiseEvent(new(ButtonBase.ClickEvent)); }
            Press();
            Assert.Contains($"\n\n{Commands.InstallRuns(Provider.ChatGpt)}\n\n", Assert.Single(asked));
            Assert.Empty(installed);
            agrees = true;
            Press();
            await UntilIdle(dialog, () => installed.Count == 1);
            Assert.False(Install()!.IsEnabled);
            Assert.True(Shows(dialog, "Running in a terminal. Close it when it is done."));
            // The window can be closed meanwhile, and shows the same when it is opened again.
            dialog.Close();
            dialog = ShowCommands(model);
            dialog.Confirm = _ => true;
            await UntilIdle(dialog, () => Shows(dialog, "Running in a terminal. Close it when it is done."));
            terminal.SetResult();
            await UntilIdle(dialog, () => Shows(dialog, "codex still isn’t here. The installation failed or was stopped."));
            Assert.True(Install()!.IsEnabled);

            terminal = new();
            Press();
            backend.Commands[Provider.ChatGpt] = [new(Provider.ChatGpt, @"C:\own\codex.exe", CommandSource.Maker) { IsOnPath = true, WindowsUses = true, OmniGraftUses = true, Version = "0.180.0" }];
            terminal.SetResult();
            await UntilIdle(dialog, () => Shows(dialog, "codex is installed. Open a new terminal to use it there."));
            Assert.Null(Install());
            Assert.Equal("Update codex in C:\\own\\codex.exe", AutomationProperties.GetName((Button)FocusManager.GetFocusedElement(dialog)));

            backend.InstallingCommand = _ => throw new GraftException("No terminal.");
            var kimi = Inside<Button>(dialog).Single(b => b.IsVisible && AutomationProperties.GetName(b) == "Install kimi");
            kimi.RaiseEvent(new(ButtonBase.ClickEvent));
            await UntilIdle(dialog, () => Shows(dialog, "No terminal."));
            dialog.Close();
        }
        finally { TextSize.Scale = before; }
    });

    [Fact]
    public void A_newer_version_is_told_at_the_copy_it_is_for() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { Commands = { [Provider.Claude] = [FirstClaude, SecondClaude] }, NewerCommands = { [FirstClaude.File] = "2.1.9" } };
        var dialog = ShowCommands(new MainModel(backend, () => AppTests.Now));
        await UntilIdle(dialog, () => Shows(dialog, "Version 2.1.9 is out."));
        Assert.EndsWith("A newer version is out for 1 copy.", ((TextBlock)dialog.FindName("Summary")).Text);
        Assert.False(((TextBlock)dialog.FindName("VersionState")).IsVisible);
        // Once it is that version, nothing is said any more, and nobody is asked again.
        backend.Updating = _ => Task.CompletedTask;
        backend.Commands[Provider.Claude] = [FirstClaude with { Version = "2.1.9" }, SecondClaude];
        PressUpdate(dialog, FirstClaude);
        await UntilIdle(dialog, () => Shows(dialog, "Updated from 2.1.0 to 2.1.9."));
        Assert.False(Shows(dialog, "Version 2.1.9 is out."));
        Assert.DoesNotContain("newer version", ((TextBlock)dialog.FindName("Summary")).Text);
        Assert.Equal(1, backend.NewerAsked);
        dialog.Close();

        backend.MakersAnswer = false;
        dialog = ShowCommands(new MainModel(backend, () => AppTests.Now));
        await UntilIdle(dialog, () => Shows(dialog, "For some copies, OmniGraft couldn’t find out whether a newer version is out."));
        dialog.Close();
    });

    [Fact]
    public void Offline_nobody_is_asked_for_newer_versions() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { Commands = { [Provider.Claude] = [FirstClaude] }, NewerCommands = { [FirstClaude.File] = "2.1.9" } };
        var model = new MainModel(backend, () => AppTests.Now) { StaysOffline = true };
        var dialog = ShowCommands(model);
        await UntilIdle(dialog, () => Inside<TextBlock>(dialog).Any(t => t.IsVisible && t.Text.StartsWith("Newer versions weren’t looked for.")));
        Assert.Equal(0, backend.NewerAsked);
        dialog.Close();
    });

    [Fact]
    public void Commands_keep_the_keyboard_at_the_button_after_an_update() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { Commands = { [Provider.Claude] = [FirstClaude, SecondClaude] } };
        var terminal = new TaskCompletionSource();
        backend.Updating = _ => terminal.Task;
        var dialog = ShowCommands(new MainModel(backend, () => AppTests.Now));
        await UntilIdle(dialog, () => UpdateOf(dialog, FirstClaude) is not null);

        PressUpdate(dialog, FirstClaude);
        var old = UpdateOf(dialog, FirstClaude);
        backend.Commands[Provider.Claude] = [FirstClaude with { Version = "2.1.9" }, SecondClaude];
        terminal.SetResult();
        await UntilIdle(dialog, () => Shows(dialog, "Updated from 2.1.0 to 2.1.9."));
        Assert.NotSame(old, UpdateOf(dialog, FirstClaude));
        Assert.Same(UpdateOf(dialog, FirstClaude), FocusManager.GetFocusedElement(dialog));

        backend.Updating = _ => throw new GraftException("No terminal.");
        PressUpdate(dialog, FirstClaude);
        await UntilIdle(dialog, () => Shows(dialog, "No terminal."));
        Assert.Same(UpdateOf(dialog, FirstClaude), FocusManager.GetFocusedElement(dialog));

        // Somebody who went elsewhere meanwhile stays there.
        terminal = new();
        backend.Updating = _ => terminal.Task;
        PressUpdate(dialog, FirstClaude);
        var page = Inside<Button>(dialog).First(b => b is { IsVisible: true, Name: "PageButton" });
        page.Focus();
        terminal.SetResult();
        await UntilIdle(dialog, () => Shows(dialog, "Still version 2.1.9. It is the newest, or the update failed."));
        Assert.Same(page, FocusManager.GetFocusedElement(dialog));
        dialog.Close();
    });

    [Fact]
    public void Commands_say_that_the_updated_copy_is_gone_although_another_is_left() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { Commands = { [Provider.Claude] = [FirstClaude, SecondClaude] } };
        backend.Updating = _ => { backend.Commands[Provider.Claude] = [SecondClaude]; return Task.CompletedTask; };
        var announced = new List<string>();
        var dialog = ShowCommands(new MainModel(backend, () => AppTests.Now), announced);
        await UntilIdle(dialog, () => UpdateOf(dialog, FirstClaude) is not null);
        PressUpdate(dialog, FirstClaude);
        const string Gone = "The copy that was updated isn\u2019t there any more.";
        await UntilIdle(dialog, () => Shows(dialog, Gone));
        Assert.Contains(Gone, announced);
        Assert.Same(dialog.FindName("CloseButton"), FocusManager.GetFocusedElement(dialog));
        // It is over with the next one.
        backend.Updating = _ => Task.CompletedTask;
        PressUpdate(dialog, SecondClaude);
        await UntilIdle(dialog, () => Shows(dialog, "Still version 2.1.5. It is the newest, or the update failed."));
        Assert.False(Shows(dialog, Gone));
        dialog.Close();
    });

    [Fact]
    public void Commands_know_of_a_running_update_when_the_window_is_opened_again() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { Commands = { [Provider.Claude] = [FirstClaude, SecondClaude] } };
        var terminal = new TaskCompletionSource();
        backend.Updating = _ => terminal.Task;
        var model = new MainModel(backend, () => AppTests.Now);
        var dialog = ShowCommands(model);
        await UntilIdle(dialog, () => UpdateOf(dialog, FirstClaude) is not null);
        PressUpdate(dialog, FirstClaude);
        dialog.Close();

        dialog = ShowCommands(model);
        await UntilIdle(dialog, () => UpdateOf(dialog, FirstClaude) is not null);
        Assert.Equal((false, false), (UpdateOf(dialog, FirstClaude)!.IsEnabled, UpdateOf(dialog, SecondClaude)!.IsEnabled));
        Assert.True(Shows(dialog, "Running in a terminal. Close it when it is done."));
        backend.Commands[Provider.Claude] = [FirstClaude with { Version = "2.1.9" }, SecondClaude];
        terminal.SetResult();
        await UntilIdle(dialog, () => Shows(dialog, "Updated from 2.1.0 to 2.1.9."));
        Assert.Equal((true, true), (UpdateOf(dialog, FirstClaude)!.IsEnabled, UpdateOf(dialog, SecondClaude)!.IsEnabled));
        dialog.Close();

        // Nothing of it is left for the next window.
        dialog = ShowCommands(model);
        await UntilIdle(dialog, () => UpdateOf(dialog, FirstClaude) is not null);
        Assert.True(UpdateOf(dialog, FirstClaude)!.IsEnabled);
        dialog.Close();
    });

    [Fact]
    public void Commands_that_were_found_are_read_out_once() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { Commands = { [Provider.Claude] = [FirstClaude, SecondClaude], [Provider.ChatGpt] = [new(Provider.ChatGpt, @"C:\codex.exe", CommandSource.Unknown)] } };
        var terminal = new TaskCompletionSource();
        backend.Updating = _ => terminal.Task;
        var announced = new List<string>();
        var dialog = ShowCommands(new MainModel(backend, () => AppTests.Now), announced);
        await UntilIdle(dialog, () => announced.Count > 0);
        Assert.Equal(["claude: 2 copies. codex: installed. agy: not installed. kimi: command not found. grok: command not found."], announced);
        PressUpdate(dialog, FirstClaude);
        await UntilIdle(dialog, () => announced.Count > 1);
        terminal.SetResult();
        await UntilIdle(dialog, () => announced.Count > 2);
        Assert.Equal(["Running in a terminal. Close it when it is done.", "Still version 2.1.0. It is the newest, or the update failed."], announced.Skip(1));
        dialog.Close();
    });
}
