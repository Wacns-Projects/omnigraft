using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>What dictation is doing, at the bottom of the screen. It never takes the keyboard, not even when it is clicked, because the words go to where that is.</summary>
internal partial class DictationBar : Window
{
    private readonly Dictation dictation;
    /// The part of the main screen that windows may cover. Replaced by tests.
    internal static Func<Rect> Area = () => SystemParameters.WorkArea;

    public DictationBar(Dictation dictation)
    {
        DataContext = this.dictation = dictation;
        InitializeComponent();
        Languages.Dress(this);
        WindowFamily.KeepOnTop(this, OnTop.Dictation);
        TextSize.Follow(this, Root, _ => Place());
        SizeChanged += (_, _) => Place();
        Update();
    }

    /// Looked up each time, because the bar outlives a change of the main screen.
    private void Place()
    {
        var area = Area();
        MaxWidth = Math.Min(460 * TextSize.Scale, area.Width);
        // So that it doesn't jump from one state to the next.
        MinWidth = Math.Min(380 * TextSize.Scale, area.Width);
        MaxHeight = area.Height;
        (Left, Top) = (area.Left + (area.Width - ActualWidth) / 2, Math.Max(area.Top, area.Bottom - ActualHeight - 24));
    }

    /// Shows one whenever there is something to show. It is made only then.
    public static void Follow(Dictation dictation)
    {
        DictationBar? bar = null;
        dictation.PropertyChanged += (_, _) =>
        {
            if (dictation.Stage == DictationStage.Idle) { bar?.Hide(); return; }
            bar ??= new(dictation);
            bar.Update();
            if (!bar.IsVisible) bar.Show();
        };
        dictation.Told += () => bar?.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => MainWindow.Announce(bar.StageText));
    }

    internal void Update()
    {
        StageText.Text = dictation.Stage switch
        {
            DictationStage.Starting => Phrase.Of("Starting the microphone…"), DictationStage.Listening => Phrase.Of("Listening", "a state"), _ => dictation.Message,
        };
        // The bar can't have the keyboard, so a screen reader is told all of it at once.
        AutomationProperties.SetName(StageText, dictation.HasWords ? dictation.Spoken : StageText.Text);
        var isListening = dictation.Stage == DictationStage.Listening;
        // A microphone, a pencil, and a sign for a notice.
        Sign.Text = dictation.Stage switch { DictationStage.Starting or DictationStage.Listening => "\uE720", DictationStage.Writing => "\uE70F", _ => "\uE946" };
        Disc.Visibility = HintText.Visibility = isListening ? Visibility.Visible : Visibility.Collapsed;
        StageText.FontWeight = isListening ? FontWeights.SemiBold : FontWeights.Normal;
        CancelButton.Visibility = dictation.CanCancel ? Visibility.Visible : Visibility.Collapsed;
        WordsPart.Visibility = dictation.HasWords ? Visibility.Visible : Visibility.Collapsed;
        Place();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var window = new WindowInteropHelper(this).Handle;
        // The same corners as the panel by the clock.
        var (roundCorners, round) = (33, 2);
        DwmSetWindowAttribute(window, roundCorners, ref round, sizeof(int));
        const int extended = -20, neverActive = 0x08000000, tool = 0x80;
        SetWindowLongPtr(window, extended, GetWindowLongPtr(window, extended) | neverActive | tool);
        HwndSource.FromHwnd(window)!.AddHook((nint _, int message, nint _, nint _, ref bool handled) =>
        {
            if (message != 0x0021) return 0; // WM_MOUSEACTIVATE
            handled = true;
            return 3; // MA_NOACTIVATE
        });
    }

    private void Cancel(object sender, RoutedEventArgs e) => dictation.Cancel();
    private void Copy(object sender, RoutedEventArgs e) => dictation.CopyWords();
    private void CloseWords(object sender, RoutedEventArgs e) => dictation.Close();

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int which);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int which, nint value);
}
