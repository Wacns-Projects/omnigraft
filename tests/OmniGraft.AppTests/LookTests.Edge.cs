using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// The look of the rings at the edge, the panel by the clock and the keys, which came at the same time as these choices.
public sealed partial class LookTests
{
    [Fact]
    public void The_rings_at_the_edge_follow_the_zoom_with_their_details() => TokensWindowTests.OnWindowThread(async () =>
    {
        TextSize.Scale = 1;
        var model = await TokensWindowTests.AtEdge();
        FrameworkElement[] parts = [];
        await TokensWindowTests.WithEdge(model, async window =>
        {
            parts = [(FrameworkElement)window.FindName("Root"), (FrameworkElement)window.FindName("Card")];
            var (width, card) = (window.ActualWidth, (Border)parts[1]);
            // As narrow as what it shows from the start: a ring, its space and the line at the inner side.
            Assert.InRange(width, 64, 67);
            foreach (var (zoom, scale) in new[] { (150, 1.5), (80, 0.8), (200, 2.0) })
            {
                model.Zoom = zoom;
                await Idle(window);
                Assert.All(parts, p => Assert.Equal(scale, ScaleOf(p)));
                Assert.InRange(window.ActualWidth, width * scale - 2, width * scale + 2);
                Assert.Equal(window.MaxHeight / scale, card.MaxHeight, 3);
                // At the edge as before, and not beyond it.
                var screen = SystemParameters.WorkArea;
                Assert.InRange(window.Left + window.ActualWidth, screen.Right - 1.5, screen.Right + 1.5);
                Assert.True(window.Top >= 0 && window.Top + window.ActualHeight <= screen.Bottom);
                window.ShowDetails(window.CellAt(0)!);
                Assert.Equal(-12 * scale, ((System.Windows.Controls.Primitives.Popup)window.FindName("Details")).HorizontalOffset);
            }
        });
        model.Zoom = 100;
        Assert.All(parts, p => Assert.Equal(2, ScaleOf(p)));
    });

