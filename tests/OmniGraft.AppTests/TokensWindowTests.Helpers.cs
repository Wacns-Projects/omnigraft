using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// Asking an assistant about a tool, and the files of assistants without an account.
public sealed partial class TokensWindowTests
{
    private static T OffScreen<T>(T window) where T : Window
    {
        (window.Left, window.Top, window.WindowStartupLocation) = (-20_000, 0, WindowStartupLocation.Manual);
        window.Show();
        return window;
    }

    private static async Task<(AskAssistantDialog Dialog, FakeBackend Backend)> Asking(Action<FakeBackend>? before = null, string? onServer = null)
    {
        var backend = new FakeBackend();
        before?.Invoke(backend);
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        var dialog = OffScreen(new AskAssistantDialog(null, model, "Look at it.", onServer));
        await dialog.Shown;
        await Settle(dialog);
        return (dialog, backend);
    }

    [Fact]
    public void An_assistant_is_asked_only_after_an_account_is_chosen_and_the_button_pressed() => OnWindowThread(async () =>
    {
        var (dialog, backend) = await Asking();
        Assert.True(dialog.AccountBox.Items.Count > 1);
        Assert.Equal((-1, false, Visibility.Collapsed), (dialog.AccountBox.SelectedIndex, dialog.Accept.IsEnabled, dialog.ServerBox.Visibility));
        dialog.AccountBox.SelectedIndex = 1;
        dialog.PromptBox.Text = "Look at it twice.";
        Assert.True(dialog.Accept.IsEnabled);
        Assert.Empty(backend.AskedAbout);
        backend.TerminalProblem = new GraftException("No terminal.");
        await dialog.OpenAsync();
        Assert.Equal(("No terminal.", true), (dialog.Status.Text, dialog.Accept.IsEnabled));
        backend.TerminalProblem = null;
        await dialog.OpenAsync();
        Assert.Equal((((AccountRow)dialog.AccountBox.SelectedItem).Name, "Look at it twice."), Assert.Single(backend.AskedAbout));
        Assert.StartsWith("Opened a terminal.", dialog.Status.Text);
        // A second press would open a second one.
        await dialog.OpenAsync();
        Assert.Single(backend.AskedAbout);
        dialog.PromptBox.Text = "";
        Assert.False(dialog.Accept.IsEnabled);
        dialog.Close();
    });

    [Fact]
    public void Without_a_command_that_can_be_asked_the_dialog_says_so() => OnWindowThread(async () =>
    {
        var (dialog, _) = await Asking(b => b.NoHelp.UnionWith(Enum.GetValues<Provider>()));
        Assert.Equal((0, false), (dialog.AccountBox.Items.Count, dialog.Accept.IsEnabled));
        Assert.StartsWith("No account can be asked now.", dialog.NobodyText.Text);
        dialog.Close();
    });

    [Fact]
    public void For_a_server_the_text_speaks_of_ssh_and_keeps_what_was_written() => OnWindowThread(async () =>
    {
        var (dialog, _) = await Asking(onServer: "Look there.");
        dialog.ServerBox.IsChecked = true;
        Assert.Equal("Look there.", dialog.PromptBox.Text);
        dialog.ServerBox.IsChecked = false;
        Assert.Equal("Look at it.", dialog.PromptBox.Text);
        dialog.PromptBox.Text = "My own words.";
        dialog.ServerBox.IsChecked = true;
        Assert.Equal("My own words.\n\n" + ToolHelp.ServerNote, OtherAssistants.Plain(dialog.PromptBox.Text));
        dialog.ServerBox.IsChecked = false;
        Assert.Equal("My own words.", dialog.PromptBox.Text);
        dialog.Close();
    });

