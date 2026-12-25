using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Every account with its limits, and beside the list all about the one that is chosen.</summary>
internal partial class AccountsPage : AppPage
{
    public static readonly DependencyProperty IsNarrowProperty = DependencyProperty.Register(nameof(IsNarrow), typeof(bool), typeof(AccountsPage));
    public static readonly DependencyProperty CardColumnsProperty = DependencyProperty.Register(nameof(CardColumns), typeof(int), typeof(AccountsPage), new(2));
    public static readonly DependencyProperty IsTightProperty = DependencyProperty.Register(nameof(IsTight), typeof(bool), typeof(AccountsPage));

    private const double PaneWidth = 312;

    private readonly MainModel model;
    private AccountRow? chosen;
    internal AccountDrag Drag { get; }

    public AccountsPage(MainModel model)
    {
        DataContext = this.model = model;
        (Title, Wanted, Least) = ("Accounts", new(968, 780), new(360, 320));
        InitializeComponent();
        Actions = MakeActions();
        Drag = new(model, Scroller);
        model.Moved += (row, text) => { if (IsVisible) MainWindow.Tell(this, text); };
        Unloaded += (_, _) => Drag.Cancel();
        SizeChanged += (_, _) => Fit();
        Pane.Leave += () => Choose(null);
        FilterButton.Checked += (_, _) => FilterPart.Visibility = Visibility.Visible;
        FilterButton.Unchecked += (_, _) => { FilterPart.Visibility = Visibility.Collapsed; ShowFilters(); };
        ShowFilters();
        model.PropertyChanged += (_, _) =>
        {
            ShowFilters();
            // It was removed, or its app was hidden.
            if (chosen is not null && !model.Groups.Any(g => g.Listed.Contains(chosen))) Choose(null);
            ExplainMark();
        };
        ExplainMark();
        model.RefreshAnswered += () => MainWindow.Announce(RefreshText);
    }

    /// Everything that can be done with one account, in the order of the menu. A new one needs a group, and is then in the menu and in the pane.
    internal IReadOnlyList<AccountAction> Actions { get; }

    /// Usage moves under the name when there isn't room beside it.
    public bool IsNarrow { get => (bool)GetValue(IsNarrowProperty); set => SetValue(IsNarrowProperty, value); }
    /// A limit gets two lines when one would be cut off.
    public bool IsTight { get => (bool)GetValue(IsTightProperty); set => SetValue(IsTightProperty, value); }
    /// How many cards fit beside each other.
    public int CardColumns { get => (int)GetValue(CardColumnsProperty); set => SetValue(CardColumnsProperty, value); }
    /// The account shown beside the list.
    internal AccountRow? Chosen => chosen;

