using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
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

    public TrayPanel(MainModel model, Action showMain)
    {
        (this.model, this.showMain) = (model, showMain);
        DataContext = model;
        InitializeComponent();
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = 400 * TextSize.Scale;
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

    /// Shows it near the mouse, which is on the icon, or puts it away again.
    public void Toggle()
    {
        // The click that asks for it has already taken the focus away from it.
        if (IsVisible || DateTime.UtcNow - hidden < TimeSpan.FromMilliseconds(400)) { Leave(); return; }
        anchor = Forms.Cursor.Position;
        model.ShowUsage();
        Show();
        Place();
        Activate();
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
