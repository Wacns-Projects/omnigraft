using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using OmniGraft.App;
using Xunit;
using Forms = System.Windows.Forms;

namespace OmniGraft.AppTests;

/// The rings at the top and the bottom edge, their sizes, and rings without figures.
public sealed partial class TokensWindowTests
{
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 1)]
    [InlineData(true, 2.25)]
    public void Edge_panel_at_the_top_or_bottom_has_its_rings_side_by_side(bool isBottom, double scale) => OnWindowThread(() => WithText(scale, async () =>
    {
        var model = await AtEdge(form: isBottom ? MiniForm.BottomEdge : MiniForm.TopEdge);
        await WithEdge(model, async window =>
        {
            var (area, at) = (Forms.Screen.PrimaryScreen!.WorkingArea, At(window));
            Assert.Equal(isBottom ? area.Bottom : area.Top, isBottom ? at.Bottom : at.Top);
            Assert.True(at.Left >= area.Left && at.Right <= area.Right, $"{at} in {area}");
            Assert.InRange((at.Left + at.Right) / 2.0, area.Left + area.Width / 2.0 - 2, area.Left + area.Width / 2.0 + 2);
            var places = Enumerable.Range(0, window.Lines.Count).Select(i => window.CellAt(i)!.PointToScreen(new(0, 0))).ToList();
            Assert.All(places, p => Assert.Equal(places[0].Y, p.Y, 1.0));
            Assert.Equal(places.Select(p => p.X).Order(), places.Select(p => p.X));
            Assert.Equal(places.Count, places.Select(p => p.X).Distinct().Count());

            var (details, card) = (DetailsOf(window), Part<Border>(window, "Card"));
            window.ShowDetails(window.CellAt(0)!);
            await Settle(window);
            Assert.Equal((true, isBottom ? PlacementMode.Top : PlacementMode.Bottom), (details.IsOpen, details.Placement));
            // Beside the panel and not over it.
            var (top, height) = (card.PointToScreen(new(0, 0)).Y, card.PointToScreen(new(0, card.ActualHeight)).Y);
            if (isBottom) Assert.True(height <= at.Top + 1, $"{height} over {at}"); else Assert.True(top >= at.Bottom - 1, $"{top} over {at}");

            // Back to the side, below each other.
            model.MiniForm = MiniForm.LeftEdge;
            await Settle(window);
            Assert.False(details.IsOpen);
            var tall = Enumerable.Range(0, 2).Select(i => window.CellAt(i)!.PointToScreen(new(0, 0))).ToList();
            Assert.True(tall[1].Y > tall[0].Y);
            Assert.Equal(tall[0].X, tall[1].X, 1.0);
            Assert.Equal(area.Left, At(window).Left);
        });
    }));

    [Fact]
    public void Edge_panel_at_the_top_scrolls_to_the_side_and_says_what_is_left_out() => OnWindowThread(async () =>
    {
        var model = await AtEdge(form: MiniForm.TopEdge);
        await WithEdge(model, async window =>
        {
            var screen = ScreenNow.All()[0];
            MainModel.Screens = () => [screen with { Area = new(0, 0, (int)(330 * screen.Scale), 600) }];
            window.Place();
            await Settle(window);
            var (scroller, before, after) = (Part<ScrollViewer>(window, "Scroller"), Part<Button>(window, "Above"), Part<Button>(window, "Below"));
            Assert.InRange(window.ActualWidth, 100, 330);
            Assert.True(scroller.ScrollableWidth > 0);
            Assert.Equal((Visibility.Hidden, Visibility.Visible), (before.Visibility, after.Visibility));
            Assert.Contains("on the right", AutomationProperties.GetName(after));
            var width = window.ActualWidth;
            scroller.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -120) { RoutedEvent = UIElement.PreviewMouseWheelEvent });
            await Settle(window);
            Assert.True(scroller.HorizontalOffset > 0);
            for (var i = 0; i < 20 && after.Visibility == Visibility.Visible; i++) { Click(after); await Settle(window); }
            Assert.Equal((Visibility.Visible, Visibility.Hidden), (before.Visibility, after.Visibility));
            Assert.Contains("on the left", AutomationProperties.GetName(before));
            Assert.Equal(width, window.ActualWidth, 1.0);
            // The keyboard goes along them, and what it comes to is in sight.
            SetActiveWindow(new WindowInteropHelper(window).Handle);
            await Settle(window);
            window.CellAt(0)!.Focus();
            await Settle(window);
            Assert.InRange(window.CellAt(0)!.TransformToAncestor(scroller).Transform(new(0, 0)).X, -1, 5);
            window.CellAt(0)!.MoveFocus(new(FocusNavigationDirection.Right));
            Assert.Same(window.CellAt(1), Keyboard.FocusedElement);
        });
    });

    [Fact]
    public void Edge_panel_slides_out_at_every_edge_and_is_whole_again_at_another() => OnWindowThread(async () =>
    {
        var moves = EdgeWindow.Moves;
        EdgeWindow.Moves = () => false;
        try
        {
            await WithEdge(await AtEdge(form: MiniForm.TopEdge), async window =>
            {
                var (panel, handle, shift) = (Part<Border>(window, "Panel"), Part<Button>(window, "Handle"), Part<TranslateTransform>(window, "Shift"));
                Click(Part<Button>(window, "SlideButton"));
                await Settle(window);
                Assert.Equal((true, Visibility.Hidden, Visibility.Visible), (window.IsAway, panel.Visibility, handle.Visibility));
                Assert.Equal((72.0, 12.0, VerticalAlignment.Top, true, 0.0), (handle.Width, handle.Height, handle.VerticalAlignment, shift.Y < 0, shift.X));
                window.Peek(true);
                Assert.Equal((0.0, 0.0, Visibility.Visible), (shift.X, shift.Y, panel.Visibility));
            });
            var its = await AtEdge(form: MiniForm.BottomEdge);
            its.MiniSlides = true;
            await WithEdge(its, async window =>
            {
                var (panel, handle, shift) = (Part<Border>(window, "Panel"), Part<Button>(window, "Handle"), Part<TranslateTransform>(window, "Shift"));
                Assert.Equal((true, VerticalAlignment.Bottom), (window.IsAway, handle.VerticalAlignment));
                its.MiniForm = MiniForm.RightEdge;
                await Settle(window);
                Assert.Equal((true, 12.0, HorizontalAlignment.Right), (window.IsAway, handle.Width, handle.HorizontalAlignment));
                its.MiniSlides = false;
                await Settle(window);
                Assert.Equal((false, 0.0, 0.0, Visibility.Visible), (window.IsAway, shift.X, shift.Y, panel.Visibility));
            });
        }
        finally { EdgeWindow.Moves = moves; }
    });

    [Fact]
    public void Edge_rings_have_three_sizes_and_can_be_without_figures() => OnWindowThread(async () =>
    {
        var model = await AtEdge();
        await WithEdge(model, async window =>
        {
            double Side() => Inside<Ring>(window).First().ActualWidth;
            int Figures() => Inside<TextBlock>(window).Count(t => t.Name == "Figure" && t.IsVisible);
            List<string> Signs() => [.. Inside<Border>(window).Where(b => b.Name == "SignAlone" && b.IsVisible).Select(b => ((TextBlock)b.Child).Text)];
            Assert.Equal((40.0, window.Lines.Count), (Side(), Figures()));
            Assert.Empty(Signs());
            var width = window.ActualWidth;
            model.MiniRingSize = RingSize.Large;
            await Settle(window);
            Assert.Equal(56, Side());
            Assert.True(window.ActualWidth > width);
            model.MiniRingSize = RingSize.Small;
            await Settle(window);
            Assert.Equal(32, Side());
            // No text gets smaller with them.
            Assert.All(Inside<TextBlock>(window).Where(t => t.Name == "Figure"), t => Assert.Equal(12, t.FontSize));

            RowOf(model, "Claude default").Stopped = "The service has stopped this account.";
            model.MiniRingLook = RingLook.RingsOnly;
            await Settle(window);
            Assert.Equal(0, Figures());
            // What the colour says is said by a sign too, also “Used up”, whose words are gone.
            Assert.Equal(window.Lines.Count(l => l.Ring.State is RingState.Low or RingState.UsedUp or RingState.Old), Signs().Count);
            Assert.Contains(window.Lines, l => l.Ring is { State: RingState.UsedUp, SignAlone: "\uE7BA" });
            // The name of the button has all of it.
            Assert.All(Enumerable.Range(0, window.Lines.Count), i => Assert.Equal(window.Lines[i].Ring.Spoken, AutomationProperties.GetName(window.CellAt(i)!)));
        });
    });

    [Fact]
    public void Edge_settings_offer_a_look_and_a_size_only_for_rings() => OnWindowThread(async () =>
    {
        var model = await Demo();
        var window = new PageWindow(new SettingsPage(model)) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
        window.Show();
        await Settle(window);
        var (form, look, size) = ((ComboBox)window.FindName("MiniFormChoice"), (ComboBox)window.FindName("RingLookChoice"), (ComboBox)window.FindName("RingSizeChoice"));
        Assert.Equal((false, false), (look.IsVisible, size.IsVisible));
        form.SelectedValue = MiniForm.TopEdge;
        await Settle(window);
        Assert.Equal((MiniForm.TopEdge, true, true, RingLook.Figures, RingSize.Medium), (model.Settings.MiniForm, look.IsVisible, size.IsVisible, look.SelectedValue, size.SelectedValue));
        look.SelectedValue = RingLook.RingsOnly;
        size.SelectedValue = RingSize.Small;
        Assert.Equal((RingLook.RingsOnly, RingSize.Small), (model.Settings.MiniRingLook, model.Settings.MiniRingSize));
        window.Close();
    });
}
