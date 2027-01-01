using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using OmniGraft.App;
using Xunit;

namespace OmniGraft.AppTests;

/// What a review of the redesign found in the subscriptions, the panel by the clock and the settings.
public sealed partial class TokensWindowTests
{
    private static async Task<(PageWindow Window, SubscriptionsPage Page, MainModel Model)> OpenPlans(double width = 1000)
    {
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        var page = new SubscriptionsPage(model);
        var window = new PageWindow(page) { Left = -20_000, Top = 0, Width = width * TextSize.Scale, Height = 760, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false };
        window.Show();
        await Idle(window);
        return (window, page, model);
    }

    private static Rect PlaceIn(FrameworkElement part, Visual whole) => part.TransformToAncestor(whole).TransformBounds(new(part.RenderSize));
    private static void Press(Button button) => button.RaiseEvent(new(ButtonBase.ClickEvent));

    [Fact]
    public void The_choices_for_the_icon_follow_the_accounts() => OnWindowThread(async () =>
    {
        var (window, page, model) = await Settings();
        var row = model.Rows.First(r => r.Name == "work");
        model.TrayShows = MainModel.Key(row.Account);
        page.Visibility = Visibility.Collapsed;
        Assert.Null(await model.RenameAsync(row, "office"));
        page.Visibility = Visibility.Visible;
        await Idle(window);
        Assert.Equal(model.TrayChoices, page.TrayChoice.Items.Cast<Choice<string>>());
        Assert.Contains(page.TrayChoice.Items.Cast<Choice<string>>(), c => c.Value.EndsWith("office"));
        Assert.Equal(MainModel.Key(row.Account), model.TrayShows);
        Assert.Equal(model.TrayShows, page.TrayChoice.SelectedValue);
        window.Close();
    });

    [Fact]
    public void Old_answers_are_gone_when_the_person_comes_back() => OnWindowThread(async () =>
    {
        var (window, page, _) = await OpenPlans();
        async Task LeaveAndComeBack(PageWindow of, AppPage which)
        {
            which.Visibility = Visibility.Collapsed;
            await Idle(of);
            which.Visibility = Visibility.Visible;
            await Idle(of);
        }
        page.OpenDialog = _ => "Mine";
        Press(page.AddButton);
        Assert.Equal("Added “Mine”.", page.Status.Text);
        await LeaveAndComeBack(window, page);
        Assert.Equal("", page.Status.Text);
        Press(Inside<Button>(page.List).First(b => b.Name == "EditButton"));
        Assert.Contains(page.List.Items.Cast<SubscriptionLine>(), l => l.Answer == "Saved.");
        await LeaveAndComeBack(window, page);
        Assert.All(page.List.Items.Cast<SubscriptionLine>(), l => Assert.Equal("", l.Answer));
        window.Close();

        var (other, settings, _) = await Settings();
        settings.Choose(settings.Help);
        await Idle(other);
        settings.HelpPart.LogProblem.Text = "The log couldn’t be opened.";
        await LeaveAndComeBack(other, settings);
        Assert.Equal("", settings.HelpPart.LogProblem.Text);
        // Nor one that came while another category was open.
        settings.Choose(settings.Limits);
        await Idle(other);
        settings.HelpPart.LogProblem.Text = "The log couldn’t be opened.";
        settings.Choose(settings.Help);
        await Idle(other);
        Assert.Equal("", settings.HelpPart.LogProblem.Text);
        other.Close();
    });

    [Theory]
    [InlineData(360, 1)]
    [InlineData(450, 1)]
    [InlineData(700, 1)]
    [InlineData(360, 2.25)]
    public void The_title_stays_whole_beside_what_came_of_a_change(double width, double scale) => OnWindowThread(() => WithText(scale, async () =>
    {
        var (window, page, _) = await OpenPlans(width);
        page.OpenDialog = _ => "A plan with quite a long name";
        Press(page.AddButton);
        await Idle(window);
        var title = Inside<TextBlock>(page.Root).First(t => t.Text == "Subscriptions");
        var whole = new TextBlock { Text = title.Text, FontSize = title.FontSize, FontWeight = title.FontWeight, FontFamily = title.FontFamily };
        whole.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
        Assert.InRange(title.ActualWidth, whole.DesiredSize.Width - 1, double.PositiveInfinity);
        Assert.True(page.Status.IsVisible);
        Assert.False(IsCut(page.Status));
        foreach (var part in new FrameworkElement[] { title, page.Status, page.AddButton }) Assert.InRange(PlaceIn(part, page.Root).Right, 1, page.Root.ActualWidth + 0.5);
        Assert.False(PlaceIn(title, page.Root).IntersectsWith(PlaceIn(page.Status, page.Root)));
        window.Close();
    }));

