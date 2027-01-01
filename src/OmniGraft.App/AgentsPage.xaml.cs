using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>The sessions that are open now, with what each is doing.</summary>
internal partial class AgentsPage : AppPage
{
    private static readonly TimeSpan LooksEvery = TimeSpan.FromSeconds(2);
    private readonly AgentsModel model;
    private readonly DispatcherTimer timer = new() { Interval = LooksEvery };

    public Action<Chat, string, StepPlace?> OpenChat { get; init; } = (_, _, _) => { };

    public Action OpenTerminals { get; init; } = () => { };
    private void ShowTerminals(object sender, RoutedEventArgs e) => OpenTerminals();
    /// How many are open in OmniGraft.
    public TerminalsModel? OwnTerminals
    {
        init
        {
            if (value is not { } its) return;
            TerminalsButton.Visibility = Visibility.Visible;
            Explain(TerminalsButton, its, nameof(TerminalsModel.Line));
        }
    }

    /// What is there now, for the pointer and for a screen reader.
    private static void Explain(Button button, object model, string line)
    {
        foreach (var to in new[] { ToolTipProperty, System.Windows.Automation.AutomationProperties.HelpTextProperty }) button.SetBinding(to, new System.Windows.Data.Binding(line) { Source = model, Mode = System.Windows.Data.BindingMode.OneWay });
    }

    public Action OpenPlanned { get; init; } = () => { };
    private void ShowPlanned(object sender, RoutedEventArgs e) => OpenPlanned();
    /// What is planned next.
    public Action OpenCrew { get; init; } = () => { };
    private void ShowCrew(object sender, RoutedEventArgs e) => OpenCrew();
    /// The line that leads to the person's own agents and the board.
    public CrewModel? Crew
    {
        init
        {
            if (value is not { } its) { CrewButton.Visibility = Visibility.Collapsed; return; }
            Explain(CrewButton, its, nameof(CrewModel.Line));
            CrewText.DataContext = its;
            Loaded += async (_, _) => await its.LoadAsync();
        }
    }

