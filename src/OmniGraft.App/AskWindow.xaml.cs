using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>One question of Claude Code or Codex, in the corner of the screen. It takes no keyboard from what the person is at, and each question
/// gets a window of its own, so that none can take the place of another under the mouse.</summary>
internal partial class AskWindow : Window
{
    internal static readonly TimeSpan Lock = TimeSpan.FromSeconds(1), Stays = TimeSpan.FromSeconds(3);
    private readonly AskModel model;
    /// How far down it was seen without a gap.
    private double seen;

    public AskWindow(AskModel model, int others)
    {
        DataContext = this.model = model;
        InitializeComponent();
        Languages.Dress(this);
        var area = SystemParameters.WorkArea;
        // It stays beside the windows that zoom.
        TextSize.Follow(this, Root, _ => (Width, MaxHeight) = (Math.Min(480 * TextSize.Scale, area.Width), Math.Min(620 * TextSize.Scale, area.Height)));
        SizeChanged += (_, _) => (Left, Top) = (Math.Max(area.Left, area.Right - ActualWidth - 12), Math.Max(area.Top, area.Bottom - ActualHeight - 12));
        SayOthers(others);
        // Only within this window. Real focus would take the keyboard from another window of ours.
        FocusManager.SetFocusedElement(this, Scroller);
        Loaded += (_, _) => MainWindow.Announce(AccountText);
        model.PropertyChanged += (_, _) => CloseSoon();
        if (model.HasCountdown)
        {
            var clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            clock.Tick += (_, _) => model.Tick();
            Closed += (_, _) => clock.Stop();
            clock.Start();
        }
        // Only from when it can be seen.
        ContentRendered += (_, _) =>
        {
            var timer = new DispatcherTimer { Interval = Lock };
            timer.Tick += (_, _) => { timer.Stop(); model.Unlock(); };
            timer.Start();
            Look();
            var said = model.Hint;
            model.PropertyChanged += (_, _) =>
            {
                if (model.Hint == said) return;
                said = model.Hint;
                if (said.Length > 0) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => MainWindow.Announce(HintText));
            };
        };
    }

    /// A dialog of ours turns off all other windows of ours, but a question can't wait for it.
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        WindowFamily.KeepOnTop(this, OnTop.Question);
        var window = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(window)!.AddHook((nint _, int message, nint enabled, nint _, ref bool _) =>
        {
            if (message == 0x000A && enabled == 0) Dispatcher.BeginInvoke(() => EnableWindow(window, true)); // WM_ENABLE
            if (message == 0x0021 && Front() is var front && front != window) before = front; // WM_MOUSEACTIVATE
            return 0;
        });
    }

    /// The window that a click on this one took the keyboard from.
    private nint before;
    internal Func<nint> Front { get; init; } = GetForegroundWindow;
    internal Func<nint, bool> Bring { get; init; } = SetForegroundWindow;

    protected override void OnDeactivated(EventArgs e)
    {
        before = 0;
        base.OnDeactivated(e);
    }

    /// This window stays for a moment after the answer, but the person goes on typing where they were.
    private void GiveBack()
    {
        // A key that is still down would go on in the other window. Enter presses a button before it is up.
        if (!model.IsAnswered || before is 0 || Keyboard.IsKeyDown(Key.Enter)) return;
        Bring(before);
        before = 0;
    }

    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        base.OnPreviewKeyUp(e);
        GiveBack();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key != Key.Escape || !model.IsAnswered) return;
        e.Handled = true;
        Close();
    }

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern bool EnableWindow(nint window, bool enabled);

    /// The person has answered, and still has to read what came of it.
    public bool IsLeaving => model.IsAnswered;
    private DispatcherTimer? leave;

    private void CloseSoon()
    {
        if (!model.IsTold || leave is not null) return;
        leave = new() { Interval = Stays };
        leave.Tick += (_, _) => { leave.Stop(); Close(); };
        Closed += (_, _) => leave.Stop();
        leave.Start();
    }

    public void SayOthers(int others) => (OthersText.Text, OthersText.Visibility) = (Phrase.Count(others, $"1 more question waits after this one.", $"{Numbers.Count(others):count} more questions wait after this one."), others > 0 ? Visibility.Visible : Visibility.Collapsed);

    private void Scrolled(object sender, ScrollChangedEventArgs e) => Look();

    /// Jumping to the end doesn't count for what was jumped over.
    private void Look()
    {
        if (!IsLoaded || Scroller.ViewportHeight <= 0) return;
        if (Scroller.VerticalOffset <= seen + 1) seen = Math.Max(seen, Scroller.VerticalOffset + Scroller.ViewportHeight);
        if (seen >= Scroller.ExtentHeight - 1) model.SeenAll();
    }

    /// A wide sketch scrolls only sideways, so what goes up and down is for the window around it.
    private void PassWheelOn(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        if ((Keyboard.Modifiers & ModifierKeys.Shift) == 0) { Scroller.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent }); return; }
        var sketch = (ScrollViewer)sender;
        sketch.ScrollToHorizontalOffset(sketch.HorizontalOffset - e.Delta / 2.0);
    }

    private void PassKeyOn(object sender, KeyEventArgs e)
    {
        Action? scroll = e.Key switch { Key.Up => Scroller.LineUp, Key.Down => Scroller.LineDown, Key.PageUp => Scroller.PageUp, Key.PageDown => Scroller.PageDown, _ => null };
        if (scroll is null) return;
        scroll();
        e.Handled = true;
    }

    private void Allow(object sender, RoutedEventArgs e) { model.Allow(); GiveBack(); }
    private void Deny(object sender, RoutedEventArgs e) { model.Deny(); GiveBack(); }
    private void HandBack(object sender, RoutedEventArgs e) => model.HandBack();

    /// Closing it is no answer.
    protected override void OnClosing(CancelEventArgs e)
    {
        model.HandBack();
        base.OnClosing(e);
    }
}