    [Fact]
    public void Subscriptions_follow_the_persons_own_order_of_apps() => OnWindowThread(async () =>
    {
        var (window, page, model) = await OpenPlans();
        List<string> Headings() => page.List.Items.Cast<SubscriptionLine>().Select(l => l.Heading).Where(h => h.Length > 0).ToList();
        Assert.Equal(["Claude", "ChatGPT", "No account"], Headings());
        model.MoveApp(OmniGraft.Core.Provider.ChatGpt, up: true);
        await Idle(window);
        Assert.Equal(["ChatGPT", "Claude", "No account"], Headings());
        window.Close();
    });

    [Theory]
    [InlineData(1000)]
    [InlineData(450)]
    public void The_mark_of_the_chosen_month_does_not_run_into_the_highest_amounts(double width) => OnWindowThread(async () =>
    {
        var (window, page, _) = await OpenPlans(width);
        // The tests run without the theme, so the colour of the mark is theirs.
        var colour = new SolidColorBrush(Colors.Red);
        window.Resources["SubtleFillColorSecondaryBrush"] = colour;
        // Which month is chosen at first depends on the day.
        page.Months.SelectedIndex = 1;
        await Idle(window);
        var highest = Inside<TextBlock>(page.Months).Where(t => t.Text.StartsWith("Highest")).Select(t => PlaceIn(t, page.Months)).ToList();
        Assert.True(highest.Count >= 2);
        var item = (ListBoxItem)page.Months.ItemContainerGenerator.ContainerFromIndex(1);
        Assert.True(item.IsSelected);
        var marks = Inside<Border>(item).Where(b => b.Background == colour && b.ActualHeight > 0).Select(b => PlaceIn(b, page.Months)).ToList();
        Assert.NotEmpty(marks);
        Assert.All(marks, m => Assert.DoesNotContain(highest, h => Rect.Intersect(m, h) is { IsEmpty: false, Width: > 0.5, Height: > 0.5 }));
        window.Close();
    });

    [Theory]
    [InlineData(1)]
    [InlineData(2.25)]
    public void The_panel_shows_every_limit_without_a_mouse(double scale) => OnWindowThread(() => WithText(scale, async () =>
    {
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        await model.RefreshAsync();
        // The panel itself would move to the clock, on the screen of whoever runs this.
        var panel = new TrayPanel(model, () => { });
        var (root, content) = ((FrameworkElement)panel.FindName("Root"), panel.Content);
        panel.Content = null;
        var host = new Window { Left = -20_000, Top = 0, Width = panel.Width, Resources = panel.Resources, DataContext = model, Content = content, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
        host.Show();
        await Idle(host);
        Assert.Contains(model.Rows, r => r.Limits.Count > 2);
        foreach (var row in model.Rows.Where(r => r.ShowsInPanel))
        {
            var texts = Inside<TextBlock>(root).Where(t => t.IsVisible && t.DataContext is LimitRow limit && row.Limits.Contains(limit) && IsOf(t, row)).ToList();
            var names = texts.Where(t => t.Text == ((LimitRow)t.DataContext).Name).ToList();
            Assert.Equal(row.Limits.Select(l => l.Name).Order(), names.Select(t => t.Text).Order());
            if (row.Limits.Count == 0) continue;
            // The one that runs out first is on top.
            Assert.Equal(row.Tightest!.Name, names.MinBy(t => PlaceIn(t, root).Top)!.Text);
            foreach (var limit in row.Limits)
            {
                var its = texts.Where(t => limit.Equals(t.DataContext)).ToList();
                Assert.Contains(its, t => t.Text == limit.LeftText);
                if (limit.Resets.Length > 0) Assert.Contains(its, t => t.Text == limit.Resets);
                Assert.All(its, t => Assert.False(IsCut(t), t.Text));
            }
        }
        host.Close();

        static bool IsOf(DependencyObject part, AccountRow row)
        {
            for (var at = part; at is not null; at = VisualTreeHelper.GetParent(at)) if (at is FrameworkElement { DataContext: AccountRow of }) return of == row;
            return false;
        }
    }));
}
