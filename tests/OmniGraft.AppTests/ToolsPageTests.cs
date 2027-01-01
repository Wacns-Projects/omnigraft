using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// In the same class as the other windows, as they all set the text size.
public sealed partial class TokensWindowTests
{
    private static Tool Made(ToolKind kind, string name, bool? on = null) => new(kind, name, "does something", @"C:\nowhere\" + name) { IsOn = on };

    private static async Task<(FakeBackend Backend, MainModel Model, ToolsModel Tools, AccountRow Usual, AccountRow Added)> ReadTools()
    {
        var backend = new FakeBackend();
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        var usual = model.AllRows.First(r => r.Account is { IsDefault: true, Provider: Provider.Claude });
        var added = model.AllRows.First(r => ToolShelf.CanChange(r.Account));
        backend.Tools[usual.Account.Name] = [];
        foreach (var row in model.AllRows) backend.Tools[row.Account.Name] = [];
        // Accounts of other apps can have the same name, so those of the added one count.
        backend.Tools[added.Account.Name] = [Made(ToolKind.Skill, "tidy", true), Made(ToolKind.Server, "files", true) with { Hands = ["FILES_KEY"], MayHoldKeys = true }, Made(ToolKind.Hook, "Stop")];
        var tools = new ToolsModel(model);
        await tools.ReadAsync();
        return (backend, model, tools, usual, added);
    }

    [Fact]
    public void Tools_are_grouped_found_and_say_which_accounts_have_them() => OnWindowThread(async () =>
    {
        var (_, _, tools, _, added) = await ReadTools();
        Assert.Equal(["files", "tidy", "Stop"], tools.Rows.Select(r => r.Name));
        Assert.All(tools.Rows, r => Assert.True(r is { IsFirst: true, IsLast: true, Heading.Length: > 0 }));
        Assert.Equal("files", tools.Selected!.Name);
        Assert.Contains("FILES_KEY", tools.Selected.Hands);
        tools.Search = "TID";
        Assert.Equal(("tidy", "tidy"), (Assert.Single(tools.Rows).Name, tools.Selected!.Name));
        tools.Search = "nothing like it";
        Assert.Equal((null, false), (tools.Selected, tools.HasPane));
        Assert.StartsWith("Nothing fits", tools.EmptyText);
        tools.Search = "";
        tools.Kind = nameof(ToolKind.Hook);
        Assert.Equal("Stop", Assert.Single(tools.Rows).Name);
        tools.Kind = "";
        tools.Account = Figures.KeyOf(added.Account);
        Assert.Equal(3, tools.Rows.Count);
    });

    [Fact]
    public void A_tool_that_was_removed_can_be_put_back_and_a_problem_changes_nothing() => OnWindowThread(async () =>
    {
        var (backend, _, tools, _, added) = await ReadTools();
        ToolPlace Its() => tools.Rows.Single(r => r.Name == "files").Places.Single(p => p.Row == added);
        if (!Its().CanRemove) return;
        await tools.RemoveAsync(Its());
        Assert.DoesNotContain(tools.Rows, r => r.Name == "files");
        Assert.True(tools.CanPutBack);
        Assert.Contains("files", tools.Answer);
        // It is nowhere else, so a problem or another look doesn't lose it.
        backend.ToolProblem = new GraftException("It is open.");
        await tools.PutBackAsync();
        Assert.Equal((true, "It is open."), (tools.CanPutBack, tools.Answer));
        backend.ToolProblem = null;
        await tools.ReadAsync();
        tools.NamesChanged();
        Assert.Equal((true, "It was removed."), (tools.CanPutBack, tools.Answer));
        await tools.PutBackAsync();
        Assert.Equal((false, "“files” is back."), (tools.CanPutBack, tools.Answer));
        backend.ToolProblem = new GraftException("It is open.");
        var place = Its();
        await tools.RemoveAsync(place);
        Assert.Equal("It is open.", place.Answer);
        Assert.Contains(tools.Rows, r => r.Name == "files");
    });

    [Theory]
    [InlineData(360, 1)]
    [InlineData(1180, 1)]
    [InlineData(620, 2.25)]
    public void The_page_of_tools_opens_with_every_button_in_sight(double width, double scale) => OnWindowThread(() => WithText(scale, async () =>
    {
        var (model, window) = await OpenFrame(new DemoBackend(), width);
        var page = (ToolsPage)window.Go(Place.Tools);
        var tools = (ToolsModel)page.DataContext;
        await Until(window, () => tools.Rows.Count > 0);
        await Settle(window);
        Assert.True(page.List.ActualHeight >= 60, $"{page.List.ActualHeight}");
        foreach (var button in Inside<Button>(page.Pane).Append(page.CopyButton).Append(page.AddButton).Where(b => b.IsVisible))
        {
            var at = button.TransformToAncestor(page.Root).TransformBounds(new(button.RenderSize));
            Assert.True(at.Left >= 0 && at.Right <= page.Root.ActualWidth + 1, $"{button.Content}: {at}, {page.Root.ActualWidth}");
        }
        // Removing asks first.
        tools.Selected = tools.Rows.First(r => r.Places.Any(p => p.CanRemove));
        await Settle(window);
        var asked = "";
        page.Confirm = text => { asked = text; return false; };
        var before = tools.Rows.Count;
        Inside<Button>(page.Places).First(b => b.IsVisible && (string)b.Content == "Remove…").RaiseEvent(new(ButtonBase.ClickEvent));
        await Settle(window);
        Assert.Equal((true, before), (asked.Contains(tools.Selected!.Name), tools.Rows.Count));
        window.Close();
    }));

    [Fact]
    public void A_tool_is_tested_and_a_new_one_added_with_the_answer_beside_it() => OnWindowThread(async () =>
    {
        var (backend, _, tools, _, added) = await ReadTools();
        var place = tools.Rows.Single(r => r.Name == "files").Places.First(p => p.Row == added);
        await tools.TestAsync(place);
        Assert.Equal("It works and offers 2 tools: one, two", place.Answer);
        var dialog = new AddToolDialog(null, tools) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, AskFolder = () => @"C:\nowhere\added" };
        dialog.Show();
        await Settle(dialog);
        var folder = dialog.KindBox.Items.Cast<object>().First(c => c.ToString() == "Skill from a folder");
        dialog.KindBox.SelectedItem = folder;
        dialog.ToBox.SelectedItem = added;
        Assert.False(dialog.Accept.IsEnabled);
        dialog.FolderButton.RaiseEvent(new(ButtonBase.ClickEvent));
        Assert.True(dialog.Accept.IsEnabled);
        backend.ToolProblem = new GraftException("It is open.");
        await dialog.AddAsync();
        // What was chosen stays for another try.
        Assert.Equal(("It is open.", true), (dialog.Status.Text, dialog.Accept.IsEnabled));
        backend.ToolProblem = null;
        await dialog.AddAsync();
        Assert.Contains("has it now", dialog.Status.Text);
        Assert.False(dialog.Accept.IsEnabled);
        Assert.Contains(tools.Rows, r => r.Name == "added");
        dialog.Close();
    });

