using System.Windows;
using System.Windows.Controls;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// In the same class as the other windows, as they all set the text size.
public sealed partial class TokensWindowTests
{
    private static async Task<(FakeBackend Backend, ProjectsModel Projects, AccountRow Added)> ReadProjects()
    {
        var backend = new FakeBackend();
        backend.Chats.Add(Provider.Claude);
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        var added = model.AllRows.First(r => r is { OpensApart: true, Provider: Provider.Claude });
        backend.Conversations[added.Account.Name] = new([
            new(added.Account, "1", "1.jsonl", "one", @"X:\shop", AppTests.Now.AddDays(-1)), new(added.Account, "2", "2.jsonl", "two", @"X:\shop\.claude\worktrees\a", AppTests.Now.AddDays(-2)),
            new(added.Account, "3", "3.jsonl", "three", @"X:\gone", AppTests.Now.AddDays(-3)),
        ], 0);
        var projects = new ProjectsModel(model);
        await projects.ReadAsync();
        return (backend, projects, added);
    }

    [Fact]
    public void Projects_come_from_conversations_and_one_that_is_gone_gets_its_new_place() => OnWindowThread(async () =>
    {
        var (_, projects, added) = await ReadProjects();
        Assert.Equal(["shop", "gone"], projects.Rows.Select(r => r.Name));
        Assert.Equal(("2 conversations", true, true), (projects.Rows[0].Count, projects.Rows[0].IsThere, projects.CanEdit));
        Assert.Same(added, Assert.Single(projects.Rows[0].Places).Row);
        projects.Show = ProjectsModel.Missing;
        Assert.Equal(("gone", false), (Assert.Single(projects.Rows).Name, projects.CanOpen));
        await projects.MoveAsync(@"X:\found");
        Assert.Empty(projects.Rows);
        projects.Show = ProjectsModel.All;
        var row = projects.Rows.Single(r => r.Name == "found");
        Assert.Equal(("1 conversation", true), (row.Count, row.IsThere));
    });

    [Fact]
    public void A_project_is_named_grouped_hidden_and_opened_with_the_answer_beside_it() => OnWindowThread(async () =>
    {
        var (backend, projects, _) = await ReadProjects();
        Assert.Null(await projects.SaveAsync(projects.Rows[1], " Old ", "Clients", AccountMarks.Teal, pinned: false));
        Assert.Equal([("Old", "Clients"), ("shop", "Other folders")], projects.Rows.Select(r => (r.Name, r.Heading)));
        projects.Search = "client";
        Assert.Equal("Old", Assert.Single(projects.Rows).Name);
        projects.Search = "shop";
        await projects.OpenEditorAsync();
        Assert.Equal((@"X:\code.exe X:\shop", "Opened in Code."), (Assert.Single(backend.ProjectsOpened), projects.Answer));
        await projects.ChooseEditorAsync(@"X:\rider.exe");
        Assert.Equal(("Open in Rider", "Saved for all folders."), (projects.EditorWord, projects.Answer));
        await projects.ChooseEditorAsync("notes.txt");
        Assert.Equal("Open in Rider", projects.EditorWord);
        Assert.Contains(".exe", projects.Answer);
        await projects.HideAsync();
        Assert.Empty(projects.Rows);
        projects.Show = ProjectsModel.Hidden;
        Assert.Equal("Show in the list again", projects.Selected!.HideWord);
        await projects.AddAsync(@"X:\shop");
        Assert.Equal((ProjectsModel.All, "shop"), (projects.Show, projects.Selected!.Name));
        await projects.AddAsync(@"X:\gone too");
        Assert.Contains("isn’t there any more", projects.Answer);
        backend.BookProblem = new GraftException("It can’t be read.");
        Assert.Equal("It can’t be read.", await projects.SaveAsync(projects.Rows[0], "x", "", null, true));
        await projects.ReadAsync();
        Assert.Equal(("It can’t be read.", true), (projects.Problem, projects.Rows.Count > 0));
    });

    [Fact]
    public void An_account_is_tied_to_a_project_and_let_go_again() => OnWindowThread(async () =>
    {
        var (backend, projects, added) = await ReadProjects();
        ProjectPlace Its() => projects.Rows.Single(r => r.Name == "shop").Places.Single(p => p.Row == added);
        await projects.TieAsync(Its());
        Assert.Equal((@"X:\shop", true, "Untie"), (Assert.Single(backend.Tied).Folder, Its().IsTied, Its().TieWord));
        await projects.TieAsync(Its());
        Assert.Equal((0, false), (backend.Tied.Count, Its().IsTied));
    });

    [Theory]
    [InlineData(360, 1)]
    [InlineData(1180, 1)]
    [InlineData(620, 2.25)]
    public void The_page_of_projects_opens_with_every_button_in_sight(double width, double scale) => OnWindowThread(() => WithText(scale, async () =>
    {
        var (_, window) = await OpenFrame(new DemoBackend(), width);
        var page = (ProjectsPage)window.Go(Place.Projects);
        var projects = (ProjectsModel)page.DataContext;
        await Until(window, () => projects.Rows.Count > 0);
        await Settle(window);
        Assert.True(page.List.ActualHeight >= 60, $"{page.List.ActualHeight}");
        foreach (var button in Inside<Button>(page.Pane).Append(page.AddButton).Where(b => b.IsVisible))
        {
            var at = button.TransformToAncestor(page.Root).TransformBounds(new(button.RenderSize));
            Assert.True(at.Left >= 0 && at.Right <= page.Root.ActualWidth + 1, $"{button.Content}: {at}, {page.Root.ActualWidth}");
        }
        Assert.Equal(projects.EditorFile, page.EditorBox.SelectedValue);
        window.Close();
    }));
}