    [Fact]
    public void A_finding_of_the_health_check_can_be_asked_about() => OnWindowThread(async () =>
    {
        var offline = WrongClock with { Title = "No internet", Step = new(HealthPlace.Internet, "Look", "Connect.") };
        // Nothing where the assistant could read a key.
        var login = SavedKey with { Title = "Others can read it", Step = new(HealthPlace.ByHand, "", "Protect it."), IsNearKeys = true };
        var own = WrongClock with { Title = "The list of accounts can’t be read", Step = new(HealthPlace.OwnFolder, "Open folder", "Look at the file.") };
        var backend = new FakeBackend { CheckingHealth = (_, _) => Task.FromResult(new HealthResult([WrongClock, offline, SavedKey, login, own, AllFine], 8, 8)) };
        var (window, page, model) = await SettingsOf(backend, p => p.Help);
        var health = page.HelpPart.HealthPart;
        await model.Health.CheckOrStopAsync();
        await Idle(window);
        Window? shown = null;
        health.OpenDialog = d => shown = d;
        var button = Inside<Button>(health).Single(b => b.IsVisible && IsAsk(b));
        Assert.Equal("Ask an assistant: The clock isn’t right", AutomationProperties.GetName(button));
        Press(button);
        var dialog = Assert.IsType<AskAssistantDialog>(shown);
        Assert.Contains("The clock isn’t right. Sign-ins can fail. Open the settings.", dialog.PromptBox.Text);
        await dialog.Shown;
        dialog.Close();
        window.Close();
    });

