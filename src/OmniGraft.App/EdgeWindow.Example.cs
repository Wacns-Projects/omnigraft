using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// For pictures, such as "edge+right+old+details". With "high4", the screen is 400 high.
internal partial class EdgeWindow
{
    internal static EdgeWindow Example(MainModel model, string[] more)
    {
        model.Settings.MiniForm = more.Contains("right") ? MiniForm.RightEdge : MiniForm.LeftEdge;
        model.Settings.MiniSlides = more.Contains("away");
        if (more.Contains("used")) model.ShowUsed = true;
        // As after a start without a connection.
        if (more.Contains("old")) foreach (var row in model.Rows.Take(2)) row.Restored = true;
        if (more.Contains("none")) foreach (var app in Enum.GetValues<Provider>()) model.Show(app, false);
        model.ShowUsage();
        return new(model);
    }

    /// The settings and the keys of the rings, on a PC with two screens.
    internal static void ExampleSettings(MainModel model)
    {
        var main = ScreenNow.All()[0];
        MainModel.Screens = () => [main, main with { Whole = Beside(main.Whole), Area = Beside(main.Area) }];
        (model.Settings.ShowMini, model.Settings.MiniForm, model.GoToRings) = (true, MiniForm.RightEdge, () => { });

        ScreenBox Beside(ScreenBox box) => box with { Left = box.Left + main.Whole.Width };
    }

    /// They are the last ones, which don't fit without scrolling.
    internal static KeysDialog ExampleKeys(MainModel model)
    {
        var dialog = new KeysDialog(model);
        dialog.Loaded += (_, _) => dialog.Scroller.ScrollToEnd();
        return dialog;
    }

    /// The panel with a piece of screen beside it, and the details in that, as those are a window of their own.
    internal async Task<FrameworkElement> ShowExample(string[] more)
    {
        if (more.FirstOrDefault(m => m.StartsWith("high", StringComparison.Ordinal)) is { } high) MaxHeight = int.Parse(high[4..], System.Globalization.CultureInfo.InvariantCulture) * 100;
        Card.MaxHeight = MaxHeight / TextSize.Scale;
        SlideNow();
        for (var i = 0; i < 5; i++) { await Task.Delay(100); UpdateLayout(); }
        if (more.Contains("end")) { Scroller.ScrollToEnd(); UpdateLayout(); }
        var hasDetails = more.Contains("details");
        var cell = CellAt(more.Contains("second") ? 1 : more.Contains("unknown") ? lines.ToList().FindIndex(l => l.Ring.State == RingState.Unknown) : 0)!;
        var top = cell.TransformToAncestor(Root).Transform(new(0, 0)).Y;
        Root.Height = Root.ActualHeight;
        Content = null;
        Details.Child = null;
        var side = IsRight ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        Root.HorizontalAlignment = side;
        Root.VerticalAlignment = VerticalAlignment.Center;
        var whole = new Grid { Width = hasDetails ? 400 : 120, LayoutTransform = Root.LayoutTransform };
        Root.LayoutTransform = Card.LayoutTransform = Transform.Identity;
        whole.SetResourceReference(System.Windows.Controls.Panel.BackgroundProperty, "SubtleFillColorTertiaryBrush");
        whole.Children.Add(Root);
        if (hasDetails)
        {
            Card.DataContext = cell.DataContext;
            foreach (var part in Resources.MergedDictionaries) Card.Resources.MergedDictionaries.Add(part);
            (Card.HorizontalAlignment, Card.VerticalAlignment) = (side, VerticalAlignment.Top);
            Card.Margin = IsRight ? new(0, top, 80, 0) : new(80, top, 0, 0);
            whole.Children.Add(Card);
        }
        MaxHeight = double.PositiveInfinity;
        Content = whole;
        UpdateLayout();
        return whole;
    }
}
