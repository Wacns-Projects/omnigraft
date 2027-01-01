using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>One conversation that is held here. Two of them can stand side by side.</summary>
internal partial class LivePane : UserControl
{
    private static readonly string[] Pictured = [".png", ".jpg", ".jpeg", ".gif", ".webp"];
    private LiveModel? model;
    private LiveAsk? shown;
    private DispatcherTimer? locked;
    private Window? window;
    /// The end is kept in sight until the person scrolls away from it.
    private bool isAtEnd = true;
    private int recalled;
    private double seen;

    /// Asked before the first one begins. Replaced by the window.
    public Func<bool> Accepts { get; set; } = () => true;
    public Action<LiveModel> Copies { get; set; } = _ => { };
    public Action<LiveModel> Beside_ { get; set; } = _ => { };
    /// Whether the person can see it now.
    internal Func<bool> IsInFront { get; set; }
    /// Where a picture from the clipboard is kept until it is sent.
    public Func<BitmapSource, string?> Keep { get; set; } = PastedPictures.Save;

    public LivePane()
    {
        IsInFront = () => window is { IsActive: true, WindowState: not WindowState.Minimized };
        InitializeComponent();
        Languages.Dress(this);
        TypedText.Keep(DraftBox);
        DataContextChanged += (_, _) => Take(DataContext as LiveModel);
        SizeChanged += (_, _) => FitHeight();
        DataObject.AddPastingHandler(DraftBox, Pasted);
        CommandManager.AddPreviewCanExecuteHandler(DraftBox, (_, e) => { if (e.Command == ApplicationCommands.Paste && HasPicture()) { e.CanExecute = e.Handled = true; } });
        CommandManager.AddPreviewExecutedHandler(DraftBox, (_, e) => { if (e.Command == ApplicationCommands.Paste && HasPicture()) { e.Handled = true; PastePicture(); } });
        IsVisibleChanged += (_, _) => Watch();
        Loaded += (_, _) => { if (Window.GetWindow(this) is not { } of || of == window) return; window = of; of.Activated += Again; of.StateChanged += Again; Watch(); };
        Unloaded += (_, _) => { locked?.Stop(); if (window is { } of) { of.Activated -= Again; of.StateChanged -= Again; } window = null; };
    }

    /// With little height, as with large text, a question takes the place of the message box, or its buttons would be out of sight.
    private void FitHeight()
    {
        // Before it has a size nothing is low. Otherwise a question would have all the room for a moment, and count as seen whole.
        var isLow = ActualHeight is > 0 and < 460;
        // What can be written along scrolls with the rest then, or nothing of what it asks for would be in sight.
        var place = isLow ? AskAll : AskEnd;
        if (WhyPart.Parent != place) { ((Panel)WhyPart.Parent).Children.Remove(WhyPart); place.Children.Insert(isLow ? AskAll.Children.Count : 0, WhyPart); }
        Foot.Visibility = isLow && model?.HasAsk == true ? Visibility.Collapsed : Visibility.Visible;
        (Foot.MaxHeight, AskPart.MaxHeight) = (Math.Max(120, ActualHeight * 0.5), isLow ? double.PositiveInfinity : Math.Max(140, ActualHeight * 0.45));
    }

    private void Take(LiveModel? next)
    {
        if (model is not null) { model.PropertyChanged -= Changed; ((INotifyCollectionChanged)model.Rows).CollectionChanged -= Grown; }
        (model, recalled, isAtEnd) = (next, 0, true);
        if (next is null) return;
        next.PropertyChanged += Changed;
        ((INotifyCollectionChanged)next.Rows).CollectionChanged += Grown;
        FitNew();
        FitOpening();
        FitHeight();
        LookAtAsk();
        ToEnd();
    }