    [Fact]
    public void What_may_have_a_key_in_it_is_copied_only_when_it_is_ticked() => OnWindowThread(async () =>
    {
        var model = new MainModel(new DemoBackend(), () => AppTests.Now);
        await model.LoadAsync();
        var tools = new ToolsModel(model);
        await tools.ReadAsync();
        var (from, to) = tools.CopySources.SelectMany(f => tools.CopyTargets(f).Select(t => (f, t))).First(p => tools.Missing(p.f, p.t) is var its && its.Any(t => t.MayHoldKeys) && its.Any(t => !t.MayHoldKeys));
        var dialog = new CopyToolsDialog(null, tools, from, null) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
        dialog.Show();
        dialog.ToBox.SelectedItem = to;
        await Settle(dialog);
        var choices = (IReadOnlyList<ToolChoice>)dialog.Choices.ItemsSource;
        Assert.All(choices, c => Assert.Equal(!c.Tool.MayHoldKeys, c.IsChosen));
        await dialog.CopyAsync();
        Assert.All(tools.Missing(from, to), t => Assert.True(t.MayHoldKeys));
        Assert.Contains("copied to", dialog.Status.Text);
        Assert.False(dialog.Accept.IsEnabled);
        dialog.Close();
    });

    [Fact]
    public void A_hook_starts_from_an_example_of_its_app() => OnWindowThread(async () =>
    {
        var (backend, _, tools, _, _) = await ReadTools();
        var dialog = new AddToolDialog(null, tools) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
        dialog.Show();
        await Settle(dialog);
        dialog.KindBox.SelectedItem = dialog.KindBox.Items.Cast<object>().First(c => c.ToString()!.StartsWith("Hook", StringComparison.Ordinal));
        dialog.ToBox.SelectedItem = dialog.ToBox.Items.Cast<AccountRow>().First(r => r.Provider == Provider.Claude);
        await Settle(dialog);
        Assert.False(dialog.Accept.IsEnabled);
        Assert.False(dialog.ToolsPart.IsVisible);
        dialog.ExampleBox.SelectedIndex = dialog.ExampleBox.Items.Count - 1;
        await Settle(dialog);
        Assert.Equal((true, true, "Edit|Write"), (dialog.Accept.IsEnabled, dialog.ToolsPart.IsVisible, dialog.ToolsBox.Text));
        await dialog.AddAsync();
        Assert.Contains(backend.Tools[((AccountRow)dialog.ToBox.SelectedItem).Account.Name], t => t is { Kind: ToolKind.Hook, Name: "PostToolUse" });
        Assert.Contains("has it now", dialog.Status.Text);
        dialog.Close();
    });
}