    public PlannedModel? Planned
    {
        init
        {
            if (value is not { } its) { PlannedButton.Visibility = PlannedText.Visibility = Visibility.Collapsed; return; }
            Explain(PlannedButton, its, nameof(PlannedModel.Line));
            PlannedText.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(PlannedModel.Line)) { Source = its, Mode = System.Windows.Data.BindingMode.OneWay });
        }
    }

    /// How many wait for the person, while this page is on screen. Null when it is left.
    public Action<int?> Waiting { get; init; } = _ => { };

    public AgentsPage(AgentsModel model)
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
        (Title, Wanted, Least) = (Phrase.Of("Agents"), new(620, 640), new(360, 300));
        InitializeComponent();
        Languages.Dress(this);
        model.Confirm = text => QuestionBox.Asks(Host, text);
        Root.SizeChanged += (_, _) => Fit();
        model.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(AgentsModel.Selected) or nameof(AgentsModel.EmptyText)) Fit(); };
        Fit();
        timer.Tick += async (_, _) => { if (!model.IsLooking && IsVisible && Host is { WindowState: not WindowState.Minimized }) await model.LookAsync(); };
        // The answer to a choice. What changes later by itself, with every agent that begins or ends, must not take the place of a newer message.
        // When Windows refuses, the choice changes a second time, and only the last one is answered.
        var choices = 0;
        if (model.Awake is { } awake) awake.PropertyChanged += async (_, e) =>
        {
            if (e.PropertyName != nameof(Awake.Choice)) return;
            var its = ++choices;
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
            await awake.Begun;
            UpdateLayout();
            if (its == choices && AwakeText.IsVisible && awake.Status.Length > 0) MainWindow.Announce(AwakeText);
        };
        model.Told += () => { if (IsActive) MainWindow.Announce(StatusText); };
        model.Left.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(LeftModel.ShortLine)) Fit(); };
        model.Stopped.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(StoppedModel.ShortLine)) Fit(); };
        // A row that moves gets a new container, and the keyboard goes to the list instead.
        var (inList, inMessage, later) = (false, false, false);
        AgentRow? chosen = null;
        model.Changing += () => (inList, inMessage, chosen) = (List.IsKeyboardFocusWithin, IsInMessage, model.Selected);
        model.HasChanged += Fit;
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
            hasLooked = true;
            if (!IsLoaded) return;
            timer.Start();
            if (wantsKeyboard && IsVisible) TakeKeyboard();
            wantsKeyboard = false;
        };
        model.HasChanged += () => { if (IsVisible) Waiting(model.Rows.Count(r => !r.IsGone && r.Agent is { State: AgentState.Waiting, IsBackground: false })); };
        IsVisibleChanged += (_, _) => { if (!IsVisible) Waiting(null); };
        AwakeBox.DropDownClosed += (_, _) => Fit();
        Closed += (_, _) => { timer.Stop(); model.Close(); Waiting(null); };
    }

    public static readonly DependencyProperty IsBesideProperty = DependencyProperty.Register(nameof(IsBeside), typeof(bool), typeof(AgentsPage));
    /// All about the chosen session stands beside the list, not under it.
    public bool IsBeside { get => (bool)GetValue(IsBesideProperty); set => SetValue(IsBesideProperty, value); }

    private void Fit()
    {
        var (width, height, shows) = (Root.ActualWidth, Root.ActualHeight, model.Selected is not null);
        IsBeside = width >= 760;
        Grid.SetColumn(Pane, IsBeside ? 1 : 0);
        Grid.SetRow(Pane, IsBeside ? 0 : 1);
        Grid.SetRowSpan(Pane, IsBeside ? 2 : 1);
        (Pane.Width, Pane.BorderThickness) = IsBeside ? (360, new Thickness(1, 0, 0, 0)) : (double.NaN, new Thickness(0, 1, 0, 0));
        var isShort = height < 420;
        (Bar.MaxHeight, PaneBody.Margin) = IsBeside ? (double.PositiveInfinity, new Thickness(20, 18, 20, 20)) : isShort ? (height * 0.42, new Thickness(24, 8, 24, 8)) : (height / 2, new Thickness(24, 12, 24, 12));
        // Its row says it too.
        PlaceText.Visibility = isShort && !IsBeside ? Visibility.Collapsed : Visibility.Visible;
        FitLeft(isShort, !IsBeside && shows, height < 760);
        FitMore(isShort && !IsBeside && shows ? MoreThere : MoreHere);
        // Before the part around it can go. One who is choosing there isn't interrupted, as long as it stays where it is seen.
        var awake = width < 560 && shows ? AwakeThere : AwakeHere;
        if (awake == AwakeHere || !AwakeBox.IsDropDownOpen) Move(AwakePart, awake, 16);
        Pane.Visibility = shows ? Visibility.Visible : Visibility.Collapsed;
        StepsPart.Visibility = IsBeside && model.Selected is { Steps.Count: > 0 } ? Visibility.Visible : Visibility.Collapsed;
        (Header.Margin, TitleText.FontSize) = isShort ? (new Thickness(24, 8, 24, 0), 18) : (new Thickness(24, 18, 24, 0), 24);
        // On the line of the title, which leaves the list one line more.
        var isInLine = isShort && width >= 380;
        DockPanel.SetDock(StatusText, isInLine ? Dock.Right : Dock.Bottom);
        StatusText.Margin = isInLine ? new(16, 0, 0, 0) : new(0, isShort ? 2 : 8, 0, 0);
        StatusText.MaxWidth = isInLine ? width - 130 : double.PositiveInfinity;
        StatusText.TextWrapping = isShort ? TextWrapping.NoWrap : TextWrapping.Wrap;
        // Under the title when it doesn't fit beside it.
        var isUnder = Phrase.Book is null ? width < 560 : width - (IsBeside ? Pane.Width : 0) < 760;
        DockPanel.SetDock(AwakeHere, isUnder ? Dock.Bottom : Dock.Right);
        AwakeHere.Margin = new(0, isUnder && awake == AwakeHere ? 8 : 0, 0, 0);
        AwakeBox.MinWidth = Math.Clamp(width - 48, 0, 150);
        Move(NoteText, model.EmptyText.Length > 0 ? NoteEmpty : !IsBeside && shows ? NoteThere : NoteHere, 12);
        NoteHere.Visibility = NoteHere.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void FitMore(Panel to)
    {
        if (MorePart.Parent == to) return;
        var focused = MorePart.IsKeyboardFocusWithin ? Keyboard.FocusedElement : null;
        ((Panel)MorePart.Parent).Children.Remove(MorePart);
        to.Children.Add(MorePart);
        MorePart.Margin = to == MoreThere ? new(0, 16, 0, 0) : new(26, 0, 24, 12);
        if (focused is null) return;
        Pane.Visibility = Visibility.Visible;
        UpdateLayout();
        focused.Focus();
    }

    /// Where there is little room, the button says it alone, and the list keeps the room above the chosen session.
    private void FitLeft(bool isShort, bool isUnder, bool isLow)
    {
        // Work that waits comes before what can be cleaned up.
        Arrange(StoppedPart, StoppedText, StoppedButton, Phrase.Of("_Continue…"), Phrase.Of("Continue: stopped sessions"), model.Stopped.ShortButton, model.Stopped.ShortLine, isShort);
        Arrange(LeftPart, LeftText, LeftButton, Phrase.Of("_Look at them…"), Phrase.Of("Look at them: programs left running"), model.Left.ShortButton, model.Left.ShortLine,
            // Both lines would leave the list less than one row.
            isShort || isUnder && isLow && model.Stopped.HasStopped);

        void Arrange(DockPanel part, TextBlock text, Button button, string word, string spoken, string shortWord, string shortSpoken, bool isShort)
        {
            var to = isShort && isUnder ? LeftThere : LeftHere;
            if (part.Parent != to)
            {
                var hadKeyboard = part.IsKeyboardFocusWithin;
                ((Panel)part.Parent).Children.Remove(part);
                if (part == StoppedPart) to.Children.Insert(0, part); else to.Children.Add(part);
                if (hadKeyboard) { UpdateLayout(); button.Focus(); }
            }
            text.Visibility = isShort ? Visibility.Collapsed : Visibility.Visible;
            part.Margin = to == LeftThere ? new(0, 16, 0, 0) : isShort ? new(24, 8, 24, 0) : new(24, 12, 24, 4);
            part.LastChildFill = !isShort;
            DockPanel.SetDock(button, isShort ? Dock.Left : Dock.Right);
            button.Content = isShort ? shortWord : word;
            System.Windows.Automation.AutomationProperties.SetName(button, isShort ? shortSpoken : spoken);
        }
    }

    private void ShowLeft(object sender, RoutedEventArgs e)
    {
        OpenLeft(model.Left);
        // It can be gone with the last of them.
        if (!LeftButton.IsVisible) FocusRow();
    }
    /// Replaced by tests, which can't close a dialog.
    public Action<LeftModel> OpenLeft { get; init; } = _ => { };

    private void ShowStopped(object sender, RoutedEventArgs e)
    {
        OpenStopped(model.Stopped);
        if (!StoppedButton.IsVisible) FocusRow();
    }
    public Action<StoppedModel> OpenStopped { get; init; } = _ => { };

    private void Move(FrameworkElement part, Panel to, double above)
    {
        if (part.Parent == to) return;
        var hadKeyboard = part.IsKeyboardFocusWithin || Held is Visual held && part.IsAncestorOf(held);
        ((Panel)part.Parent).Children.Remove(part);
        to.Children.Add(part);
        part.Margin = new(0, to != AwakeHere && to != NoteHere ? above : 0, 0, 0);
        if (!hadKeyboard) return;
        // The part it goes to can still be hidden from before.
        if (to == AwakeThere) Pane.Visibility = Visibility.Visible;
        UpdateLayout();
        GiveKeyboard(AwakeBox);
    }

    /// A message that is typed and not sent is found in its box, and those for other sessions by MainModel.IsAtWork.
    internal override LeftPage? Noted() => model.HasNews ? null : new() { Chosen = model.Selected?.Agent.Key ?? "", Scrolled = ListScroller?.VerticalOffset ?? 0 };

    private ScrollViewer? ListScroller => ChatWindow.Parts<ScrollViewer>(List).FirstOrDefault();

    protected override async Task PutBackAsync(LeftPage left)
    {
        AgentRow? Row() => model.Rows.FirstOrDefault(r => r.Agent.Key == left.Chosen);
        // A session that ended meanwhile never comes.
        for (var i = 0; i < 50 && left.Chosen.Length > 0 && Row() is null && !IsTouched; i++) await Task.Delay(200);
        if (IsTouched) return;
        if (Row() is { } row) model.Selected = row;
        await ScrollBackAsync(() => ListScroller, left.Scrolled);
    }

    /// Until the first look has shown what there is.
    private bool wantsKeyboard, hasLooked;
    public override void TimesChanged() => model.TimesChanged();
    public override void NamesChanged() => model.NamesChanged();
    public override void TakeKeyboard()
    {
        wantsKeyboard = !hasLooked;
        FocusRow();
        // Nothing else says that another page is here now.
        if (model.EmptyText.Length > 0) { UpdateLayout(); MainWindow.Announce(EmptyText); }
    }

    private void FocusRow()
    {
        List.UpdateLayout();
        if (model.Selected is not { } row) { AwakeBox.Focus(); return; }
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
    private bool IsInMessage => Held is DependencyObject its && (its == MessagePart || MessagePart.IsAncestorOf(its));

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
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = Phrase.Of("Add files to the message"), Multiselect = true };
        // Another session can have been chosen by itself meanwhile, such as when this one ended.
        if (dialog.ShowDialog(Host) == true && row is not null && model.Selected == row) AddHere(dialog.FileNames);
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
        Host.Activate();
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

    private async void OpenClaim(object sender, RoutedEventArgs e)
    {
        var place = ((ClaimLine)((FrameworkContentElement)sender).DataContext).Place;
        if (await model.ChatAsync() is { } chat && IsLoaded) OpenChat(chat, "", place);
    }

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

}
