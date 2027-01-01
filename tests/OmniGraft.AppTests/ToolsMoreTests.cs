using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// Skills from the internet, updates, commands that are put together, and sets.
public sealed partial class TokensWindowTests
{
    private static SkillContent Content(string name, string text, bool mayRun = false) => new(new(name, new('0', 40), text.Length, mayRun), Encoding.UTF8.GetBytes(text));
    private static async Task<T> Aside<T>(T dialog) where T : Window
    {
        (dialog.Left, dialog.Top, dialog.WindowStartupLocation) = (-20_000, 0, WindowStartupLocation.Manual);
        dialog.Show();
        await Settle(dialog);
        return dialog;
    }

    [Fact]
    public void A_skill_from_the_internet_is_added_only_after_its_files_were_shown() => OnWindowThread(async () =>
    {
        var (backend, _, tools, _, added) = await ReadTools();
        var from = new SkillRepository("ada", "tools", "HEAD", new('a', 40));
        IReadOnlyList<SkillContent> files = [Content("SKILL.md", "Do it"), Content("go", "#!/bin/sh"), new(new("a.bin", "", 1, false), [0])];
        backend.SkillPlaces = [new("ada/tools", "Tools", 5)];
        backend.SkillsThere = new(from, [new(from, "a/made", "made", [.. files.Select(f => f.File)], null), new(from, "b/odd", "odd", [], "It has a link.")]);
        backend.SkillFiles = files;
        var dialog = await Aside(new SkillFinderDialog(null, tools));
        Assert.Empty(backend.SkillsAsked);
        dialog.WordsBox.Text = "pdf forms";
        await dialog.LookAsync();
        dialog.OpenButton.RaiseEvent(new(ButtonBase.ClickEvent));
        await Until(dialog, () => dialog.SkillsList.Items.Count == 2 && dialog.InsideButton.IsEnabled);
        dialog.SkillsList.SelectedIndex = 1;
        Assert.False(dialog.InsideButton.IsEnabled);
        dialog.SkillsList.SelectedIndex = 0;
        Assert.Equal((false, false), (dialog.Accept.IsEnabled, dialog.Caution.IsVisible));
        await dialog.ShowInsideAsync();
        await Settle(dialog);
        Assert.Equal((true, true, "Do it"), (dialog.Accept.IsEnabled, dialog.Caution.IsVisible, dialog.FileText.Text));
        // By what is in it, as its name says nothing.
        Assert.StartsWith("1 of its files can run", dialog.Caution.Text);
        dialog.FilesList.SelectedIndex = 2;
        Assert.Contains("isn’t a text", dialog.FileText.Text);
        // Another one hasn't been seen.
        dialog.SkillsList.SelectedIndex = 1;
        Assert.False(dialog.Accept.IsEnabled);
        dialog.SkillsList.SelectedIndex = 0;
        await dialog.ShowInsideAsync();
        dialog.ToBox.SelectedItem = added;
        backend.ToolProblem = new GraftException("It is open.");
        await dialog.AddAsync();
        Assert.Equal(("It is open.", true), (dialog.Status.Text, dialog.Accept.IsEnabled));
        backend.ToolProblem = null;
        await dialog.AddAsync();
        Assert.Contains("has it now: made", dialog.Status.Text);
        Assert.False(dialog.Accept.IsEnabled);
        Assert.Contains("From ada/tools on GitHub", tools.Rows.Single(r => r.Name == "made").Places[0].State);
        Assert.Equal(["find pdf forms", "list ada/tools", "download made", "download made"], backend.SkillsAsked);
        // An address needs no search.
        dialog.WordsBox.Text = "ada/tools";
        await dialog.LookAsync();
        Assert.Equal(("list ada/tools", false), (backend.SkillsAsked[^1], dialog.PlacesPart.IsVisible));
        dialog.Close();
    });

