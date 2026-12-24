using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>The sessions that are open now, with what each is doing.</summary>
internal partial class AgentsWindow : Window
{
    private static readonly TimeSpan LooksEvery = TimeSpan.FromSeconds(2);
    private readonly AgentsModel model;
    private readonly DispatcherTimer timer = new() { Interval = LooksEvery };

    public Action<Chat, string, StepPlace?> OpenChat { get; init; } = (_, _, _) => { };

    public AgentsWindow(AgentsModel model)
    {
        // Before the box takes it over, which would put the caret at the start while someone is typing.
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(model.Message) || MessageBoxText is not { IsKeyboardFocused: true } box || box.Text == model.Message) return;
            var after = box.Text.Length - box.CaretIndex;
            box.SetCurrentValue(TextBox.TextProperty, model.Message);
            box.CaretIndex = Math.Max(0, box.Text.Length - after);
        };
        DataContext = this.model = model;
        InitializeComponent();
        model.Confirm = text => MessageBox.Show(this, text, "OmniGraft", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) == MessageBoxResult.OK;
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        MinWidth = Math.Min(Math.Max(360, 240 * TextSize.Scale), SystemParameters.WorkArea.Width);
        Width = Math.Min(620 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MinHeight = Math.Min(Math.Max(300, 280 * TextSize.Scale), SystemParameters.WorkArea.Height);
        Height = Math.Min(600 * TextSize.Scale, SystemParameters.WorkArea.Height);
        Root.SizeChanged += (_, _) => Bar.MaxHeight = Root.ActualHeight / 2;
        timer.Tick += async (_, _) => { if (WindowState != WindowState.Minimized) await model.LookAsync(); };
        model.Told += () => { if (IsActive) MainWindow.Announce(StatusText); };
        // A row that moves gets a new container, and the keyboard goes to the list instead.
        var (inList, inMessage, later) = (false, false, false);
        AgentRow? chosen = null;
        model.Changing += () => (inList, inMessage, chosen) = (List.IsKeyboardFocusWithin, IsInMessage, model.Selected);
        model.HasChanged += () =>
        {
            // When another one was chosen by itself, or the box is gone, nobody may go on typing to that one or to the window.
            if (!(inList && (Keyboard.FocusedElement as ListBoxItem)?.Content != model.Selected || inMessage && (chosen != model.Selected || !model.HasMessages))) return;
            // Windows gives the keyboard back to the box when the person comes back, such as from the terminal where they closed the session.
            if (IsActive) FocusRow(); else later = true;
        };
        Activated += (_, _) =>
        {
            if (!later) return;
            later = false;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, FocusRow);
        };
        Loaded += async (_, _) =>
        {
            await model.LookAsync();
            if (!IsLoaded) return;
            timer.Start();
            FocusRow();
        };
        Closed += (_, _) => { timer.Stop(); model.Close(); };
    }

    private void FocusRow()
    {
        List.UpdateLayout();
        if (model.Selected is not { } row) return;
        List.ScrollIntoView(row);
        List.UpdateLayout();
        (List.ItemContainerGenerator.ContainerFromItem(row) as ListBoxItem)?.Focus();
    }

    private async void Go(object sender, RoutedEventArgs e)
    {
        await model.GoAsync();
        if (model.Problem.Length > 0 && IsLoaded) MainWindow.Announce(ProblemText);
    }

    private async void Stop(object sender, RoutedEventArgs e)
    {
        await model.StopAsync();
        if (model.Problem.Length > 0 && IsLoaded) MainWindow.Announce(ProblemText);
    }

    /// Also while another window has the keyboard.
    private bool IsInMessage => FocusManager.GetFocusedElement(this) is DependencyObject its && (its == MessagePart || MessagePart.IsAncestorOf(its));

    private async void Send(object sender, RoutedEventArgs e) => await FromButtonAsync(SendButton, model.SendAsync);
    private async void TakeBack(object sender, RoutedEventArgs e) => await FromButtonAsync(TakeBackButton, model.TakeBackAsync);

    /// The button is off or gone afterwards, which would leave the keyboard nowhere. It goes to the box, but not when the person went elsewhere meanwhile.
    private async Task FromButtonAsync(Button button, Func<Task> work)
    {
        var (hadKeyboard, row) = (button.IsKeyboardFocused, model.Selected);
        await work();
        if (hadKeyboard && IsActive && model.Selected == row && MessageBoxText.IsVisible && (Keyboard.FocusedElement is null or Window || Keyboard.FocusedElement == button)) MessageBoxText.Focus();
    }

    private void MessageKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control || e.Key == Key.Insert && Keyboard.Modifiers == ModifierKeys.Shift)
        {
            // Copied files have no text, so the box itself would do nothing.
            if (model.CanTakeFiles(model.Selected) && FilesIn(CopiedNow()) is { Count: > 0 } files) { e.Handled = true; AddHere(files); }
            return;
        }
        if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.Control) return;
        e.Handled = true;
        Send(sender, e);
    }

    private static IDataObject? CopiedNow()
    {
        // Another program can be using the clipboard.
        try { return Clipboard.ContainsText() ? null : Clipboard.GetDataObject(); }
        catch (System.Runtime.InteropServices.ExternalException) { return null; }
    }

    internal static IReadOnlyList<string> FilesIn(IDataObject? data)
    {
        try { return data?.GetDataPresent(DataFormats.FileDrop) == true && data.GetData(DataFormats.FileDrop) is string[] files ? files : []; }
        catch (System.Runtime.InteropServices.ExternalException) { return []; }
    }

    private void AddHere(IReadOnlyList<string> files) { if (model.Selected is { } row) Add(row, files, MessageBoxText.CaretIndex); }

    /// The caret goes behind them, where one goes on typing.
    private void Add(AgentRow row, IReadOnlyList<string> files, int? at)
    {
        var end = model.AddFiles(row, files, at);
        MessageBoxText.Focus();
        MessageBoxText.CaretIndex = Math.Min(end, MessageBoxText.Text.Length);
    }

    private void ChooseFile(object sender, RoutedEventArgs e)
    {
        var row = model.Selected;
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Add files to the message", Multiselect = true };
        // Another session can have been chosen by itself meanwhile, such as when this one ended.
        if (dialog.ShowDialog(this) == true && row is not null && model.Selected == row) AddHere(dialog.FileNames);
    }

    /// The session under the mouse, or else the chosen one.
    internal AgentRow? RowAt(object? source)
    {
        var at = source as DependencyObject;
        while (at is not null and not ListBoxItem) at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at);
        var row = (at as ListBoxItem)?.Content as AgentRow ?? model.Selected;
        return model.CanTakeFiles(row) ? row : null;
    }

    /// Never a move, after which the other program could delete the file.
    private void FilesOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        e.Handled = true;
        e.Effects = RowAt(e.OriginalSource) is null ? DragDropEffects.None
            : (e.AllowedEffects & DragDropEffects.Copy) != 0 ? DragDropEffects.Copy : e.AllowedEffects & DragDropEffects.Link;
    }

    private void FilesDropped(object sender, DragEventArgs e)
    {
        FilesOver(sender, e);
        if (!e.Handled || e.Effects == DragDropEffects.None || RowAt(e.OriginalSource) is not { } row || FilesIn(e.Data) is not { Count: > 0 } files) return;
        Activate();
        Add(row, files, null);
    }

    private string said = "";
    /// It is set at every look, and told only when it says something else.
    private void MessageSaid(object? sender, System.Windows.Data.DataTransferEventArgs e)
    {
        if (MessageText.Text == said) return;
        said = MessageText.Text;
        if (said.Length > 0 && IsActive) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => MainWindow.Announce(MessageText));
    }

    private async void Open(object sender, RoutedEventArgs e) { if (await model.ChatAsync() is { } chat && IsLoaded) OpenChat(chat, "", null); }

    private void OpenRow(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        Go(sender, e);
        e.Handled = true;
    }

    private void ListKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        if (Keyboard.Modifiers == ModifierKeys.Control) Open(sender, e);
        else Go(sender, e);
    }

    private void CloseWindow(object sender, ExecutedRoutedEventArgs e) => Close();
}