    private void Changed(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(LiveModel.AsksAboutFolder): FitNew(); break;
            case nameof(LiveModel.Ask): FitHeight(); LookAtAsk(); break;
            case nameof(LiveModel.Problem) when model?.Problem.Length > 0: Say(model.IsNew ? BeginProblem : ProblemText); break;
            case nameof(LiveModel.Ending) when model?.Ending.Length > 0: Say(EndingText); break;
            case nameof(LiveModel.IsOpening): FitOpening(); break;
        }
    }
    private void Say(UIElement text) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => MainWindow.Announce(text));
    /// What it starts with was read already.
    private void FitOpening() => WhoCard.IsEnabled = MayCard.IsEnabled = BeginButton.IsEnabled = model?.IsOpening != true;
    private void FitNew() => TrustLine.Visibility = model?.AsksAboutFolder == true ? Visibility.Visible : Visibility.Collapsed;

    // The conversation.

    private ScrollViewer? scroller;
    private ScrollViewer? Scroller => scroller ??= Inside(List);
    private static ScrollViewer? Inside(DependencyObject whole)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(whole); i++)
            if (VisualTreeHelper.GetChild(whole, i) is var part && (part as ScrollViewer ?? Inside(part)) is { } found) return found;
        return null;
    }
    private void Grown(object? sender, NotifyCollectionChangedEventArgs e) { if (isAtEnd) ToEnd(); }
    private void ToEnd() => Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { if (isAtEnd) Scroller?.ScrollToEnd(); });
    private void Scrolled(object sender, ScrollChangedEventArgs e)
    {
        if (e.OriginalSource != Scroller) return;
        // What was said grew, or the person moved.
        if (e.ExtentHeightChange != 0 || e.ViewportHeightChange != 0) { if (isAtEnd) Scroller?.ScrollToEnd(); }
        else isAtEnd = e.VerticalOffset >= e.ExtentHeight - e.ViewportHeight - 4;
    }

    private static StepRow RowOf(object sender) => (StepRow)((FrameworkElement)sender).DataContext;
    private void ToggleRow(object sender, RoutedEventArgs e) => Toggle(RowOf(sender));
    private static void Toggle(StepRow row) { if (row.IsOpen) row.Close(); else if (row.HasMore) row.Open([.. row.Texts.Select(t => t.Step.Text)], ""); }
    private void ListKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.OriginalSource is not ListBoxItem || List.SelectedItem is not StepRow row) return;
        Toggle(row);
        e.Handled = true;
    }
    private static string TextOf(StepRow row) => string.Join("\n\n", row.Texts.Select(t => t.Step.Text));
    private void RowMenuOpens(object sender, RoutedEventArgs e) => CopyItem.IsEnabled = QuoteItem.IsEnabled = List.SelectedItem is StepRow { Texts.Count: > 0 };
    private void CopyRow(object sender, RoutedEventArgs e) { if (List.SelectedItem is StepRow row) try { Clipboard.SetText(TextOf(row)); } catch (System.Runtime.InteropServices.ExternalException) { } }
    private void QuoteRow(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is not StepRow row) return;
        model?.Quote(TextOf(row));
        WriteOn();
    }
    private void WriteOn() { DraftBox.Focus(); DraftBox.CaretIndex = DraftBox.Text.Length; }

    // How it begins.

    private void ChooseFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Phrase.Of("Folder for the agent") };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true && model is { } its) its.Folder = dialog.FolderName;
    }
    private async void Begin(object sender, RoutedEventArgs e) => await BeginAsync();
    internal async Task BeginAsync()
    {
        if (model is not { } its || !Accepts()) return;
        if (await its.BeginAsync() && its == model) _ = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, WriteOn);
    }

    // The message box.

    private async void Send(object sender, RoutedEventArgs e) => await SendAsync();
    internal async Task SendAsync()
    {
        if (model is not { CanSend: true } its || !Accepts()) return;
        (recalled, isAtEnd) = (0, true);
        await its.SendAsync();
        if (its == model && its.Draft.Length > 0) DraftBox.CaretIndex = DraftBox.Text.Length;
    }
    private async void SendNext(object sender, RoutedEventArgs e) { if (model is { } its && Accepts()) await its.SendNextAsync(); }
    private async void Stop(object sender, RoutedEventArgs e) => await StopAsync();
    internal async Task StopAsync() { if (model is { } its) await its.StopAsync(); }

    private async void DraftKey(object sender, KeyEventArgs e)
    {
        if (model is not { } its) return;
        // A key that only chooses among the signs of an input method doesn't send.
        if (e.Key == Key.Enter && Keyboard.Modifiers is ModifierKeys.None or ModifierKeys.Control) { e.Handled = true; await SendAsync(); return; }
        if (e.Key == Key.Escape && its.CanStop) { e.Handled = true; await StopAsync(); return; }
        // Only from a box that is empty or still shows an earlier one.
        if (e.Key is not (Key.Up or Key.Down) || Keyboard.Modifiers != ModifierKeys.None || (recalled == 0 && DraftBox.Text.Length > 0)) return;
        if (e.Key == Key.Up ? DraftBox.GetLineIndexFromCharacterIndex(DraftBox.CaretIndex) > 0 : DraftBox.GetLineIndexFromCharacterIndex(DraftBox.CaretIndex) < DraftBox.LineCount - 1) return;
        if (its.Recall(ref recalled, e.Key == Key.Up ? 1 : -1) is not { } text) return;
        e.Handled = true;
        its.Draft = text;
        DraftBox.CaretIndex = DraftBox.Text.Length;
    }

    private static WaitingMessage WaitingOf(object sender) => (WaitingMessage)((FrameworkElement)sender).DataContext;
    private void EditWaiting(object sender, RoutedEventArgs e) { model?.Edit(WaitingOf(sender)); WriteOn(); }
    private void RemoveWaiting(object sender, RoutedEventArgs e) => model?.Remove(WaitingOf(sender));
    private void SendEarlier(object sender, RoutedEventArgs e) => model?.Earlier(WaitingOf(sender));
    private void RemovePicture(object sender, RoutedEventArgs e) => model?.Pictures.Remove((SentPicture)((FrameworkElement)sender).DataContext);

    private void AddPicture(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = Phrase.Of("Pictures for the agent"), Multiselect = true, Filter = $"{Phrase.Of("Pictures")}|{string.Join(";", Pictured.Select(p => "*" + p))}" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) model?.AddPictures(dialog.FileNames);
    }

    private static bool HasPicture() { try { return Clipboard.ContainsImage() && !Clipboard.ContainsText(); } catch (System.Runtime.InteropServices.ExternalException) { return false; } }
    private void PastePicture()
    {
        try { if (Clipboard.GetImage() is { } picture && Keep(picture) is { } file) model?.AddPictures([file]); }
        catch (System.Runtime.InteropServices.ExternalException) { }
    }
    private void Pasted(object sender, DataObjectPastingEventArgs e) { if (e.DataObject.GetData(DataFormats.FileDrop) is string[] files) { e.CancelCommand(); Given(files); } }
    private void OverDraft(object sender, DragEventArgs e) { if (e.Data.GetDataPresent(DataFormats.FileDrop)) { e.Effects = DragDropEffects.Copy; e.Handled = true; } }
    private void DropOnDraft(object sender, DragEventArgs e) { if (e.Data.GetData(DataFormats.FileDrop) is string[] files) { e.Handled = true; Given(files); } }

    /// Pictures go along, and of everything else the agent gets the path, which it can read for itself.
    internal void Given(string[] files)
    {
        if (model is not { } its) return;
        var isPicture = files.ToLookup(f => Pictured.Contains(Path.GetExtension(f).ToLowerInvariant()));
        its.AddPictures(isPicture[true]);
        if (isPicture[false].Any()) its.Draft = $"{its.Draft}{(its.Draft.Length > 0 && !char.IsWhiteSpace(its.Draft[^1]) ? " " : "")}{string.Join(" ", isPicture[false].Select(f => $"\"{f}\""))} ";
        WriteOn();
    }

    // What it asks.

    private void LookAtAsk()
    {
        if (model?.Ask == shown && shown is not null) return;
        locked?.Stop();
        (shown, seen) = (model?.Ask, 0);
        if (shown is not { } its) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (shown != its) return;
            AskScroller.ScrollToTop();
            AskScroller.UpdateLayout();
            LookAtAll();
            MainWindow.Announce(AskTitle);
        });
        Watch();
    }
    internal void Again(object? sender, EventArgs e) => Watch();
    /// From when it can be seen, and anew each time the window comes to the front: a click that was meant for something else, or only for the window, can't answer.
    private void Watch()
    {
        locked?.Stop();
        if (shown is not { } its) return;
        its.Lock();
        if (!IsVisible || !IsInFront()) return;
        locked = new DispatcherTimer { Interval = AskWindow.Lock };
        locked.Tick += (sender, _) => { ((DispatcherTimer)sender!).Stop(); if (shown != its || !IsVisible || !IsInFront()) return; its.Unlock(); LookAtAll(); };
        locked.Start();
    }
    private void AskScrolled(object sender, ScrollChangedEventArgs e)
    {
        if (e.OriginalSource != AskScroller) return;
        // While the window finds its size, more can have been there for a moment than anybody saw.
        if (shown is { IsUnlocked: false } && e.ViewportHeightChange < 0) seen = 0;
        LookAtAll();
    }
    private void LookAtAll()
    {
        // Behind another window nobody saw it. A short one is seen whole at once.
        if (shown is null || AskScroller.ViewportHeight <= 0 || !IsVisible || !IsInFront()) return;
        // A jump to the end leaves out what is between.
        if (AskScroller.VerticalOffset <= seen + 1) seen = Math.Max(seen, AskScroller.VerticalOffset + AskScroller.ViewportHeight);
        if (shown.IsUnlocked && seen >= AskScroller.ExtentHeight - 1) shown.SeenAll();
    }
    private async void Answer(object sender, RoutedEventArgs e) { if (model is { } its) await its.AnswerAsync((LiveAskButton)((FrameworkElement)sender).DataContext); }

    // The whole.

    private void ShowMore(object sender, RoutedEventArgs e) => (MoreButton.ContextMenu.DataContext, MoreButton.ContextMenu.PlacementTarget, MoreButton.ContextMenu.IsOpen) = (model, MoreButton, true);
    private void Branch(object sender, RoutedEventArgs e) { if (model is { } its) Copies(its); }
    private void Beside(object sender, RoutedEventArgs e) { if (model is { } its) Beside_(its); }
}

/// <summary>Pictures that were pasted, as files that an app can read. They go when OmniGraft starts the next time, as an app can still read one after it was sent.</summary>
internal static class PastedPictures
{
    private const string Named = "omnigraft-pasted-";
    public static string? Save(BitmapSource picture)
    {
        try
        {
            var file = Path.Combine(Path.GetTempPath(), $"{Named}{Guid.NewGuid():N}.png");
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(picture));
            using var to = File.Create(file);
            png.Save(to);
            return file;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException) { return null; }
    }

    public static void Clear()
    {
        try { foreach (var file in new DirectoryInfo(Path.GetTempPath()).EnumerateFiles(Named + "*.png").Where(f => f.LastWriteTimeUtc < DateTime.UtcNow.AddHours(-1)).ToList()) file.Delete(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
