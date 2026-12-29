using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// For pictures, such as "edge+right+old+details", "edge+top+large" or "edge+bottom+rings". With "high4", the screen is 400 high, and with "wide4" 400 wide.
internal partial class EdgeWindow
{
    internal static EdgeWindow Example(MainModel model, string[] more)
    {
        model.Settings.MiniForm = more.Contains("right") ? MiniForm.RightEdge : more.Contains("top") ? MiniForm.TopEdge : more.Contains("bottom") ? MiniForm.BottomEdge : MiniForm.LeftEdge;
        model.Settings.MiniRingSize = more.Contains("small") ? RingSize.Small : more.Contains("large") ? RingSize.Large : RingSize.Medium;
        model.Settings.MiniRingLook = more.Contains("rings") ? RingLook.RingsOnly : RingLook.Figures;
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
        double? In(string word) => more.FirstOrDefault(m => m.StartsWith(word, StringComparison.Ordinal)) is { } its ? int.Parse(its[4..], System.Globalization.CultureInfo.InvariantCulture) * 100 : null;
        if (In("high") is { } high) MaxHeight = high;
        if (In("wide") is { } wide) MaxWidth = wide;
        Card.MaxHeight = MaxHeight / TextSize.Scale;
        SlideNow();
        for (var i = 0; i < 5; i++) { await Task.Delay(100); UpdateLayout(); }
        if (more.Contains("end")) { Scroller.ScrollToEnd(); Scroller.ScrollToRightEnd(); UpdateLayout(); }
        var hasDetails = more.Contains("details");
        var cell = CellAt(more.Contains("second") ? 1 : more.Contains("unknown") ? lines.ToList().FindIndex(l => l.Ring.State == RingState.Unknown) : 0)!;
        var (at, tall) = (cell.TransformToAncestor(Root).Transform(new(cell.ActualWidth / 2, 0)), Root.ActualHeight);
        (Root.Width, Root.Height) = (Root.ActualWidth, tall);
        Content = null;
        Details.Child = null;
        var side = GoesOn ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        var end = GoesOn ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        (Root.HorizontalAlignment, Root.VerticalAlignment) = IsFlat ? (HorizontalAlignment.Center, end) : (side, VerticalAlignment.Center);
        var whole = new Grid { LayoutTransform = Root.LayoutTransform };
        if (IsFlat) (whole.Width, whole.Height) = (Math.Max(Root.Width + 40, hasDetails ? 380 : 0), hasDetails ? 460 : tall + 40);
        else whole.Width = hasDetails ? Root.Width + 336 : Root.Width + 56;
        Root.LayoutTransform = Card.LayoutTransform = Transform.Identity;
        whole.SetResourceReference(System.Windows.Controls.Panel.BackgroundProperty, "SubtleFillColorTertiaryBrush");
        whole.Children.Add(Root);
        if (hasDetails)
        {
            Card.DataContext = cell.DataContext;
            foreach (var part in Resources.MergedDictionaries) Card.Resources.MergedDictionaries.Add(part);
            (Card.HorizontalAlignment, Card.VerticalAlignment) = IsFlat ? (HorizontalAlignment.Left, end) : (side, VerticalAlignment.Top);
            var across = Math.Clamp((whole.Width - Root.Width) / 2 + at.X - Card.Width / 2, 0, Math.Max(0, whole.Width - Card.Width));
            var beside = (IsFlat ? tall : Root.Width) + 12;
            Card.Margin = Edge switch { MiniForm.RightEdge => new(0, at.Y, beside, 0), MiniForm.TopEdge => new(across, beside, 0, 0), MiniForm.BottomEdge => new(across, 0, 0, beside), _ => new(beside, at.Y, 0, 0) };
            whole.Children.Add(Card);
        }
        (MaxHeight, MaxWidth) = (double.PositiveInfinity, double.PositiveInfinity);
        Content = whole;
        UpdateLayout();
        return whole;
    }
}