    private static Rectangle Grip(EdgeWindow window)
    {
        var handle = (Button)window.FindName("Handle");
        handle.Visibility = Visibility.Visible;
        window.UpdateLayout();
        return TokensWindowTests.Inside<Rectangle>(handle).Single();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void The_rings_at_the_edge_have_the_colours_of_limits(bool clear, bool contrast) => TokensWindowTests.OnWindowThread(async () =>
    {
        var model = await TokensWindowTests.AtEdge();
        // Everything below this is amber or red.
        model.AmberBelow = 75;
        await TokensWindowTests.WithEdge(model, async window =>
        {
            window.Resources.MergedDictionaries.Add(new() { Source = new Uri($"/PresentationFramework.Fluent;component/Themes/Fluent.{(contrast ? "HC" : "Dark")}.xaml", UriKind.Relative) });
            AppColours.Dress(window.Resources, isDark: true, isHighContrast: contrast, isClear: clear, find: window.TryFindResource);
            await Idle(window);
            Color Of(string key) => ((SolidColorBrush)window.FindResource(key)).Color;
            var seen = new HashSet<RingState>();
            foreach (var ring in TokensWindowTests.Inside<Ring>(window))
            {
                var state = ((EdgeLine)ring.DataContext).Ring.State;
                seen.Add(state);
                Assert.Equal(Of(AppColours.Track), ((SolidColorBrush)ring.Track!).Color);
                var key = state switch { RingState.Fine => AppColours.Fine, RingState.Amber => AppColours.Amber, RingState.Low or RingState.UsedUp => AppColours.Red, _ => null };
                if (key is not null) Assert.Equal(Of(key), ((SolidColorBrush)ring.Fill!).Color);
            }
            Assert.Superset(new HashSet<RingState> { RingState.Amber, RingState.Low }, seen);
            if (clear) Assert.Equal(Hex("#FEE484"), Of(AppColours.Amber));
            // All that is left while it is away has to be seen too.
            Assert.Equal(Of(AppColours.Track), ((SolidColorBrush)Grip(window).Fill).Color);
        });
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_rings_and_the_panel_follow_the_clock(bool compact) => TokensWindowTests.OnWindowThread(async () =>
    {
        var model = await TokensWindowTests.AtEdge();
        model.PanelSize = compact ? PanelSize.Compact : PanelSize.Roomy;
        foreach (var row in model.Rows.Take(1)) row.Restored = true;
        model.ShowUsage();
        var panel = new TrayPanel(model, () => { }) { Left = -20_000, Top = 0, ShowActivated = false };
        panel.Show();
        await TokensWindowTests.WithEdge(model, async window =>
        {
            window.ShowDetails(window.CellAt(0)!);
            string[] Times(IEnumerable<string> texts) => [.. texts.SelectMany(t => Regex.Matches(Plain(t), @"\b\d{1,2}:\d\d\b( [AP]M)?").Select(m => m.Value))];
            async Task<(string[] Rings, string[] Card, string[] Panel)> Now()
            {
                await Idle(window);
                await Idle(panel);
                return (Times(window.Lines.Select(l => l.Ring.Spoken)), Times(TokensWindowTests.Inside<TextBlock>((DependencyObject)window.FindName("Card")).Select(t => t.Text)), Times(TokensWindowTests.Inside<TextBlock>(panel).Select(t => t.Text)));
            }
            var before = await Now();
            model.Clock = ClockFormat.Hours12;
            var after = await Now();
            foreach (var (was, its) in new[] { (before.Rings, after.Rings), (before.Card, after.Card), (before.Panel, after.Panel) })
            {
                Assert.NotEmpty(was);
                Assert.All(was, t => Assert.False(t.EndsWith('M'), t));
                Assert.Equal(was.Length, its.Length);
                Assert.All(its, t => Assert.EndsWith("M", t));
            }
        });
        panel.Close();
    }, "de-DE");

    [Fact]
    public void Nobody_can_take_the_keys_of_the_zoom()
    {
        const string zooms = "Ctrl with plus, minus or 0 is for the zoom.";
        foreach (var key in new[] { Key.D0, Key.NumPad0, Key.OemPlus, Key.OemMinus, Key.Add, Key.Subtract }) Assert.Equal(zooms, AppKeys.Reserved(AppKeys.Of(key, ModifierKeys.Control)));
        Assert.Equal(zooms, AppKeys.Reserved(AppKeys.Of(Key.OemPlus, ModifierKeys.Control | ModifierKeys.Shift)));
        Assert.Null(AppKeys.Reserved(AppKeys.Of(Key.D0, ModifierKeys.Control | ModifierKeys.Shift)));
        // Whatever the keyboard has on its numbers, those can be chosen.
        var before = ZoomKeys.Find;
        try
        {
            ZoomKeys.Find = sign => On("French", sign);
            Assert.Null(AppKeys.Reserved(AppKeys.Of(Key.D6, ModifierKeys.Control)));
        }
        finally { ZoomKeys.Find = before; }
        // One that was chosen before there was a zoom goes back to the original.
        Assert.Equal(["Find"], AppKeys.Checked(new() { ["Palette"] = "Ctrl+0", ["Find"] = "Ctrl+J" }).Keys);
    }

    [Fact]
    public void In_high_contrast_plain_marks_and_bars_have_the_colour_of_what_is_chosen_and_give_it_back()
    {
        var (own, theme) = (new ResourceDictionary(), Brushes.Teal);
        object? Find(string key) => own.Contains(key) ? own[key] : theme;
        Color Of(string key) => ((SolidColorBrush)Find(key)!).Color;
        AppColours.Dress(own, isDark: true, isHighContrast: true, find: Find);
        Assert.Equal((SystemColors.HighlightColor, SystemColors.HighlightTextColor, SystemColors.HighlightColor), (Of(AppColours.Accent), Of(AppColours.OnAccent), Of(AppColours.Fine)));
        AppColours.Dress(own, isDark: true, isHighContrast: false, find: Find);
        Assert.Equal((Colors.Teal, Colors.Teal, Colors.Teal), (Of(AppColours.Accent), Of(AppColours.OnAccent), Of(AppColours.Fine)));
    }
}