    [Fact]
    public void A_missing_command_can_be_asked_about() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        backend.Commands[Provider.Antigravity] = [];
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        Window? shown = null;
        var commands = OffScreen(new CommandsDialog(model) { OpenDialog = d => shown = d });
        Button? Its() => Inside<Button>(commands).FirstOrDefault(b => b.IsVisible && AutomationProperties.GetName(b) == "Ask an assistant about agy");
        await UntilIdle(commands, () => Its() is not null);
        Press(Its()!);
        var dialog = Assert.IsType<AskAssistantDialog>(shown);
        Assert.Contains(Commands.InstallLine(Provider.Antigravity), dialog.PromptBox.Text);
        Assert.Equal(Visibility.Visible, dialog.ServerBox.Visibility);
        await dialog.Shown;
        dialog.Close();
        commands.Close();
    });

    private static readonly AssistantFile Agents = new(OtherAssistant.OpenClaw, AssistantFileKind.Work, "AGENTS.md", @"C:\made up"), Mind = new(OtherAssistant.Hermes, AssistantFileKind.Memory, @"memories\MEMORY.md", @"C:\made up too");

    private static async Task<(AssistantFilesDialog Dialog, FakeBackend Backend, List<string> Asked)> FilesOf(params AssistantFolder[] folders)
    {
        var backend = new FakeBackend { OthersHere = folders, AssistantTexts = { ["AGENTS.md"] = "one\ntwo", [Mind.Name] = "a\n§\nb" } };
        var asked = new List<string>();
        var dialog = new AssistantFilesDialog(null, new MainModel(backend, () => AppTests.Now)) { Confirm = q => { asked.Add(q); return false; } };
        OffScreen(dialog);
        await dialog.Shown;
        await Settle(dialog);
        return (dialog, backend, asked);
    }

    [Fact]
    public void A_text_of_an_assistant_is_changed_saved_and_brought_back() => OnWindowThread(async () =>
    {
        var (dialog, backend, asked) = await FilesOf(new(OtherAssistant.OpenClaw, [Agents]), new AssistantFolder(OtherAssistant.Hermes, [Mind]));
        Assert.Equal(("one\ntwo", false, Visibility.Collapsed), (dialog.Words.Text, dialog.Accept.IsEnabled, dialog.EarlierButton.Visibility));
        dialog.Words.Text = "one\r\nthree";
        Assert.True(dialog.Accept.IsEnabled);
        // Neither another assistant nor closing loses it without a question.
        dialog.AssistantBox.SelectedIndex = 1;
        Assert.Equal((0, "one\r\nthree", 1), (dialog.AssistantBox.SelectedIndex, dialog.Words.Text, asked.Count));
        dialog.Close();
        Assert.Equal((true, 2), (dialog.IsVisible, asked.Count));
        await dialog.SaveAsync();
        Assert.Equal(("one\r\nthree", "Saved.", false, Visibility.Visible), (backend.AssistantTexts["AGENTS.md"], dialog.Status.Text, dialog.Accept.IsEnabled, dialog.EarlierButton.Visibility));
        Press(dialog.EarlierButton);
        Assert.Equal(("one\ntwo", true, "one\r\nthree"), (dialog.Words.Text, dialog.Accept.IsEnabled, backend.AssistantTexts["AGENTS.md"]));
        await dialog.SaveAsync();
        dialog.AssistantBox.SelectedIndex = 1;
        await dialog.Shown;
        Assert.Equal(("a\n§\nb", "5 of 2,200 letters"), (dialog.Words.Text, dialog.CountText.Text));
        dialog.Close();
        Assert.Equal((false, 2), (dialog.IsVisible, asked.Count));
    });

    [Fact]
    public void A_change_by_the_assistant_stands_beside_mine_until_I_decide() => OnWindowThread(async () =>
    {
        var (dialog, backend, _) = await FilesOf(new AssistantFolder(OtherAssistant.OpenClaw, [Agents]));
        dialog.Words.Text = "mine";
        backend.AssistantTexts["AGENTS.md"] = "its own";
        await dialog.SaveAsync();
        Assert.Equal(("its own", "mine", "its own", Visibility.Visible, "_Save mine over it"), (backend.AssistantTexts["AGENTS.md"], dialog.Words.Text, dialog.NowBox.Text, dialog.NowPart.Visibility, ((System.Windows.Controls.AccessText)dialog.Accept.Content).Text));
        Assert.Contains("Nothing was saved.", dialog.Status.Text);
        await dialog.SaveAsync();
        Assert.Equal(("mine", "its own", Visibility.Collapsed, "_Save"), (backend.AssistantTexts["AGENTS.md"], backend.AssistantTextsBefore["AGENTS.md"], dialog.NowPart.Visibility, ((System.Windows.Controls.AccessText)dialog.Accept.Content).Text));
        dialog.Close();
    });

    [Fact]
    public void A_file_that_cannot_be_read_can_not_be_saved_either() => OnWindowThread(async () =>
    {
        var (dialog, _, _) = await FilesOf(new(OtherAssistant.OpenClaw, [], "It isn’t sure."), new AssistantFolder(OtherAssistant.Hermes, [Mind]));
        Assert.Equal(("It isn’t sure.", false), (dialog.Status.Text, dialog.FilePart.IsVisible));
        dialog.Close();
        var (other, backend, _) = await FilesOf(new AssistantFolder(OtherAssistant.Hermes, [Mind, Agents]));
        backend.AssistantProblem = new GraftException("It is no text.");
        other.FilesBox.SelectedIndex = 1;
        await other.Shown;
        Assert.Equal(("It is no text.", "", true, false), (other.Status.Text, other.Words.Text, other.Words.IsReadOnly, other.Accept.IsEnabled));
        other.Close();
    });

    [Theory]
    [InlineData(360, 1)] [InlineData(1180, 1)] [InlineData(620, 2.25)]
    public void Tools_and_skills_leads_to_the_files_only_when_such_a_folder_is_here(double width, double scale) => OnWindowThread(() => WithText(scale, async () =>
    {
        foreach (var isHere in new[] { false, true })
        {
            var (_, window) = await OpenFrame(new FakeBackend { OthersHere = isHere ? [new(OtherAssistant.Hermes, [])] : [] }, width);
            var page = (ToolsPage)window.Go(Place.Tools);
            var tools = (ToolsModel)page.DataContext;
            await Until(window, () => tools.HasOthers == isHere && !tools.IsBusy);
            await Settle(window);
            // A low window keeps its room for the list.
            var isLow = scale > 2;
            Assert.Equal(isHere && !isLow, page.OthersButton.IsVisible);
            Assert.Equal(isHere && isLow, page.AddMenu().Items.OfType<MenuItem>().Any(i => (string)i.Header == "_Files and memory of other assistants…"));
            if (isHere && !isLow)
            {
                Assert.Equal("Files and memory of Hermes", AutomationProperties.GetName(page.OthersButton));
                Assert.InRange(page.OthersButton.TransformToAncestor(page.Root).TransformBounds(new(page.OthersButton.RenderSize)).Right, 1, page.Root.ActualWidth + 1);
                Window? shown = null;
                page.OpenDialog = d => shown = d;
                Press(page.OthersButton);
                Assert.IsType<AssistantFilesDialog>(shown).Close();
            }
            window.Close();
        }
    }));
}