    private IReadOnlyList<AccountAction> MakeActions() =>
    [
        new("Open", "\uE756", _ => "Open _terminal as this account", r => r.OpensApart, async r => await model.OpenTerminalAsync(r)),
        new("Open", "\uE838", _ => "Open terminal in _another folder…", r => r.OpensApart, r => { if (HiddenNames.MayShowReal(Host)) new TerminalFolderDialog(Host, model, r).ShowDialog(); }),
        new("Open", "\uE774", r => r.BrowserAction, r => r.OpensApart, OpenBrowser),
        new("Open", "\uE8B7", _ => "Show _folder", r => r.IsExtra, async r => await model.DoAsync(b => b.ShowFolder(r.Account), null, "The folder couldn’t be opened.")),
        new("Open", "\uE711", _ => "_Close…", r => r.CanClose, async r => { if (AccountTray.Confirm(Host, r, "Close")) await model.CloseAsync(r); }),
        new("Open", "\uE7E8", _ => "_Quit…", r => r.CanQuit, async r => { if (AccountTray.Confirm(Host, r, "Quit")) await model.QuitAsync(r); }),
        new("Limits", "\uE72C", _ => "Refr_esh usage", r => r.ChecksUsage, async r => await model.RefreshOneAsync(r)),
        new("Limits", "\uE9D2", _ => "L_imits in detail…", r => r.HasLimits, r => new LimitWindow(Host, model, r).ShowDialog()),
        new("Limits", "\uE90E", _ => "Status _line in the terminal…", r => !r.Account.LimitsOnly, r => { if (HiddenNames.MayShowReal(Host)) new StatusLineDialog(Host, model, r).ShowDialog(); }),
        new("Account", "\uE77B", r => r.SignInAction, r => r.SignsIn, r => new BrowserSignInDialog(Host, new(model, r)).ShowDialog()),
        new("Account", "\uE8EC", _ => "Colour, ta_gs and note…", _ => true, r => { if (HiddenNames.MayShowReal(Host)) new DetailsDialog(Host, model, r).ShowDialog(); }),
        new("Account", "\uE713", _ => "Terminal _options…", r => r.OpensApart, r => { if (HiddenNames.MayShowReal(Host)) new StartDialog(Host, model, r).ShowDialog(); }),
        new("Account", "\uE943", _ => "S_hort command and project folders…", r => r.OpensApart, r => { if (HiddenNames.MayShowReal(Host)) new ShortDialog(Host, model, r).ShowDialog(); }),
        new("Account", "\uE8AC", _ => "Re_name…", r => r.IsExtra, r => { if (HiddenNames.MayShowReal(Host)) NameDialog.Rename(Host, model, r).ShowDialog(); }),
        new("Arrange", "\uE74A", _ => "Move _up", r => r.ShowsMove, async r => await MoveAsync(r, up: true)) { Keys = "Alt+Up" },
        new("Arrange", "\uE74B", _ => "Move do_wn", r => r.ShowsMove, async r => await MoveAsync(r, up: false)) { Keys = "Alt+Down" },
        new("Arrange", "\uE8E5", _ => "Create _desktop shortcut", r => r.OpensApart, async r => await model.DoAsync(b => b.CreateShortcut(r.Account), () => $"A shortcut to “{r.Name}” is on your desktop.", "The shortcut couldn’t be created.")),
        new("Remove", "\uE74D", _ => "_Remove…", r => r.IsExtra, r => { if (HiddenNames.MayShowReal(Host)) new RemoveDialog(Host, model, r).ShowDialog(); }) { IsLast = true },
    ];

    private async void OpenBrowser(AccountRow row)
    {
        string? problem = null;
        // The first time, the person should know what the folder will hold.
        if (model.HasBrowser(row) && (problem = await model.OpenBrowserAsync(row)) is null) return;
        new BrowserDialog(Host, model, row, problem).ShowDialog();
    }

