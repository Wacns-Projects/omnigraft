using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Conversations with agents that are held here, in tabs and up to two side by side.</summary>
internal partial class LiveWindow : Window
{
    private readonly LiveDesk desk;
    private bool isChoosing, mayClose;

    /// Asked once before the first one begins.
    public Func<Window, bool> Accepts { get; init; } = _ => true;

    public LiveWindow(LiveDesk desk)
    {
        DataContext = this.desk = desk;
        InitializeComponent();
        Languages.Dress(this);
        GrowingWindow.Follow(this, Root, () => new(Math.Max(400, 300 * TextSize.Scale), Math.Max(420, 300 * TextSize.Scale)));
        Width = Math.Min(900 * TextSize.Scale, SystemParameters.WorkArea.Width);
        Height = Math.Min(760 * TextSize.Scale, SystemParameters.WorkArea.Height);
        desk.Confirm = text => QuestionBox.Asks(this, $"{text}\n\n{Phrase.Of("Go on here anyway?")}", Phrase.Of("Go on with a conversation"));
        foreach (var pane in new[] { LeftPane, RightPane }) (pane.Accepts, pane.Copies, pane.Beside_) = (() => Accepts(this), desk.Branch, its => desk.Split(its));
        desk.PropertyChanged += Told;
        desk.Calls += Call;
        Root.SizeChanged += (_, _) => Fit();
        Closing += Ask;
        Closed += async (_, _) => { desk.PropertyChanged -= Told; desk.Calls -= Call; await desk.EndAsync(); };
        Loaded += (_, _) => { Choose(); Fit(); };
    }

    private void Ask(object? sender, CancelEventArgs e)
    {
        // Hiding names covers it, as an agent goes on meanwhile.
        if (Covered.IsHiding(this)) { e.Cancel |= desk.Tabs.Count > 0; return; }
        if (!mayClose && desk.IsAtWork && !QuestionBox.Asks(this, Phrase.Of("An agent is still at work, or a message isn’t sent yet. Closing stops it, and what you typed is lost."), Phrase.Of("Close the chats"))) e.Cancel = true;
    }
    /// OmniGraft quits, and has asked already.
    public void End() { mayClose = true; Close(); }

    private void Told(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LiveDesk.IsSplit) or nameof(LiveDesk.Active)) Fit();
        if (e.PropertyName == nameof(LiveDesk.Active)) Choose();
    }

    /// Beside each other, or one under the other when there is no room for that.
    private void Fit()
    {
        var (isWide, isSplit) = (Root.ActualWidth >= 720, desk.IsSplit);
        // Two heads and two message boxes would leave no line of the conversations. Then the tabs change between them.
        var hasBoth = isSplit && (isWide || Panes.ActualHeight >= 640);
        var onlyRight = isSplit && !hasBoth && desk.Active == desk.Right;
        SplitButton.IsChecked = isSplit;
        LeftPane.Visibility = onlyRight ? Visibility.Collapsed : Visibility.Visible;
        RightPart.Visibility = hasBoth || onlyRight ? Visibility.Visible : Visibility.Collapsed;
        var room = new GridLength(1, GridUnitType.Star);
        (Second.Width, SecondRow.Height) = (hasBoth && isWide ? room : new(0), hasBoth && !isWide ? room : new(0));
        Grid.SetColumn(RightPart, hasBoth && isWide ? 2 : 0);
        Grid.SetRow(RightPart, hasBoth && !isWide ? 1 : 0);
        Grid.SetColumnSpan(LeftPane, hasBoth && isWide ? 1 : 3);
        Grid.SetColumnSpan(RightPart, hasBoth && isWide ? 1 : 3);
        RightPart.BorderThickness = !hasBoth ? new(0) : isWide ? new(1, 0, 0, 0) : new(0, 1, 0, 0);
    }

    private void Choose()
    {
        isChoosing = true;
        TabList.SelectedItem = desk.Active;
        if (desk.Active is { } its) TabList.ScrollIntoView(its);
        isChoosing = false;
    }
    private void ChooseTab(object sender, SelectionChangedEventArgs e) { if (!isChoosing && TabList.SelectedItem is LiveModel its) desk.Show(its); }
    // The exact type: on a control of this program, the window can't be made with any other.
    private void LeftUsed(object sender, System.Windows.Input.KeyboardFocusChangedEventArgs e) { if (desk.IsSplit && desk.Left is { } its && desk.Active != its) desk.Show(its); }
    private void RightUsed(object sender, System.Windows.Input.KeyboardFocusChangedEventArgs e) { if (desk.Right is { } its && desk.Active != its) desk.Show(its); }
    private void NewTab(object sender, RoutedEventArgs e) => desk.New();
    private void ToggleSplit(object sender, RoutedEventArgs e) { if (desk.IsSplit) desk.Join(); else desk.Split(); Fit(); }
    private async void CloseThis(object sender, RoutedEventArgs e) => await CloseAsync((LiveModel)((FrameworkElement)sender).DataContext);
    private async void CloseTab(object sender, RoutedEventArgs e) { if (desk.Active is { } its) await CloseAsync(its); else Close(); }
    internal async Task CloseAsync(LiveModel its)
    {
        if (its.IsAtWork && !QuestionBox.Asks(this, Phrase.Of("The agent is still at work, or a message isn’t sent yet. Closing stops it, and what you typed is lost."), Phrase.Of("Close the chat"))) return;
        await desk.CloseAsync(its);
        if (desk.Tabs.Count == 0) Close();
    }

    /// The button in the taskbar asks for the person, without taking the keyboard.
    private void Call(LiveModel its)
    {
        if (IsActive || new WindowInteropHelper(this).Handle is not (not 0 and var window)) return;
        var flash = new Flash { Size = (uint)Marshal.SizeOf<Flash>(), Window = window, How = 0x2 | 0xC, Times = 3 }; // FLASHW_TRAY, FLASHW_TIMERNOFG
        FlashWindowEx(ref flash);
    }
    [StructLayout(LayoutKind.Sequential)] private struct Flash { public uint Size; public nint Window; public uint How, Times, Every; }
    [DllImport("user32.dll")] private static extern bool FlashWindowEx(ref Flash its);
}
