using System.Windows;
using System.Windows.Controls;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A page of the main window in a window of its own, for as long as the person wants it there. The page itself moves, so there is never a second one that could say something else.</summary>
internal sealed class OutWindow : Window
{
    private readonly Grid root = new() { Background = System.Windows.Media.Brushes.Transparent };
    private readonly DockPanel inside = new();

    public OutWindow(Place place, AppPage page, MainModel model, Func<IReadOnlyList<ScreenNow>> screens)
    {
        (Place, Page) = (place, page);
        Title = $"{page.Title} - {(model.Scene is null ? "OmniGraft" : Phrase.Of("OmniGraft demo"))}";
        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/OmniGraft;component/Assets/OmniGraft.ico"));
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        (Width, Height) = (Math.Min(page.Wanted.Width * TextSize.Scale, SystemParameters.WorkArea.Width), Math.Min(page.Wanted.Height * TextSize.Scale, SystemParameters.WorkArea.Height));
        Content = root;
        NameScope.SetNameScope(this, new NameScope());
        RegisterName("Root", root);
        root.Children.Add(inside);
        DockPanel.SetDock(Strip, Dock.Top);
        Strip.DataContext = model;
        inside.Children.Add(Strip);
        inside.Children.Add(page);
        // A small window still shows its page.
        root.SizeChanged += (_, _) => Strip.MessageScroller.MaxHeight = Math.Clamp(root.ActualHeight / 3, 40, 168);
        GrowingWindow.Follow(this, root, () => LeastOf(page));
        Spot = new(this, () => LeastOf(page), screens);
    }

    public Place Place { get; }
    public AppPage Page { get; }
    public WindowSpot Spot { get; }
    /// Messages of the app, while the person is here.
    public MessageStrip Strip { get; } = new() { Visibility = Visibility.Collapsed };

    /// Large text needs more room before anything is cut off.
    private static Size LeastOf(AppPage page) => new(Math.Max(page.Least.Width, 290 * TextSize.Scale), Math.Max(page.Least.Height, 240 * TextSize.Scale));

    /// Shows it at that place. When OmniGraft starts, the keyboard stays with the main window.
    public void ShowAt(WindowPlace place, bool withKeyboard)
    {
        WindowStartupLocation = WindowStartupLocation.Manual;
        Spot.Put(place);
        ShowActivated = withKeyboard;
        Show();
        ShowActivated = true;
        // Windows can change its size as it comes on a screen with another scale.
        Spot.Put(place);
        if (place.IsMaximized) WindowState = WindowState.Maximized;
    }

    /// The page can go elsewhere now.
    public AppPage Give()
    {
        inside.Children.Remove(Page);
        return Page;
    }

    /// For a page that was never out: to the right of the main window, else to its left, and where neither has room a little below its corner, so that both can be seen.
    internal static ScreenBox Beside(ScreenBox main, ScreenBox own, ScreenBox room, IReadOnlyList<ScreenBox> others)
    {
        const int step = 40;
        var at = main.Right + own.Width <= room.Right ? own with { Left = main.Right, Top = main.Top }
            : main.Left - own.Width >= room.Left ? own with { Left = main.Left - own.Width, Top = main.Top }
            : own with { Left = main.Left + step, Top = main.Top + step };
        at = at.Inside(room);
        // Never exactly over another page.
        for (var i = 0; i < 6 && others.Any(o => (o.Left, o.Top) == (at.Left, at.Top)); i++)
        {
            var next = (at with { Left = at.Left + step, Top = at.Top + step }).Inside(room);
            at = next != at ? next : (at with { Left = at.Left - step, Top = at.Top - step }).Inside(room);
        }
        return at;
    }
}
