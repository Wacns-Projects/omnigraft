using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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
        (Title, Wanted, Least) = (Phrase.Of("Accounts"), new(968, 780), new(360, 320));
        InitializeComponent();
        Languages.Dress(this);
        Actions = MakeActions();
        TypedText.Keep(SearchBox);
        Drag = new(model, Scroller);
        model.Moved += (row, text) => { if (IsVisible) MainWindow.Tell(this, text); };
        Unloaded += (_, _) => Drag.Cancel();
        SizeChanged += (_, _) => Fit();
        Pane.Leave += () => Choose(null);
        Pane.Keeps += model.KeepPeople;
        Pane.OpensPage += async (row, page) => { if (await model.OpenPageAsync(page) is { Length: > 0 } problem) row.SayAsked(() => $"{problem} {Phrase.Of($"It is at {page}")}"); };
        Pane.Restarts += r => End([r], restarts: true, [], gently: true);
        FilterButton.Checked += (_, _) => FilterPart.Visibility = Visibility.Visible;
        FilterButton.Unchecked += (_, _) => { FilterPart.Visibility = Visibility.Collapsed; ShowFilters(); };
        ShowFilters();
        model.PropertyChanged += (_, _) =>
        {
            ShowFilters();
            // It was removed, or its app was hidden.
            if (chosen is not null && !model.Groups.Any(g => g.Listed.Contains(chosen))) Choose(null);
            ExplainMark();
            // The words beside the bars came or changed.
            if (Phrase.Book is not null && Needed() != needed) Fit();
        };
        ExplainMark();
        StartSeveral();
        GuidePart.Adds += Add;
        GuidePart.Imports += () => Import(GuidePart, new());
        GuidePart.Left += TakeKeyboard;
        Activated += (_, _) => LookAtLinks();
        model.PropertyChanged += (_, _) => DressAdd();
        DressAdd();
        model.RefreshAnswered += () => { if (model.PanelIsOpen) Messages.Told(RefreshText); else MainWindow.Announce(RefreshText); };
    }

    internal void LookAtLinks() => LinkBox.Look(() => ChatGptLinkBox.Look(() => AntigravityLinkBox.Look(() => ClaudeCodeLinkBox.Look(model.LookAgainAtLinks))));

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
        new(SeveralWork.Open, "\uE756", _ => Phrase.Of("Open _terminal as this account"), r => r.OpensApart && !r.IsInTerminal, async r => await model.OpenTerminalAsync(r)),
        new(SeveralWork.Open, "\uE756", _ => Phrase.Of("Open terminal in OmniGraft"), r => r.OpensApart && !r.PageIsOn, async r => { if (HiddenNames.MayShowReal(Host)) await model.OpenHereAsync(r); }),
        new(SeveralWork.Open, "\uE838", _ => Phrase.Of("Open terminal in _another folder…"), r => r.OpensApart && !r.PageIsOn, r => { if (HiddenNames.MayShowReal(Host)) new TerminalFolderDialog(Host, model, r).ShowDialog(); }),
        new(SeveralWork.Open, "\uE8EA", _ => Phrase.Of("Remote control from your phone…"), r => r.OpensApart && AppParts.HasRemoteControl(r.Provider), r => { if (HiddenNames.MayShowReal(Host)) new TerminalFolderDialog(Host, model, r, forRemote: true).ShowDialog(); }),
        new(SeveralWork.Open, "\uE756", _ => Phrase.Of("Open terminal in Linux"), r => r.OpensApart && Linux.CanUse(r.Account) && model.HasLinux, async r => await model.OpenLinuxAsync(r)),
        new(SeveralWork.Open, "\uE774", r => r.BrowserAction, r => r.OpensApart && AppParts.HasPage(r.Provider), r => OpenBrowser(r)),
        new(SeveralWork.Open, "\uE753", r => r.Provider == Provider.Claude ? Phrase.Of("Chats, pro_jects and artifacts online…") : Phrase.Of("Usage and chats online…"), r => OnlinePages.CanHave(r.Account), OpenOnline),
        new(SeveralWork.Open, "\uE774", r => r.PageAction, r => r.HasOwnPage, async r => await model.OpenPageAsync(r)),
        new(SeveralWork.Open, "\uE71A", _ => Phrase.Of("Stop we_b page…"), r => r.PageIsOn, async r => { if (QuestionBox.Asks(Host, MainModel.StopPageQuestion(r), image: MessageBoxImage.Question)) await model.StopPageAsync(r); }),
        new(SeveralWork.Open, "\uE8B7", _ => Phrase.Of("Show _folder"), _ => true, async r => await model.DoAsync(b => b.ShowFolder(r.Account), null, Phrase.Of("The folder couldn’t be opened."))),
        // Every letter of it is taken.
        new(SeveralWork.Open, "\uE777", _ => Phrase.Of("Restart…"), r => r.CanQuit, r => End([r], restarts: true, [], gently: r.CanRestartOld)),
        new(SeveralWork.Open, "\uE711", _ => Phrase.Of("_Close…"), r => r.CanClose, r => End([r], restarts: false, [])),
        new(SeveralWork.Open, "\uE7E8", _ => Phrase.Of("_Quit…"), r => r.CanQuit, async r => { if (AccountTray.Confirm(Host, r)) await model.QuitAsync(r); }),
        new(SeveralWork.Limits, "\uE72C", _ => Phrase.Of("Refr_esh usage"), r => r.ChecksUsage, async r => await model.RefreshOneAsync(r)),
        new(SeveralWork.Limits, "\uE9D2", _ => Phrase.Of("L_imits in detail…"), r => r.HasLimits, r => new LimitWindow(Host, model, r).ShowDialog()),
        new(SeveralWork.Limits, "\uE90E", _ => Phrase.Of("Status _line in the terminal…"), r => !r.Account.LimitsOnly && AppParts.HasStatusLine(r.Provider), r => { if (HiddenNames.MayShowReal(Host)) new StatusLineDialog(Host, model, r).ShowDialog(); }),
        new(SeveralWork.Limits, "\uE9D9", _ => Phrase.Of("Own figures…"), _ => true, r => { if (HiddenNames.MayShowReal(Host)) new OwnFiguresDialog(Host, model, r).ShowDialog(); }),
        new(SeveralWork.Account, "\uE77B", r => r.SignInAction, r => r.SignsIn, r => new BrowserSignInDialog(Host, new(model, r)).ShowDialog()),
        new(SeveralWork.Account, "\uE8FA", _ => Phrase.Of("Keep this sign-in as an account…"), r => LoginMove.CanMove(r.Account) && r.SignIn is { SignedIn: true }, r => { if (HiddenNames.MayShowReal(Host)) NameDialog.Keep(Host, model, r).ShowDialog(); }),
        new(SeveralWork.Account, "\uE8EC", _ => Phrase.Of("Colour, ta_gs and note…"), _ => true, r => { if (HiddenNames.MayShowReal(Host)) new DetailsDialog(Host, model, r).ShowDialog(); }),
        new(SeveralWork.Account, "\uE713", _ => Phrase.Of("Terminal _options…"), r => r.OpensApart, r => { if (HiddenNames.MayShowReal(Host)) new StartDialog(Host, model, r).ShowDialog(); }),
        new(SeveralWork.Account, "\uE90F", _ => Phrase.Of("Settings and per_missions…"), r => CodeSettings.Has(r.Account), r => { if (HiddenNames.MayShowReal(Host)) new CodeSettingsDialog(Host, model, r).ShowDialog(); }),
        new(SeveralWork.Account, "\uE943", _ => Phrase.Of("S_hort command and project folders…"), r => r.OpensApart, r => { if (HiddenNames.MayShowReal(Host)) new ShortDialog(Host, model, r).ShowDialog(); }),
        new(SeveralWork.Account, "\uE8F2", _ => Phrase.Of("Share con_versations…"), r => ChatShares.CanShare(r.Account) && model.CanShareWith(r).Count > 0, r => { if (HiddenNames.MayShowReal(Host)) new ShareDialog(Host, model, r).ShowDialog(); }),
        new(SeveralWork.Account, "\uE8B8", _ => Phrase.Of("Share setup…"), r => model.SetupSources(r).Count > 0 || model.HasSetupOfAnother(r), r => { if (HiddenNames.MayShowReal(Host)) new SetupDialog(Host, model, r).ShowDialog(); }),
        new(SeveralWork.Account, "\uE8DE", r => model.PlaceOf(r) is null ? Phrase.Of("Move its files…") : Phrase.Of("Move its files back"), model.CanMoveFiles, MoveFiles),
        new(SeveralWork.Account, "\uE753", _ => Phrase.Of("Google Cloud project…"), r => GoogleProject.CanSet(r.Account), r => { if (HiddenNames.MayShowReal(Host)) new ProjectDialog(Host, model, r).ShowDialog(); }),
        new(SeveralWork.Account, "\uE8D7", _ => Phrase.Of("Login file…"), r => LoginFile.Has(r.Account) && r.SignIn is { SignedIn: true }, r => { if (HiddenNames.MayShowReal(Host)) new LoginFileDialog(Host, model, r).ShowDialog(); }),
        new(SeveralWork.Account, "\uE90F", _ => Phrase.Of("Repair command sandbox…"), r => LoginFile.Has(r.Account), async r => { if (QuestionBox.Asks(Host, MainModel.RepairQuestion, image: MessageBoxImage.Question)) await model.RepairSandboxAsync(r); }),
        new(SeveralWork.Account, "\uE8AC", _ => Phrase.Of("Re_name…"), r => r.IsExtra, r => { if (HiddenNames.MayShowReal(Host)) NameDialog.Rename(Host, model, r).ShowDialog(); }),
        new(ActionGroup.Arrange, "\uE74A", _ => Phrase.Of("Move _up"), r => r.ShowsMove, async r => await MoveAsync(r, up: true)) { Keys = KeyCombination.InWords("Alt+Up") },
        new(ActionGroup.Arrange, "\uE74B", _ => Phrase.Of("Move do_wn"), r => r.ShowsMove, async r => await MoveAsync(r, up: false)) { Keys = KeyCombination.InWords("Alt+Down") },
        new(ActionGroup.Arrange, "\uE8E5", _ => Phrase.Of("Create _desktop shortcut"), r => r.OpensApart, async r => await model.DoAsync(b => b.CreateShortcut(r.Account), () => Phrase.Of($"A shortcut to “{r.Name}” is on your desktop."), Phrase.Of("The shortcut couldn’t be created."))),
        new(SeveralWork.Remove, "\uE74D", _ => Phrase.Of("_Remove…"), r => r.IsExtra, r => { if (!HiddenNames.MayShowReal(Host)) return; OnlineWindow.CloseOf(r.Account); new RemoveDialog(Host, model, r).ShowDialog(); }) { IsLast = true },
    ];

    private async void OpenBrowser(AccountRow row, string? page = null)
    {
        string? problem = null;
        // The first time, the person should know what the folder will hold.
        if (model.HasBrowser(row) && (problem = await model.OpenBrowserAsync(row, page)) is null) return;
        new BrowserDialog(Host, model, row, problem, page).ShowDialog();
    }

    private void OpenOnline(AccountRow row)
    {
        if (HiddenNames.MayShowReal(Host) && Host is { } host) OnlineWindow.Show(host, model, row, page => OpenBrowser(row, page));
    }

    /// How wide the list has to be for the bars to stand beside the names. In English that is known. The words of other languages are measured, so that none is cut.
    /// Below is what they need under the names. With less, each bar gets a line of its own.
    private (double Beside, double Below) Needed()
    {
        const double usual = 720, tight = 500, names = 190, edges = 48 + 32 + 2, bar = 40 + 3 * 12, gaps = 16 + 16, more = 6 + 34, padding = 26, least = 76;
        if (Phrase.Book is null) return (usual, tight);
        var rows = model.Groups.SelectMany(g => g.Listed).ToList();
        var limits = rows.SelectMany(r => r.Limits).ToList();
        if (limits.Count == 0) return (usual, tight);
        var face = AppFont.Drawn(this);
        var bold = new Typeface(face.FontFamily, face.Style, FontWeights.SemiBold, face.Stretch);
        double Widest(IEnumerable<string> texts, double size, Typeface with) => texts.Distinct().Select(t => new FormattedText(t, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, with, size, Brushes.Black, 1).Width).DefaultIfEmpty().Max();
        var below = Math.Ceiling(edges + bar + Widest(limits.Select(l => l.Name), 12, face) + Widest(limits.Select(l => l.LeftText), 12, bold) + Widest(limits.Select(l => l.Resets), 12, face));
        var beside = Math.Ceiling(below + names + gaps + Math.Max(least, Widest(rows.Select(r => r.Action), 14, face) + padding) + more + (rows.Any(r => r.CanFold) ? more : 0));
        return (Math.Max(usual, beside), Math.Max(tight, below));
    }
    private (double Beside, double Below) needed;

    /// The widths are those before the text size counts, as the whole page is made larger.
    private void Fit()
    {
        var hasRoom = ActualWidth >= 920;
        var shows = chosen is not null || IsPicking && (hasRoom || opensSeveral);
        var beside = shows && hasRoom;
        var fills = shows && ActualWidth < 560;
        PaneColumn.Width = new(beside ? PaneWidth : 0);
        foreach (var part in new Control[] { Pane, SeveralPane })
        {
            Grid.SetColumn(part, beside ? 1 : 0);
            part.Width = fills ? double.NaN : PaneWidth;
            part.HorizontalAlignment = fills ? HorizontalAlignment.Stretch : HorizontalAlignment.Right;
            part.Visibility = shows && part == Shown ? Visibility.Visible : Visibility.Collapsed;
        }
        // Where both have the answer, the key for messages copies it once.
        AutomationProperties.SetLiveSetting(PickAnswer, SeveralPane.IsVisible ? AutomationLiveSetting.Off : AutomationLiveSetting.Polite);
        if (SeveralPane.IsVisible) KeepAge(AnswerAge);
        PickBar.Visibility = IsPicking && !hasRoom ? Visibility.Visible : Visibility.Collapsed;
        SeveralPane.SayLeave(IsCovered ? Phrase.Of("Back to the list") : Phrase.Of("Stop choosing several"));
        // What is under it can't be reached by the keyboard either.
        Body.Visibility = fills ? Visibility.Hidden : Visibility.Visible;
        // Nor what is partly under it, as nobody would see where the keyboard is.
        KeyboardNavigation.SetTabNavigation(Body, shows && !beside ? KeyboardNavigationMode.None : KeyboardNavigationMode.Continue);
        if (shows && !beside && Has(Body)) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { if (IsCovered && Has(Body)) TakeKeyboard(); });
        var width = ActualWidth - PaneColumn.Width.Value;
        // The words would push Add account out of the window. The tooltip and a screen reader still have them.
        NamesText.Visibility = width < 560 ? Visibility.Collapsed : Visibility.Visible;
        var isShort = width < (Phrase.Book is not null ? 660 : model.HideNames ? 435 : 380);
        (AddWords.Visibility, AddIcon.Visibility) = (isShort ? Visibility.Collapsed : Visibility.Visible, isShort ? Visibility.Visible : Visibility.Collapsed);
        needed = Needed();
        (IsNarrow, IsTight, CardColumns) = (width < needed.Beside, width < needed.Below, Math.Max(1, (int)((width - 48) / 350)));
        // What came of a refresh gets a line of its own when it would push the title away.
        var below = width < 620 || Phrase.Book is not null && IsNarrow;
        (int row, int column, int span) = below ? (1, 0, 3) : (0, 1, 1);
        Grid.SetRow(RefreshText, row);
        Grid.SetColumn(RefreshText, column);
        Grid.SetColumnSpan(RefreshText, span);
        // A title that is too long ends in dots there, and the buttons stay whole.
        Grid.SetColumnSpan(Heading, below ? 2 : 1);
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

    private Control Shown => IsPicking ? SeveralPane : Pane;
    private bool IsCovered => (chosen is not null || IsPicking && opensSeveral) && PaneColumn.Width.Value == 0;
    /// Also while another window is in front, such as a question about this account.
    private bool Has(Visual part) => Held is Visual held && part.IsAncestorOf(held);

    internal override LeftPage? Noted() => IsPicking || model.HasSearchAside ? null : new()
    {
        Search = model.Search, Chosen = chosen is null ? "" : MainModel.Key(chosen.Account), ShowsFilters = FilterButton.IsChecked == true,
        Scrolled = Scroller.VerticalOffset, FirstTop = Pane.PaneScroller.VerticalOffset, Opened = [.. model.AllRows.Where(r => r.IsOpened).Select(r => MainModel.Key(r.Account))],
    };

    protected override async Task PutBackAsync(LeftPage left)
    {
        if (model.Search.Length == 0) model.Search = left.Search;
        if (left.ShowsFilters) FilterButton.IsChecked = true;
        foreach (var row in model.AllRows.Where(r => !r.IsOpened && left.Opened.Contains(MainModel.Key(r.Account))).ToList()) row.Fold();
        if (left.Chosen.Length > 0 && chosen is null && !IsPicking && !IsTouched) Choose(Listed.FirstOrDefault(r => MainModel.Key(r.Account) == left.Chosen));
        await Task.WhenAll(ScrollBackAsync(() => Scroller, left.Scrolled), chosen is null ? Task.CompletedTask : ScrollBackAsync(() => Pane.PaneScroller, left.FirstTop));
    }

    public override void TakeKeyboard() { if (!IsCovered) base.TakeKeyboard(); else if (IsPicking) SeveralPane.TakeKeyboard(); else Pane.TakeKeyboard(); }

    /// Shows all about one account, or closes that part.
    internal void Choose(AccountRow? row)
    {
        if (chosen == row) return;
        StopPicking();
        var (before, hadKeyboard) = (chosen, Has(Pane));
        if (before is not null) before.IsChosen = false;
        chosen = row;
        if (row is not null) row.IsChosen = true;
        Pane.Show(row, Actions);
        Fit();
        // Back to the button that opened it, unless it went elsewhere on this page meanwhile, such as to the search.
        if (row is null && hadKeyboard) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { if (chosen is null && !(Held is UIElement { IsVisible: true } held && IsAncestorOf(held))) GiveKeyboard(before is not null && DetailsButton(before) is { IsVisible: true } button ? button : AddButton); });
    }

    private Button? DetailsButton(AccountRow row) => Parts(Scroller).OfType<Button>().FirstOrDefault(b => b.DataContext == row && Equals(b.Tag, "details"));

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
        if (PickByKey(e)) return;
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
        // With the box for choosing several.
        List<ButtonBase> Buttons() => Parts(Scroller).OfType<ButtonBase>().Where(b => b.DataContext == row).ToList();
        var at = Held is ButtonBase held ? Buttons().IndexOf(held) : -1;
        await model.MoveAsync(row, up);
        UpdateLayout();
        if (Buttons() is not { Count: > 0 } buttons) return;
        if (at >= 0 && at < buttons.Count && !Has(Pane)) GiveKeyboard(buttons[at]);
        // The whole row, not only its button.
        ((FrameworkElement)VisualTreeHelper.GetParent(buttons.OfType<Button>().First())).BringIntoView(new(0, -60, 1, 140));
    }

    private void ChooseRow(object sender, MouseButtonEventArgs e) 
    {
        if (!Drag.Chooses(Row(sender))) return;
        var keys = Keyboard.Modifiers;
        if (keys.HasFlag(ModifierKeys.Shift) && CanPick) PickTo(Row(sender));
        else if (keys.HasFlag(ModifierKeys.Control) && CanPick || IsPicking) Pick(Row(sender));
        else Choose(Row(sender));
    }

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
        // The answer for all of them is read out at the end, where that stands. One from its details has it here.
        if (model.Several.IsAbout(row) && (IsPicking || row != model.Several.One)) return;
        // A window about the limits of this account reads it out itself.
        if (row.Answer is not { Length: > 0 } answer || Host?.OwnedWindows.OfType<LimitWindow>().Any() == true) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            // The next one came before this could be read out, and is read out by itself.
            if (Equals(text.Tag, answer)) MainWindow.Announce(row == chosen && !text.IsVisible ? Pane.Saying(answer) ?? text : text);
        });
    }

    private async void InstallClaude(object sender, RoutedEventArgs e) => await model.ClaudeInstaller.RunAsync(question => QuestionBox.Asks(Host, question, image: MessageBoxImage.Question));
    private void StopInstallingClaude(object sender, RoutedEventArgs e) => model.ClaudeInstaller.Stop();

    private async void ShowFaultPage(object sender, RoutedEventArgs e)
    {
        // Never an address that came with the answer.
        var group = (AppGroup)((FrameworkContentElement)sender).DataContext;
        if (ServiceStatus.PageOf(group.Provider) is not { } page) return;
        // Stands beside the link until the fault is shown again, a minute later at most.
        if (await model.OpenPageAsync(page) is { Length: > 0 } problem) group.Fault = $"{problem} {Phrase.Of($"It is at {page}")}";
    }

    private void Fold(object sender, RoutedEventArgs e) { Row(sender).Fold(); ExplainMark(); }
    private void ShowAll(object sender, RoutedEventArgs e) => model.ShowAll();
    private async void Refresh(object sender, RoutedEventArgs e) => await model.RefreshAsync(asked: true);

    /// Open while something is left out, so that it is clear why.
    private void ShowFilters() { if (model.LeavesOut) FilterButton.IsChecked = true; }

    private void Find(object sender, RoutedEventArgs e)
    {
        if (!model.CanSearch) return;
        // The box would be under it.
        if (IsCovered) Leave();
        FilterButton.IsChecked = true;
        UpdateLayout();
        SearchBox.Focus();
        SearchBox.SelectAll();
    }
    private void SearchKey(object sender, KeyEventArgs e) { if (e.Key == Key.Escape && model.Search.Length > 0) { model.Search = ""; e.Handled = true; } }

    private void LeavePane(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || !HasMore) return;
        e.Handled = true;
        Leave();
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
                (HiddenNames.Hides ? Phrase.Count(names.Count, $"Bring the saved logins for 1 account too, so you don’t have to sign in again?", $"Bring the saved logins for {Numbers.Count(names.Count):count} accounts too, so you don’t have to sign in again?")
                    : Phrase.Of($"Bring the saved logins for {string.Join(Phrase.Comma, names)} too, so you don’t have to sign in again?")) + "\n\n"
                + Phrase.Of("Quit the other tool first, and stop using it for these accounts afterwards: a login used by both can stop working.") + "\n\n"
                + Phrase.Of("Choose No to add only the names and sign in to each once."),
                Phrase.Of("Import accounts"), MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (answer == MessageBoxResult.Cancel) return;
            withLogins = answer == MessageBoxResult.Yes;
        }
        await model.ImportAsync(withLogins);
    }

    /// While the guide shows the next step in the accent colour, nothing else has it.
    private void DressAdd()
    {
        if (Equals(AddButton.Tag, model.ShowsGuide)) return;
        AddButton.Tag = model.ShowsGuide;
        AddButton.SetResourceReference(StyleProperty, model.ShowsGuide ? typeof(Button) : "AccentButtonStyle");
        AddIcon.SetResourceReference(TextBlock.ForegroundProperty, model.ShowsGuide ? "TextFillColorPrimaryBrush" : "TextOnAccentFillColorPrimaryBrush");
    }

    internal void ShowGuide()
    {
        if (IsCovered) Leave();
        Scroller.ScrollToTop();
        UpdateLayout();
        if (GuidePart.IsVisible) GuidePart.TakeKeyboard();
    }

    private async void TryAgain(object sender, RoutedEventArgs e)
    {
        await model.LoadAsync();
        await Task.WhenAll(model.PollAsync(), model.RefreshAsync());
    }

    internal Func<string?> AskPlace { get; set; } = () => new Microsoft.Win32.OpenFolderDialog { Title = Phrase.Of("Choose a folder for the files of this account") } is var dialog && dialog.ShowDialog() == true ? dialog.FolderName : null;

    private async void MoveFiles(AccountRow row)
    {
        string? to = null;
        if (model.PlaceOf(row) is null)
        {
            if (AskPlace() is not { } folder) return;
            to = folder;
        }
        if (QuestionBox.Asks(Host, to is null ? Phrase.Of($"Move the files of {row.FullName} back into OmniGraft’s folder?") : Phrase.Of($"Move the files of {row.FullName} there, with its sign-in and conversations? The drive has to be there whenever you open the account."), image: MessageBoxImage.Question))
            await model.MoveFilesAsync(row, to);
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