    /// The widths are those before the text size counts, as the whole page is made larger.
    private void Fit()
    {
        var shows = chosen is not null;
        var beside = shows && ActualWidth >= 920;
        var fills = shows && ActualWidth < 560;
        PaneColumn.Width = new(beside ? PaneWidth : 0);
        Grid.SetColumn(Pane, beside ? 1 : 0);
        Pane.Width = fills ? double.NaN : PaneWidth;
        Pane.HorizontalAlignment = fills ? HorizontalAlignment.Stretch : HorizontalAlignment.Right;
        Pane.Visibility = shows ? Visibility.Visible : Visibility.Collapsed;
        // What is under it can't be reached by the keyboard either.
        Body.Visibility = fills ? Visibility.Hidden : Visibility.Visible;
        // Nor what is partly under it, as nobody would see where the keyboard is.
        KeyboardNavigation.SetTabNavigation(Body, shows && !beside ? KeyboardNavigationMode.None : KeyboardNavigationMode.Continue);
        if (shows && !beside && Has(Body)) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { if (IsCovered && Has(Body)) Pane.TakeKeyboard(); });
        var width = ActualWidth - PaneColumn.Width.Value;
        // The words would push Add account out of the window. The tooltip and a screen reader still have them.
        NamesText.Visibility = width < 560 ? Visibility.Collapsed : Visibility.Visible;
        (IsNarrow, IsTight, CardColumns) = (width < 720, width < 500, Math.Max(1, (int)((width - 48) / 350)));
        // What came of a refresh gets a line of its own when it would push the title away.
        var below = width < 620;
        (int row, int column, int span) = below ? (1, 0, 3) : (0, 1, 1);
        Grid.SetRow(RefreshText, row);
        Grid.SetColumn(RefreshText, column);
        Grid.SetColumnSpan(RefreshText, span);
        RefreshText.HorizontalAlignment = below ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        RefreshText.Margin = below ? new(0, 4, 0, 0) : new(16, 4, 12, 0);
        ExplainMark();
    }

    /// Says what the mark on the bars is, once: above the list, or beside it where that can't be seen or has no bars.
    private void ExplainMark()
    {
        var rows = model.Groups.SelectMany(g => g.Listed).ToList();
        var key = MarkKey.For(rows.Where(r => r.IsFolded).Select(r => r.Tightest).Concat(model.Rings ? [] : rows.Where(r => !r.IsFolded).SelectMany(r => r.Limits)));
        BarKey.Content = key;
        Pane.BarKey.Content = chosen is not null && (key is null || IsCovered) ? MarkKey.For(chosen.Limits) : null;
        // The details lie over a part of it then and say the same. Its room stays, so the list doesn't move.
        BarKey.Visibility = Pane.BarKey.Content is null ? Visibility.Visible : Visibility.Hidden;
    }

    private bool IsCovered => chosen is not null && PaneColumn.Width.Value == 0;
    /// Also while another window is in front, such as a question about this account.
    private bool Has(Visual part) => Held is Visual held && part.IsAncestorOf(held);

    public override void TakeKeyboard() { if (IsCovered) Pane.TakeKeyboard(); else base.TakeKeyboard(); }

    /// Shows all about one account, or closes that part.
    internal void Choose(AccountRow? row)
    {
        if (chosen == row) return;
        var (before, hadKeyboard) = (chosen, Has(Pane));
        if (before is not null) before.IsChosen = false;
        chosen = row;
        if (row is not null) row.IsChosen = true;
        Pane.Show(row, Actions);
        Fit();
        // Back to the button that opened it, unless it went elsewhere on this page meanwhile, such as to the search.
        if (row is null && hadKeyboard) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { if (chosen is null && !(Held is UIElement { IsVisible: true } held && IsAncestorOf(held))) GiveKeyboard(before is not null && DetailsButton(before) is { IsVisible: true } button ? button : AddButton); });
    }

    private Button? DetailsButton(AccountRow row) => Parts(Scroller).OfType<Button>().FirstOrDefault(b => b.DataContext == row && Equals(b.Tag, "Details"));

    internal static IEnumerable<DependencyObject> Parts(DependencyObject whole)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(whole); i++)
        {
            var part = VisualTreeHelper.GetChild(whole, i);
            yield return part;
            foreach (var inner in Parts(part)) yield return inner;
        }
    }

    private static AccountRow Row(object sender) => (AccountRow)((FrameworkElement)sender).DataContext;

    private void ToggleDetails(object sender, RoutedEventArgs e)
    {
        var row = Row(sender);
        Choose(chosen == row ? null : row);
        if (chosen is not null) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, Pane.TakeKeyboard);
    }

    /// For pictures: as if the mouse held the fifth Claude account over the third one.
    internal void ShowDrag()
    {
        var listed = model.Groups[0].Listed;
        UpdateLayout();
        // First, as scrolling looks again where the mouse is. The mark is above what is brought on screen.
        Parts(Scroller).OfType<Button>().First(b => b.DataContext == listed[2]).BringIntoView(new(0, -160, 1, 260));
        UpdateLayout();
        Drag.Hold(listed[4], listed[2], after: false, upright: model.ShowsCards && CardColumns > 1);
    }

    private void ShowNamed(object sender, RoutedEventArgs e)
    {
        var row = ((StripLine)((FrameworkElement)sender).DataContext).Row;
        Choose(row);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { DetailsButton(row)?.BringIntoView(); Pane.TakeKeyboard(); });
    }

    private void PressRow(object sender, MouseButtonEventArgs e) => Drag.Press(Row(sender), e.GetPosition(Scroller), e.StylusDevice is not null);

    private static bool IsAlt(KeyEventArgs e) => (e.Key == Key.System ? e.SystemKey : e.Key) is Key.LeftAlt or Key.RightAlt;
    private void LeaveAlt(object sender, KeyEventArgs e) { if (IsAlt(e)) menuRow = null; }

    /// Alt with an arrow moves the account the keyboard is at, in the list or in its details. With a menu open, it is the one of the menu.
    private void MoveKey(object sender, KeyEventArgs e)
    {
        // Pressed anew. That it was let go can have been told to another window.
        if (IsAlt(e) && !e.IsRepeat && menu?.IsOpen != true) menuRow = null;
        if (Keyboard.Modifiers != ModifierKeys.Alt || e.Key != Key.System || e.SystemKey is not (Key.Up or Key.Down)) return;
        if (menuRow is null && (Held as FrameworkElement)?.DataContext is not (AccountRow or ActionLine)) return;
        e.Handled = true;
        _ = MoveHeldAsync(e.SystemKey == Key.Up);
    }

    internal Task MoveHeldAsync(bool up)
    {
        var row = menuRow ?? (Held as FrameworkElement)?.DataContext switch { AccountRow its => its, ActionLine line => line.Row, _ => null };
        // Its row goes elsewhere.
        if (menu is not null) menu.IsOpen = false;
        return row is null ? Task.CompletedTask : MoveAsync(row, up);
    }

    private async Task MoveAsync(AccountRow row, bool up)
    {
        if (row.IsExtra && !row.ShowsMove) MainWindow.Tell(this, model.SortNote);
        // The row may be made anew, and the keyboard would lose its place.
        List<Button> Buttons() => Parts(Scroller).OfType<Button>().Where(b => b.DataContext == row).ToList();
        var at = Held is Button held ? Buttons().IndexOf(held) : -1;
        await model.MoveAsync(row, up);
        UpdateLayout();
        if (Buttons() is not { Count: > 0 } buttons) return;
        if (at >= 0 && at < buttons.Count && !Has(Pane)) GiveKeyboard(buttons[at]);
        // The whole row, not only its button.
        ((FrameworkElement)VisualTreeHelper.GetParent(buttons[0])).BringIntoView(new(0, -60, 1, 140));
    }

    private void ChooseRow(object sender, MouseButtonEventArgs e) { if (Drag.Chooses(Row(sender))) Choose(Row(sender)); }

    private void ShowMenu(object sender, ContextMenuEventArgs e)
    {
        e.Handled = true;
        // The keyboard asks for it without a place.
        OpenMenu((FrameworkElement)sender, byKeyboard: e.CursorLeft < 0);
    }

    /// The open one, and its account. Alt alone closes a menu, so the account counts until Alt is let go.
    private ContextMenu? menu;
    private AccountRow? menuRow;

    internal ContextMenu OpenMenu(FrameworkElement line, bool byKeyboard)
    {
        var its = line.ContextMenu = MenuFor(Row(line));
        its.PlacementTarget = line;
        if (byKeyboard) its.Placement = System.Windows.Controls.Primitives.PlacementMode.Center;
        its.PreviewKeyDown += MoveKey;
        its.Closed += (_, _) =>
        {
            if (menu != its) return;
            menu = null;
            if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) menuRow = null;
        };
        (menu, menuRow) = (its, Row(line));
        its.IsOpen = true;
        return its;
    }

    internal ContextMenu MenuFor(AccountRow row)
    {
        var menu = new ContextMenu { LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale) };
        foreach (var group in ActionGroup.Of(Actions, row))
        {
            if (menu.Items.Count > 0) menu.Items.Add(new Separator());
            foreach (var line in group.Lines)
            {
                var icon = new TextBlock { Text = line.Icon };
                icon.SetResourceReference(StyleProperty, "Glyph");
                var item = new MenuItem { Header = line.Label, Icon = icon, InputGestureText = line.Action.Keys };
                item.Click += (_, _) => line.Action.Do(row);
                menu.Items.Add(item);
            }
        }
        return menu;
    }

    private async void Open(object sender, RoutedEventArgs e) => await model.OpenAsync(Row(sender));

    private void PaneOpens(object sender, RoutedEventArgs e) { if (chosen is { } row) _ = model.OpenAsync(row); }

    private void AddAccount(object sender, RoutedEventArgs e) => Add();
    private void ShowNames(object sender, RoutedEventArgs e) { model.HideNames = false; GiveKeyboard(AddButton); }
    public void Add() { if (model.ShowsList) NameDialog.Add(Host, model).ShowDialog(); }

    private void NoteChanged(object? sender, DataTransferEventArgs e)
    {
        // Only an answer the person waits for. It has to be on screen before it can be read out.
        // The row's other changes come here as well, and must not repeat it.
        if (sender is not TextBlock { DataContext: AccountRow row } text || Equals(text.Tag, row.Answer)) return;
        text.Tag = row.Answer;
        // A window about the limits of this account reads it out itself.
        if (row.Answer.Length > 0 && Host?.OwnedWindows.OfType<LimitWindow>().Any() != true) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => MainWindow.Announce(row == chosen && !text.IsVisible ? Pane.Saying(row.Answer) ?? text : text));
    }

    private async void ShowFaultPage(object sender, RoutedEventArgs e)
    {
        // Never an address that came with the answer.
        var group = (AppGroup)((FrameworkContentElement)sender).DataContext;
        if (ServiceStatus.PageOf(group.Provider) is not { } page) return;
        try { await Task.Run(() => News.OpenPage(page)); }
        // Stands beside the link until the fault is shown again, a minute later at most.
        catch (Exception ex) when (ex is not OutOfMemoryException) { group.Fault = $"The page couldn’t be opened. It is at {page}"; }
    }

    private void UpdateNoteChanged(object? sender, DataTransferEventArgs e)
    {
        // The other changes of the group come here as well, every minute at least.
        if (sender is not TextBlock text || Equals(text.Tag, text.Text)) return;
        text.Tag = text.Text;
        if (text.Text.Length > 0) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => MainWindow.Announce(text));
    }

    private async void OpenAgain(object sender, RoutedEventArgs e) => await model.ClaudeUpdates.OpenAgainAsync();
    private async void CloseStray(object sender, RoutedEventArgs e) => await model.ClaudeUpdates.CloseStrayAsync();
    private void KeepStray(object sender, RoutedEventArgs e) => model.ClaudeUpdates.KeepStray();

    private void Fold(object sender, RoutedEventArgs e) { Row(sender).Fold(); ExplainMark(); }
    private void ShowAll(object sender, RoutedEventArgs e) => model.ShowAll();
    private async void Refresh(object sender, RoutedEventArgs e) => await model.RefreshAsync(asked: true);

    /// Open while something is left out, so that it is clear why.
    private void ShowFilters() { if (model.LeavesOut) FilterButton.IsChecked = true; }

    private void Find(object sender, RoutedEventArgs e)
    {
        if (!model.CanSearch) return;
        // The box would be under it.
        if (IsCovered) Choose(null);
        FilterButton.IsChecked = true;
        UpdateLayout();
        SearchBox.Focus();
        SearchBox.SelectAll();
    }
    private void SearchKey(object sender, KeyEventArgs e) { if (e.Key == Key.Escape && model.Search.Length > 0) { model.Search = ""; e.Handled = true; } }

    private void LeavePane(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || chosen is null) return;
        e.Handled = true;
        Choose(null);
    }

    private void PutImportOff(object sender, RoutedEventArgs e)
    {
        // Both buttons go, so the keyboard goes back past them to the end of the list.
        for (var i = 0; i < 2 && Keyboard.FocusedElement is Button at && at.DataContext == model; i++) at.MoveFocus(new(FocusNavigationDirection.Previous));
        model.PutImportOff();
    }

    private async void Import(object sender, RoutedEventArgs e)
    {
        var withLogins = false;
        if (model.SavedLogins is { Count: > 0 } names)
        {
            var answer = QuestionBox.Ask(Host,
                $"Bring the saved logins for {(HiddenNames.Hides ? names.Count == 1 ? "1 account" : $"{names.Count} accounts" : string.Join(", ", names))} too, so you don’t have to sign in again?\n\n"
                + "Quit Codex Account Switcher first, and stop using it for these accounts afterwards: a login used by both apps can stop working.\n\n"
                + "Choose No to add only the names and sign in to each once.",
                "Import accounts", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (answer == MessageBoxResult.Cancel) return;
            withLogins = answer == MessageBoxResult.Yes;
        }
        await model.ImportAsync(withLogins);
    }

    private async void TryAgain(object sender, RoutedEventArgs e)
    {
        await model.LoadAsync();
        await Task.WhenAll(model.PollAsync(), model.RefreshAsync());
    }
}

/// <summary>The button that shows and hides all about an account. A screen reader can tell which of both it is now.</summary>
internal sealed class DetailsButton : Button
{
    public static readonly DependencyProperty IsOpenProperty = DependencyProperty.Register(nameof(IsOpen), typeof(bool), typeof(DetailsButton), new(false, (on, e) =>
        UIElementAutomationPeer.FromElement((UIElement)on)?.RaisePropertyChangedEvent(ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty, StateOf((bool)e.OldValue), StateOf((bool)e.NewValue))));

    public bool IsOpen { get => (bool)GetValue(IsOpenProperty); set => SetValue(IsOpenProperty, value); }

    private static ExpandCollapseState StateOf(bool open) => open ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(DetailsButton its) : ButtonAutomationPeer(its), IExpandCollapseProvider
    {
        public override object? GetPattern(PatternInterface pattern) => pattern == PatternInterface.ExpandCollapse ? this : base.GetPattern(pattern);
        public ExpandCollapseState ExpandCollapseState => StateOf(its.IsOpen);
        public void Expand() { if (!its.IsOpen) its.OnClick(); }
        public void Collapse() { if (its.IsOpen) its.OnClick(); }
    }
}