    [Fact]
    public void A_newer_skill_is_shown_before_it_is_taken() => OnWindowThread(async () =>
    {
        var (backend, _, tools, _, added) = await ReadTools();
        backend.Tools[added.Account.Name].Add(Made(ToolKind.Skill, "made") with { From = "ada/tools" });
        await tools.ReadAsync();
        ToolPlace Its(string name) => tools.Rows.Single(r => r.Name == name).Places.First(p => p.Row == added);
        Assert.Equal((true, false), (Its("made").CanLook, Its("tidy").CanLook));
        var place = Its("made");
        Assert.Null(await tools.LookAsync(place));
        Assert.Equal("There is no newer version.", place.Answer);
        backend.NewerSkill = new(new("", "ada", "tools", "a/made", "HEAD", "", new Dictionary<string, string>()), [new("SKILL.md", SkillChangeKind.Changed, false, "One"u8.ToArray(), "Two"u8.ToArray()), new("b.py", SkillChangeKind.New, true, null, "x"u8.ToArray())]);
        var dialog = await Aside(new SkillUpdateDialog(null, tools, place, (await tools.LookAsync(place))!));
        Assert.Equal("- One\n+ Two", dialog.ChangeText.Text.ReplaceLineEndings("\n"));
        Assert.Contains("can run as a program", dialog.ChangesList.Items[1]!.ToString());
        Assert.DoesNotContain("update made", backend.SkillsAsked);
        await dialog.UpdateAsync();
        Assert.Equal(("update made", false), (backend.SkillsAsked[^1], dialog.Accept.IsEnabled));
        Assert.StartsWith("Updated.", Its("made").Answer);
        dialog.Close();
    });

    [Fact]
    public void An_update_of_a_plugin_asks_first_and_holds_a_restart_back() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var (model, window) = await OpenFrame(backend, 1180);
        var added = model.AllRows.First(r => r.Provider == Provider.Claude && ToolShelf.CanChange(r.Account));
        foreach (var row in model.AllRows) backend.Tools[row.Account.Name] = [];
        backend.Tools[added.Account.Name] = [new(ToolKind.Plugin, "tidy", "shop", "")];
        var page = (ToolsPage)window.Go(Place.Tools);
        var tools = (ToolsModel)page.DataContext;
        await Until(window, () => tools.Rows.Count > 0);
        await Settle(window);
        var asked = "";
        page.Confirm = text => { asked = text; return false; };
        Button Its() => Inside<Button>(page.Places).Single(b => b.IsVisible && (string)b.Content == "Update…");
        Its().RaiseEvent(new(ButtonBase.ClickEvent));
        Assert.Contains("run with your rights", asked);
        Assert.Empty(backend.SkillsAsked);
        page.Confirm = _ => true;
        backend.PluginRuns = new();
        Assert.False(model.IsAtWork);
        Its().RaiseEvent(new(ButtonBase.ClickEvent));
        Assert.True(model.IsAtWork);
        backend.PluginRuns.SetResult("newest already");
        await Until(window, () => tools.Rows[0].Places.Any(p => p.Answer.EndsWith("The app said: newest already", StringComparison.Ordinal)));
        Assert.False(model.IsAtWork);

