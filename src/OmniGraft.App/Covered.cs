using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A window that writes its names anew by itself when they are hidden or shown, or has none, so it stays open.</summary>
internal interface IWritesNames { bool StaysOpen => true; }

/// <summary>What happens to the other windows when the names are hidden. One with nothing to lose closes. One that holds something typed, or is still at work, refuses
/// that in its Closing (IsHiding), and is covered instead. It comes back as it was when names are shown, or when the person wants it anyway.</summary>
internal static class Covered
{
    internal static string Text => Phrase.Of("Names are hidden now, so this window is covered. What you typed is still there, and what it does goes on. It comes back when names are shown again.");
    internal static string Stays => Phrase.Of("It is still at work, or something in it isn’t saved. Show it to see what.");
    private sealed record Under(string Title, object Content, IInputElement? Focus, CancelEventHandler Closing);
    private static readonly DependencyProperty UnderProperty = DependencyProperty.RegisterAttached(nameof(Under), typeof(object), typeof(Covered));
    private static readonly DependencyProperty IsHidingProperty = DependencyProperty.RegisterAttached("IsHiding", typeof(bool), typeof(Covered));

    public static bool Is(Window window) => window.GetValue(UnderProperty) is not null;
    /// Whether it is asked to close because the names were hidden, and not by the person.
    public static bool IsHiding(Window window) => (bool)window.GetValue(IsHidingProperty);

    /// All windows over these, and those over them, the topmost first.
    public static void CloseOver(IEnumerable<Window> windows)
    {
        foreach (var over in Over(windows))
        {
            CloseOver([over]);
            if (over is not IWritesNames { StaysOpen: true }) Close(over);
        }
    }

    /// Names can be seen again. Also those over a window that was covered.
    public static void ShowOver(IEnumerable<Window> windows)
    {
        foreach (var over in Over(windows))
        {
            Show(over);
            ShowOver([over]);
        }
    }

    private static List<Window> Over(IEnumerable<Window> windows) => windows.SelectMany(w => w.OwnedWindows.Cast<Window>()).ToList();

    public static void Close(Window window)
    {
        if (Is(window)) return;
        window.SetValue(IsHidingProperty, true);
        try { window.Close(); }
        finally { window.SetValue(IsHidingProperty, false); }
        // One that is away now comes back later, and has names then too.
        if (WindowFamily.Handle(window) != 0) Cover(window);
    }

    internal static void Cover(Window window)
    {
        var said = new TextBlock { Text = Text, TextWrapping = TextWrapping.Wrap, Focusable = true, FocusVisualStyle = null };
        AutomationProperties.SetLiveSetting(said, AutomationLiveSetting.Polite);
        // The window says why it stays, but under the cover.
        void Refused(object? sender, CancelEventArgs e)
        {
            if (!e.Cancel) return;
            said.Text = Stays;
            MainWindow.Announce(said);
        }
        window.SetValue(UnderProperty, new Under(window.Title, window.Content, FocusManager.GetFocusedElement(window), Refused));
        window.Closing += Refused;
        window.Title = "OmniGraft";
        var (show, close) = (new Button { Content = Phrase.Of("_Show it anyway"), Margin = new(0, 0, 8, 0) }, new Button { Content = Phrase.Of("_Close"), IsCancel = true, MinWidth = 96 });
        show.Click += (_, _) => Show(window);
        close.Click += (_, _) => window.Close();
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 16, 0, 0), Children = { show, close } };
        var cover = new Border { Child = new StackPanel { Children = { said, buttons } }, Padding = new(24), Background = Brushes.Transparent };
        // The window itself goes on following with what is under the cover.
        TextSize.Follow(window, cover, _ => { });
        window.Content = cover;
        window.UpdateLayout();
        // Not a button, as Enter was maybe meant for what stood here.
        void Say() { said.Focus(); MainWindow.Announce(said); }
        if (window.IsVisible) { Say(); return; }
        void Back(object sender, DependencyPropertyChangedEventArgs e) { said.IsVisibleChanged -= Back; Say(); }
        said.IsVisibleChanged += Back;
    }

    public static void Show(Window window)
    {
        if (window.GetValue(UnderProperty) is not Under under) return;
        window.ClearValue(UnderProperty);
        window.Closing -= under.Closing;
        (window.Title, window.Content) = (under.Title, under.Content);
        window.UpdateLayout();
        under.Focus?.Focus();
    }
}
