using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using OmniGraft.Core;
using Forms = System.Windows.Forms;

namespace OmniGraft.App;

/// <summary>Every account's limits, beside the clock. It goes away as soon as the person looks elsewhere.</summary>
internal partial class TrayPanel : Window
{
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    private readonly MainModel model;
    private readonly Action showMain;
    private System.Drawing.Point anchor;
    private DateTime hidden;
    private bool wasOpen;

    public TrayPanel(MainModel model, Action showMain)
    {
        (this.model, this.showMain) = (model, showMain);
        DataContext = model;
        InitializeComponent();
        Languages.Dress(this);
        DemoPart.Show(model);
        if (model.Scene is not null) Title = Phrase.Of("OmniGraft demo usage");
        TextSize.Follow(this, Root, _ => Width = 470 * TextSize.Scale);
        SayNothing();
        model.UsageShown += SayNothing;
        IsVisibleChanged += (_, _) => model.PanelIsOpen = IsVisible;
        model.RefreshAnswered += () => MainWindow.Announce(RefreshText);
        Deactivated += (_, _) => Leave();
        SizeChanged += (_, _) => Place();
        DpiChanged += (_, _) => Place();
        // Closing would destroy it; it is only put away.
        Closing += (_, e) => { if (IsVisible) { e.Cancel = true; Leave(); } };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Leave(); };
        SourceInitialized += (_, _) =>
        {
            var (roundCorners, round) = (33, 2);
            DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, roundCorners, ref round, sizeof(int));
        };
    }

    /// The mouse button went down on the icon. That alone takes the focus away and hides the panel,
    /// so whether the click is meant to close it has to be noted now.
    public void Pressed() => wasOpen = IsVisible || DateTime.UtcNow - hidden < TimeSpan.FromMilliseconds(400);

    /// The second press of a double-click on the icon is noted too, but no click follows that would use the note up.
    public void ToggleByKey()
    {
        wasOpen = false;
        Toggle();
    }

    /// Shows it near the icon, or puts it away again.
    public void Toggle()
    {
        var close = wasOpen || IsVisible;
        wasOpen = false;
        if (close) { Leave(); return; }
        anchor = NearIcon();
        model.ShowUsage();
        SayNothing();
        Show();
        Place();
        Activate();
    }

    /// Why there is no account here, or an empty panel would look broken. And what the mark on the bars is, where there is one.
    private void SayNothing()
    {
        Nothing.Text = !model.ShowsList || model.Groups.Any(g => g.ShowsInPanel) ? "" : model.HidesEverything ? Phrase.Of("Every app is hidden. Choose in Settings which ones to show.")
            : Phrase.Of("Usage checks are off for every account. Turn them on in an account’s details.");
        Nothing.Visibility = Nothing.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        BarKey.Content = MarkKey.For(model.Groups.Where(g => g.ShowsInPanel).SelectMany(g => g.Rows).Where(r => r.ShowsInPanel).Select(r => r.PanelTightest));
    }

    /// The mouse, when it is on the taskbar. Otherwise the icon was chosen from the keyboard or from
    /// the hidden icons, and the end of the main taskbar is the best guess.
    private static System.Drawing.Point NearIcon()
    {
        var mouse = Forms.Cursor.Position;
        if (!Forms.Screen.FromPoint(mouse).WorkingArea.Contains(mouse)) return mouse;
        var (all, free) = (Forms.Screen.PrimaryScreen!.Bounds, Forms.Screen.PrimaryScreen.WorkingArea);
        return new(free.Left > all.Left ? free.Left : free.Right, free.Top > all.Top ? free.Top : free.Bottom);
    }

    private void Leave()
    {
        if (!IsVisible) return;
        hidden = DateTime.UtcNow;
        Hide();
    }

    // In real pixels, because the screens may be scaled differently.
    private void Place()
    {
        if (new WindowInteropHelper(this).Handle is not (not 0 and var window)) return;
        var area = Forms.Screen.FromPoint(anchor).WorkingArea;
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        const int gap = 12;
        MaxHeight = (area.Height - 2 * gap) / scale;
        var (width, height) = ((int)(ActualWidth * scale), (int)(ActualHeight * scale));
        var x = Math.Clamp(anchor.X - width / 2, area.Left + gap, Math.Max(area.Left + gap, area.Right - width - gap));
        var y = anchor.Y > area.Top + area.Height / 2 ? area.Bottom - height - gap : area.Top + gap;
        const uint keepSizeOrderAndFocus = 0x0001 | 0x0004 | 0x0010;
        SetWindowPos(window, 0, x, y, 0, 0, keepSizeOrderAndFocus);
    }

    private async void Open(object sender, RoutedEventArgs e)
    {
        var row = (AccountRow)((FrameworkElement)sender).DataContext;
        Leave();
        await model.OpenAsync(row);
    }

    private void ShowMain(object sender, RoutedEventArgs e) { Leave(); showMain(); }
    private async void Refresh(object sender, RoutedEventArgs e) => await model.RefreshAsync(asked: true);
}