        var menu = page.AddMenu();
        Assert.Equal(["_Tool, skill, command or hook…", "_Skill from the internet…", "Several _commands as one…", "Sa_ved sets…"], menu.Items.OfType<MenuItem>().Select(i => i.Header));
        // There is no command to put together.
        Assert.Equal([true, true, false, true], menu.Items.OfType<MenuItem>().Select(i => i.IsEnabled));
        window.Close();
    });

    [Fact]
    public void Commands_are_put_together_in_the_chosen_order() => OnWindowThread(async () =>
    {
        var (backend, _, tools, _, _) = await ReadTools();
        var to = tools.Receivers(ToolKind.Command)[0];
        backend.Tools[to.Account.Name] = [Made(ToolKind.Command, "one"), Made(ToolKind.Command, "two")];
        await tools.ReadAsync();
        var dialog = await Aside(new CombineDialog(null, tools));
        dialog.ToBox.SelectedItem = to;
        foreach (var name in new[] { "one", "two", "one" }) { dialog.PartBox.SelectedItem = dialog.PartBox.Items.Cast<PromptPart>().First(p => p.Tool.Name == name); dialog.Take(); }
        dialog.Move(dialog.Taken[0], -1);
        dialog.Move(dialog.Taken[1], -1);
        await dialog.Shown;
        Assert.Equal("two + one + one", dialog.Preview.Text);
        Assert.Contains("model", dialog.LeftOutText.Text);
        Assert.False(dialog.Accept.IsEnabled);
        (dialog.NameBox.Text, dialog.WhatBox.Text) = ("all", "Does all");
        Assert.True(dialog.Accept.IsEnabled);
        await dialog.AddAsync();
        Assert.Contains("has it now: all", dialog.Status.Text);
        Assert.Empty(dialog.Taken);
        Assert.Contains(backend.Tools[to.Account.Name], t => t is { Name: "all", What: "two + one + one" });
        dialog.Close();
    });

    [Fact]
    public void A_set_is_saved_given_and_deleted() => OnWindowThread(async () =>
    {
        var (backend, _, tools, _, added) = await ReadTools();
        var dialog = await Aside(new ToolSetsDialog(null, tools));
        Assert.Equal((false, true), (dialog.SetsPart.IsVisible, dialog.NothingText.IsVisible));
        dialog.FromBox.SelectedItem = added;
        var choices = (IReadOnlyList<ToolChoice>)dialog.Choices.ItemsSource;
        Assert.Equal(["files", "tidy"], choices.Select(c => c.Tool.Name).Order());
        foreach (var one in choices) one.IsChosen = true;
        dialog.NameBox.Text = "Mine";
        Assert.True(dialog.SaveButton.IsEnabled);
        await dialog.SaveAsync();
        Assert.Contains("files", dialog.Status.Text);
        await Settle(dialog);
        Assert.Equal((true, 1), (dialog.SetsPart.IsVisible, dialog.SetsList.Items.Count));
        Assert.Contains("Skills: tidy", dialog.PartsText.Text);
        dialog.ToBox.SelectedItem = added;
        await dialog.GiveAsync();
        Assert.Contains("has it now: tidy", dialog.Status.Text);
        Assert.Contains("already: old", dialog.Status.Text);
        dialog.Confirm = _ => false;
        await dialog.DeleteAsync();
        Assert.Single(backend.SetsKept);
        dialog.Confirm = _ => true;
        await dialog.DeleteAsync();
        Assert.Empty(backend.SetsKept);
        dialog.Close();
    });

    [Theory]
    [InlineData(1)]
    [InlineData(2.25)]
    public void The_dialogs_for_tools_keep_their_buttons_in_sight(double scale) => OnWindowThread(() => WithText(scale, async () =>
    {
        var model = new MainModel(new DemoBackend(), () => AppTests.Now);
        await model.LoadAsync();
        var tools = new ToolsModel(model);
        await tools.ReadAsync();
        var place = tools.Rows.SelectMany(r => r.Places).First(p => p.CanLook);
        var finder = new SkillFinderDialog(null, tools);
        await finder.ListAsync("example/skills");
        finder.SkillsList.SelectedIndex = 1;
        await finder.ShowInsideAsync();
        foreach (var dialog in new Window[] { finder, new SkillUpdateDialog(null, tools, place, (await tools.LookAsync(place))!), new CombineDialog(null, tools), new ToolSetsDialog(null, tools) })
        {
            await Aside(dialog);
            var root = (FrameworkElement)dialog.Content;
            Assert.True(dialog.ActualHeight <= SystemParameters.WorkArea.Height + 1);
            foreach (var button in Inside<Button>(root).Where(b => b.IsVisible))
            {
                var at = button.TransformToAncestor(root).TransformBounds(new(button.RenderSize));
                Assert.True(at.Left >= 0 && at.Right <= root.ActualWidth + 1, $"{dialog.Title}, {button.Content}: {at}, {root.ActualWidth}");
            }
            dialog.Close();
        }
    }));
}
