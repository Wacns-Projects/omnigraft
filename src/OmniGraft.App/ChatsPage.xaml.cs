using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Every past conversation on this PC, and the search in them.</summary>
internal partial class ChatsPage : AppPage
{
    public static readonly DependencyProperty IsNarrowProperty =
        DependencyProperty.Register(nameof(IsNarrow), typeof(bool), typeof(ChatsPage));

    private readonly ChatsModel model;
    /// The keyboard's place went while another window was in use.
    private bool lost;
    /// What the list shows now.
    private (string, string?, GroupBy) asked;

    /// Shows a conversation. With a place, it was found there by these words; otherwise they are empty.
    public Action<Chat, string, StepPlace?> OpenChat { get; init; } = (_, _, _) => { };
    public Action StartChat { get; init; } = () => { };
    private void StartNew(object sender, RoutedEventArgs e) => StartChat();

    public ChatsPage(ChatsModel model)
    {
        DataContext = this.model = model;
        asked = Asked;
        (ChoosePackage, ChooseNewPackage) = (AskForPackage, AskForNewPackage);
        (ChooseExport, Confirm) = (AskForExport, (title, text) => QuestionBox.Asks(Host, text, title));
        (Title, Wanted, Least) = (Phrase.Of("Conversations", "a page"), new(720, 760), new(360, 380));
        InitializeComponent();
        Languages.Dress(this);
        TypedText.Keep(SearchBox);
        // Its picture has no letter to underline.
        AccessKeyManager.Register("R", RefreshButton);
        SizeChanged += (_, _) => Fit();
        FilterButton.Checked += (_, _) => Fit();
        FilterButton.Unchecked += (_, _) => Fit();
        model.PropertyChanged += (_, e) =>
        {
            // Open when something is left out, so that it is clear why. It can be closed again, and the line under it says it then.
            if (e.PropertyName is nameof(ChatsModel.Account) or nameof(ChatsModel.View)) { if (LeftOut.Length > 0 && LeftOut != FilterText.Text) FilterButton.IsChecked = true; Fit(); }
        };
        OnceLoaded(() => model.LoadAsync());
        Activated += (_, _) => model.LookAgain();
        model.Shown += KeepPlace;
        model.Shown += Fit;
        model.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(ChatsModel.Search) or nameof(ChatsModel.Account) or nameof(ChatsModel.Group)) ShowStart(); };
        // Windows tells a screen reader only when asked to.
        model.Told += () => Say(model.EmptyText.Length > 0 ? EmptyText : StatusText);
        model.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(ChatsModel.Kept)) ShowKept(); };
        model.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(ChatsModel.ExportAnswer) && model.ExportAnswer.Length > 0) Say(ExportText); };
        model.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(ChatsModel.Problem) && model.Problem.Length > 0) Say(ProblemText); };
        // Later, because Windows is still handing over the keyboard here, or a click gives it a place of its own.
        Activated += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (!lost || !IsActive) return;
            lost = false;
            if (Held is not UIElement { IsVisible: true } held || held == Host || IsInList(held)) FindPlace();
        });
        // The page lives as long as the app, so an old answer would stand here for days, and new conversations would never come.
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) { firstBefore = FirstOnScreen(leaves: true); model.ForgetAnswers(); }
            else Dispatcher.BeginInvoke(DispatcherPriority.Loaded, ComeBack);
        };
        model.Showing += () => anchor = isComingBack ? FirstOnScreen() : null;
        model.Shown += () => { if (anchor is { } place) Return(place); };
        Closed += (_, _) => { helpers?.Close(); secrets?.Close(); map?.Close(); model.Close(); };
    }

    public Task<Chat?> FindAsync(ChatLink link) => model.FindAsync(link);

    /// Large text on a small screen would leave no room for a row, so the space around the rest goes to the list.
    private void Fit()
    {
        var (width, isShort) = (ActualWidth, ActualHeight < 420);
        IsNarrow = width < 620;
        var isTiny = width < 380;
        TitleRow.Margin = isShort ? new(24, 8, 24, 6) : new(24, 18, 24, 14);
        TitleText.FontSize = isTiny ? 18 : 24;
        ImportArrow.Visibility = isTiny ? Visibility.Collapsed : Visibility.Visible;
        NewWord.Visibility = width < 760 ? Visibility.Collapsed : Visibility.Visible;
        Footer.Padding = isShort ? new(24, 6, 24, 6) : new(24, 12, 24, 12);
        // The search gets a line of its own. With hardly any height it takes the place of the title, which the menu shows too.
        var isAlone = IsNarrow && isShort && !isTiny;
        (var row, var column, var span, SearchPart.MaxWidth, SearchPart.Margin) = !IsNarrow ? (0, 1, 1, 640, new Thickness(24, 0, 16, 0))
            : isAlone ? (0, 0, 2, double.PositiveInfinity, new Thickness(0, 0, 8, 0)) : (1, 0, 3, double.PositiveInfinity, new Thickness(0, isShort ? 6 : 12, 0, 0));
        TitleText.Visibility = isAlone ? Visibility.Collapsed : Visibility.Visible;
        var closed = IsNarrow && FilterButton.IsChecked != true;
        // With hardly any height the list needs its line, and it comes with the filters.
        var looksForSecrets = model.CanLookForSecrets && !(isShort && closed);
        MapButton.Visibility = SecretsButton.Visibility = looksForSecrets ? Visibility.Visible : Visibility.Collapsed;
        (StatusText.TextWrapping, StatusText.MaxWidth) = isShort ? (model.IsIncomplete ? TextWrapping.Wrap : TextWrapping.NoWrap, Math.Max(100, width - 48 - (model.KeepText.Length > 0 ? 250 : 0) - (model.IsSearching ? 70 : model.CanSearchHelpers ? 190 : looksForSecrets ? 220 : 0))) : (TextWrapping.Wrap, double.PositiveInfinity);
        AppFont.SetMost(StatusText, isShort ? 34 : double.PositiveInfinity);
        Grid.SetRow(SearchPart, row);
        Grid.SetColumn(SearchPart, column);
        Grid.SetColumnSpan(SearchPart, span);
        FilterButton.Visibility = IsNarrow ? Visibility.Visible : Visibility.Collapsed;
        Boxes.Visibility = closed ? Visibility.Collapsed : Visibility.Visible;
        FilterText.Text = LeftOut;
        FilterText.Visibility = closed && LeftOut.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowButtons();
    }

    /// Which conversations the choices leave.
    private string LeftOut => string.Join(Phrase.Comma, new[] { model.AccountChoices.Skip(1).FirstOrDefault(a => a.Key == model.Account).Value, model.ViewChoices.Skip(1).FirstOrDefault(v => v.Key == model.View).Value }.Where(n => n is { Length: > 0 })) is { Length: > 0 } names ? Phrase.Of($"Only {names}.") : "";

    public bool IsNarrow { get => (bool)GetValue(IsNarrowProperty); set => SetValue(IsNarrowProperty, value); }

    /// The answer stands where it was asked for: above for those that are deleted soon, otherwise beside the buttons for the chosen ones.
    private void ShowKept()
    {
        var (here, other) = isKeepingEnding ? (KeptAboveText, KeptText) : (KeptText, KeptAboveText);
        (here.Text, other.Text) = (model.Kept, "");
        if (model.Kept.Length > 0) Say(here);
    }
    private bool isKeepingEnding;

    /// It has to be on screen before it can be read out.
    private void Say(UIElement text) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { if (text.IsVisible) MainWindow.Announce(text); });

    private (string, string?, GroupBy) Asked => (model.Search, model.Account, model.Group);

    /// Other rows begin at the first one, or at the chosen one. The list would stay as far down as it was, and the newest wouldn't be seen.
    private void ShowStart()
    {
        // The box of accounts is only being filled anew.
        if (model.Account is null || asked == Asked) return;
        asked = Asked;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if ((model.Selected ?? model.Rows.FirstOrDefault()) is { } row) List.ScrollIntoView(row);
        });
    }

    private bool isComingBack;
    private (ChatRow Row, double Top)? anchor;
    /// While the page isn't shown.
    private (ChatRow Row, double Top)? firstBefore;

    private async void ComeBack()
    {
        if (!IsVisible || isComingBack) return;
        isComingBack = true;
        try { await model.LoadIfOldAsync(); }
        finally { isComingBack = false; }
    }

    /// Where the person was reading. Nothing at the very top, where new ones may come in above.
    /// <param name="leaves">The page goes away just now, and everything in it still has its place.</param>
    private (ChatRow, double)? FirstOnScreen(bool leaves = false)
    {
        if (!IsVisible && !leaves) return null;
        if (!leaves) List.UpdateLayout();
        if (ChatWindow.Parts<ScrollViewer>(List).FirstOrDefault() is not { VerticalOffset: > 0 }) return null;
        return ChatWindow.Parts<ListBoxItem>(List).Where(i => (leaves ? i.Visibility == Visibility.Visible : i.IsVisible) && i.DataContext is ChatRow).Select(i => ((ChatRow)i.DataContext, Top: i.TranslatePoint(default, List).Y, i.ActualHeight))
            .Where(i => i.Top + i.ActualHeight > 0).OrderBy(i => i.Top).Select(i => ((ChatRow, double)?)(i.Item1, i.Top)).FirstOrDefault();
    }

    /// New ones above would push it down.
    private void Return((ChatRow Row, double Top) place)
    {
        if (!model.Rows.Contains(place.Row)) return;
        List.UpdateLayout();
        if (List.ItemContainerGenerator.ContainerFromItem(place.Row) is null) { List.ScrollIntoView(place.Row); List.UpdateLayout(); }
        if (List.ItemContainerGenerator.ContainerFromItem(place.Row) is not ListBoxItem item || ChatWindow.Parts<ScrollViewer>(List).FirstOrDefault() is not { } scroller) return;
        scroller.ScrollToVerticalOffset(scroller.VerticalOffset + item.TranslatePoint(default, List).Y - place.Top);
    }

    internal override LeftPage? Noted()
    {
        if (model.IsPartlySearched || List.SelectedItems.Count > 1) return null;
        var first = IsVisible ? FirstOnScreen() : firstBefore;
        return new()
        {
            Search = model.Search, Account = model.Account ?? "", Part = model.View ?? "", Chosen = model.Selected?.Chat.Key ?? "", ShowsFilters = FilterButton.IsChecked == true,
            First = first?.Item1.Chat.Key ?? "", FirstTop = first?.Item2 ?? 0,
        };
    }

    protected override async Task PutBackAsync(LeftPage left)
    {
        await FirstRead;
        if (left.ShowsFilters) FilterButton.IsChecked = true;
        await model.PutBackAsync(left);
        if (IsTouched) return;
        ChatRow? Row(string key) => key.Length > 0 ? model.Rows.FirstOrDefault(r => r.Chat.Key == key) : null;
        if (Row(left.Chosen) is { } chosen) model.Selected = chosen;
        // After the list went to the chosen one by itself.
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
        if (Row(left.First) is { } first && !IsTouched) Return((first, left.FirstTop));
    }

    /// The menu of the main window is a list too. A row that was taken out already has no list.
    private bool IsInList(IInputElement? held) => held == List || held is ListBoxItem item && ItemsControl.ItemsControlFromItemContainer(item) is var its && (its is null || its == List);

    /// A row or button that goes away would take the keyboard's place in the window with it.
    private void KeepPlace()
    {
        var held = Held;
        // The list itself takes the keyboard from a row that is made anew.
        var inList = IsInList(held);
        if (!inList && held != StopButton && held != KeepButton && held != ClearButton && held != HelpersButton && held != SecretsButton && held != MapButton) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            // A place chosen meanwhile is left alone. Without one, the window still names the old one, the list or itself.
            if (Held is { } now && now != held && now != List && now != Host) return;
            if (inList ? model.Rows.Count > 0 && (model.Selected is null ? List.IsFocused : Held is ListBoxItem { IsVisible: true } row && row.DataContext == model.Selected)
                : ((UIElement)held!).IsVisible) return;
            // Taking the keyboard would bring this window in front of the one in use.
            if (!IsActive) lost = true;
            else if (inList) FindPlace();
            else if (held == HelpersButton && StopButton.IsVisible) StopButton.Focus();
            else SearchBox.Focus();
        });
    }

    public override void TakeKeyboard() => SearchBox.Focus();
    public override void TimesChanged() { model.TimesChanged(); ShowButtons(); helpers?.TimesChanged(); secrets?.WriteAgain(); }
    public override void NamesChanged()
    {
        model.NamesChanged();
        secrets?.WriteAgain();
        ShowButtons();
    }

    private void FindPlace()
    {
        if (model.Selected is null || !FocusRow()) SearchBox.Focus();
    }

    /// A row that isn't on screen has no part of the window until it is scrolled to.
    private bool FocusRow()
    {
        if (model.Selected is not { } row) return false;
        // Before it is laid out, a new list puts scrolling off until later.
        List.UpdateLayout();
        List.ScrollIntoView(row);
        List.UpdateLayout();
        return List.ItemContainerGenerator.ContainerFromItem(row) is ListBoxItem item && item.Focus();
    }

    private void Find(object sender, RoutedEventArgs e)
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    private async void SearchKey(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Down or Key.Enter)) return;
        e.Handled = true;
        if (e.Key == Key.Enter) { await model.SearchNowAsync(); return; }
        if (model.Rows.Count == 0) return;
        model.Selected ??= model.Rows[0];
        FocusRow();
    }

    private void ListKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        if (Keyboard.Modifiers == ModifierKeys.Control && model.Selected is { Helpers.Count: > 0 } row) OpenHelpers(row);
        else Open(null);
    }

    private void Open(object sender, RoutedEventArgs e) => Open(null);

    private void OpenRow(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        // At the place that was pressed, when it is one of those found.
        var pressed = e.OriginalSource switch { FrameworkElement part => part.DataContext, FrameworkContentElement part => part.DataContext, _ => null };
        Open((pressed as HitLine)?.Place);
        e.Handled = true;
    }

    private void Open(StepPlace? place) { if (model.Selected is { } row) Open(row, place); }

    private void Open(ChatRow row, StepPlace? place)
    {
        if (row.Chat.Deleted is not null) return;
        place ??= row.Hits.Count > 0 ? row.Hits[0].Place : null;
        OpenChat(row.Chat, place is null ? "" : model.Search.Trim(), place);
    }

    /// Those selected, or the one the model names.
    private List<ChatRow> Chosen => List.SelectedItems.Count > 0 ? List.SelectedItems.Cast<ChatRow>().ToList() : model.Selected is { } row ? [row] : [];

    private void ShowChosen(object sender, SelectionChangedEventArgs e) => ShowButtons();

    private void ShowButtons()
    {
        var its = Chosen;
        var isDeleted = its.Any(r => r.Chat.Deleted is not null);
        ChosenText.Text = its.Count switch { 0 => Phrase.Of("Nothing is selected"), 1 => ChatModel.OneLine(HiddenNames.Own(its[0].Title), 300), var many => Phrase.Count(many, $"1 conversation selected", $"{Numbers.Count(many):count} conversations selected") };
        ChosenText.ToolTip = its.Count == 1 ? HiddenNames.Own(its[0].Title) : Phrase.Of("Hold Ctrl or Shift to select several");
        ChosenText.FontWeight = its.Count == 0 ? FontWeights.Normal : FontWeights.SemiBold;
        ChosenText.SetResourceReference(TextBlock.ForegroundProperty, its.Count == 0 ? "TextFillColorSecondaryBrush" : "TextFillColorPrimaryBrush");
        // With very many chosen, making the whole menu for this would take long.
        SortButton.IsEnabled = its.Count > 0 && !isDeleted;
        CopyButton.IsEnabled = its.Count > 0 && !isDeleted && (its.Any(r => !r.Chat.HasCopy && KeptChats.CanKeep(r.Chat)) || its.Any(r => ChatCopies.CanShow(r.Chat)) || its.All(r => ChatPackages.CanPack(r.Chat)));
        DeleteButton.IsEnabled = isDeleted || its.Any(r => r.Chat.HasCopy || DeletedChats.CanDelete(r.Chat));
        static Visibility If(bool shows) => shows ? Visibility.Visible : Visibility.Collapsed;
        var isTight = ActualWidth < 580;
        (OpenButton.Visibility, RestoreButton.Visibility) = (If(!isDeleted), If(isDeleted));
        RestoreButton.IsEnabled = its.Any(r => ChatsModel.CanRestore(r.Chat));
        SortButton.Visibility = CopyButton.Visibility = If(!isTight && !isDeleted);
        (DeleteButton.Visibility, MoreButton.Visibility) = (If(!isTight), If(isTight));
    }

    private async void Restore(object sender, RoutedEventArgs e) => await model.RestoreAsync(Chosen.Select(r => r.Chat).ToList());

    private void ShowSorting(object sender, ContextMenuEventArgs e)
    {
        e.Handled = true;
        ShowSorting(sender, (RoutedEventArgs)e);
    }

    private void ShowSorting(object sender, RoutedEventArgs e)
    {
        var its = Chosen;
        if (its.Count == 0) return;
        var button = sender as Button;
        var actions = Actions(its).Where(a => button?.Tag is not string { Length: > 0 } group || a.Group == group).ToList();
        if (button == DeleteButton && actions is [var only]) { only.Do(); return; }
        if (actions.Count == 0) return;
        var menu = MenuOf(actions);
        // The keyboard asks for it without a place, and then it belongs under the row.
        var byMouse = e is ContextMenuEventArgs { CursorLeft: >= 0 };
        menu.PlacementTarget = byMouse ? List : button ?? List.ItemContainerGenerator.ContainerFromItem(its[0]) as UIElement ?? List;
        menu.Placement = byMouse ? PlacementMode.MousePoint : button is not null ? PlacementMode.Top : PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    internal ContextMenu SortMenu(IReadOnlyList<ChatRow> its) => MenuOf(Actions(its));

    private static ContextMenu MenuOf(IReadOnlyList<ChatAction> actions)
    {
        var menu = new ContextMenu { LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale) };
        MenuItem Item(ChatAction action)
        {
            var item = new MenuItem { Header = action.Label };
            if (action.Icon.Length > 0)
            {
                var icon = new TextBlock { Text = action.Icon };
                icon.SetResourceReference(StyleProperty, "Glyph");
                item.Icon = icon;
            }
            foreach (var choice in action.Choices) item.Items.Add(Item(choice));
            if (action.Choices.Count == 0) item.Click += (_, _) => action.Do();
            return item;
        }
        foreach (var group in actions.GroupBy(a => a.Group))
        {
            if (menu.Items.Count > 0) menu.Items.Add(new Separator());
            foreach (var action in group) menu.Items.Add(Item(action));
        }
        return menu;
    }

    /// Everything that can be done with these conversations, in the order of the menu. A new one needs a group, and is then in the menu and under the button of that group.
    internal IReadOnlyList<ChatAction> Actions(IReadOnlyList<ChatRow> its)
    {
        var all = its.Select(r => r.Chat).ToList();
        if (all.Any(c => c.Deleted is not null)) return ForDeleted(all.Where(c => c.Deleted is not null).ToList());
        var actions = new List<ChatAction>();
        void Add(string group, string icon, string text, Action act) => actions.Add(new(group, icon, text, act));
        var (pin, hide, several) = (its.Any(r => !r.Note.Pinned), its.Any(r => !r.Note.Hidden), its.Count > 1);

        if (its.Count == 1) Add(ChatAction.Open, "\uE8A7", Phrase.Of("_Open"), () => Open(its[0], null));

        Add(ChatAction.Arrange, pin ? "\uE718" : "\uE77A", !several ? Phrase.Of(pin ? "_Pin" : "Un_pin") : pin ? Phrase.Count(its.Count, $"_Pin 1 conversation", $"_Pin {Numbers.Count(its.Count):count} conversations") : Phrase.Count(its.Count, $"Un_pin 1 conversation", $"Un_pin {Numbers.Count(its.Count):count} conversations"), () => model.Sort(its, n => n with { Pinned = pin }));
        // Of several, one name would say nothing.
        if (its.Count == 1) Add(ChatAction.Arrange, "\uE8AC", Phrase.Of("_Rename…"), () => { if (!HiddenNames.Has(its[0].Chat.Title) || HiddenNames.MayShowReal(Host)) NameDialog.RenameChat(Host, its[0], name => { model.Sort(its, n => n with { Name = name }); return model.SortProblem; }).ShowDialog(); });
        Add(ChatAction.Arrange, "\uE8EC", several ? Phrase.Count(its.Count, $"_Tags of 1 conversation…", $"_Tags of {Numbers.Count(its.Count):count} conversations…") : Phrase.Of("_Tags…"), () => { if (!model.AllTags.Any(HiddenNames.Has) || HiddenNames.MayShowReal(Host)) NameDialog.TagChats(Host, its, model.AllTags, (add, remove) => { model.Sort(its, n => n with { Tags = ChatNote.TagsIn(string.Join(',', n.Tags.Except(remove, StringComparer.CurrentCultureIgnoreCase).Concat(add))) }); return model.SortProblem; }).ShowDialog(); });
        Add(ChatAction.Arrange, hide ? "\uED1A" : "\uE7B3", !several ? Phrase.Of(hide ? "_Hide" : "S_how again") : hide ? Phrase.Count(its.Count, $"_Hide 1 conversation", $"_Hide {Numbers.Count(its.Count):count} conversations") : Phrase.Count(its.Count, $"S_how again 1 conversation", $"S_how again {Numbers.Count(its.Count):count} conversations"), () => model.Sort(its, n => n with { Hidden = hide }));

        if (its.Any(r => !r.Chat.HasCopy && KeptChats.CanKeep(r.Chat))) Add(ChatAction.Save, "\uE74E", several ? Phrase.Count(its.Count, $"_Keep copies of 1 conversation", $"_Keep copies of {Numbers.Count(its.Count):count} conversations") : Phrase.Of("_Keep a copy"), async () => await model.KeepAsync(all));
        if (model.TargetsFor(all) is { Count: > 0 } targets)
            // An underscore in a name would be taken for a key.
            actions.Add(new(ChatAction.Save, "\uE8C8", several ? Phrase.Count(its.Count, $"_Copy 1 conversation to another account", $"_Copy {Numbers.Count(its.Count):count} conversations to another account") : Phrase.Of("_Copy to another account"), () => { })
                { Choices = targets.Select(target => new ChatAction(ChatAction.Save, "", ChatsModel.TitleOf(target).Replace("_", "__") + "…", async () => await CopyAsync(all, target))).ToList() });
        if (all.All(ChatPackages.CanPack)) Add(ChatAction.Save, "\uE792", several ? Phrase.Count(its.Count, $"Sa_ve 1 conversation for another PC…", $"Sa_ve {Numbers.Count(its.Count):count} conversations for another PC…") : Phrase.Of("Sa_ve for another PC…"), async () => await SaveForAnotherPcAsync(all));
        if (all.Count(ChatCopies.CanShow) is > 0 and var lost) Add(ChatAction.Save, "\uE8BD", all.All(c => c.Home.Provider == Provider.Claude) ? several ? Phrase.Count(lost, $"Show 1 conversation in the Claude _app", $"Show {Numbers.Count(lost):count} conversations in the Claude _app") : Phrase.Of("Show in the Claude _app") : several ? Phrase.Count(lost, $"Show 1 conversation in Chat_GPT again", $"Show {Numbers.Count(lost):count} conversations in Chat_GPT again") : Phrase.Of("Show in Chat_GPT again"), async () => await model.ShowInAppAsync(all));

        if (all.Where(c => c.HasCopy).ToList() is { Count: > 0 } copies)
            Add(ChatAction.Delete, "\uE74D", Phrase.Count(copies.Count, $"_Delete the kept copy…", $"_Delete {Numbers.Count(copies.Count):count} kept copies…"), async () =>
            {
                var last = copies.Count(c => c.IsKeptCopy);
                var text = Phrase.Count(copies.Count, $"Move the copy OmniGraft kept to the Recycle Bin?", $"Move {Numbers.Count(copies.Count):count} copies OmniGraft kept to the Recycle Bin?") + "\n\n"
                    + (last == 0 ? Phrase.Of("The original stays where it is.") : copies.Count == 1 ? Phrase.Of("The original of this conversation is gone, so nothing else is left of it.")
                        : Phrase.Count(last, $"The original of 1 of them is gone, so nothing else is left of it.", $"The original of {Numbers.Count(last):count} of them is gone, so nothing else is left of it."));
                if (QuestionBox.Asks(Host, text, Phrase.Of("Delete copy"))) await model.ForgetKeptAsync(copies);
            });
        if (all.Where(DeletedChats.CanDelete).ToList() is { Count: > 0 } chats) Add(ChatAction.Delete, "\uE74D", several ? Phrase.Count(chats.Count, $"_Delete 1 conversation…", $"_Delete {Numbers.Count(chats.Count):count} conversations…") : Phrase.Of("_Delete…"), async () => await DeleteAsync(chats));
        return actions;
    }

    private static string NameOf(string title, bool isReal = false) => title.Length > 0 ? ChatModel.OneLine(isReal ? title : HiddenNames.Own(title), 80) : Phrase.Of("Without a title");

    /// Replaced by tests too.
    internal Func<string?> ChoosePackage { get; set; }
    internal Func<string?> ChooseNewPackage { get; set; }
    private static string PackageFilter => Phrase.Of("Conversations from OmniGraft") + "|*" + ChatPackages.Ending;

    private string? AskForPackage() => new Microsoft.Win32.OpenFileDialog { Title = Phrase.Of("Choose the file from the other PC"), Filter = PackageFilter } is var dialog && dialog.ShowDialog(Host) == true ? dialog.FileName : null;
    private string? AskForNewPackage() => new Microsoft.Win32.SaveFileDialog { Title = Phrase.Of("Save for another PC"), Filter = PackageFilter, FileName = Phrase.Bare(Phrase.Of($"Conversations {DateTime.Now:yyyy-MM-dd}")) + ChatPackages.Ending } is var dialog && dialog.ShowDialog(Host) == true ? dialog.FileName : null;

    private async Task SaveForAnotherPcAsync(IReadOnlyList<Chat> chats)
    {
        if (Confirm(Phrase.Of("Save for another PC"), (chats.Count == 1 ? Phrase.Of($"Save “{NameOf(chats[0].Title)}” in a file for another PC?") : Phrase.Count(chats.Count, $"Save 1 conversation in a file for another PC?", $"Save {Numbers.Count(chats.Count):count} conversations in a file for another PC?")) + "\n\n"
            + Phrase.Of(chats.Count == 1 ? "The file has everything that was said and done in it, which can include passwords or keys." : "The file has everything that was said and done in them, which can include passwords or keys.") + " "
            + Phrase.Of("It isn’t encrypted, so keep it safe and delete it when it isn’t needed any more. Uploaded pictures and earlier versions of files may be missing from it.")) && ChooseNewPackage() is { } file)
            await model.SaveForAnotherPcAsync(chats, file);
    }

    private async Task AddFromAnotherPcAsync(Account target)
    {
        if (ChoosePackage() is not { } file || await model.LookAtAsync(file) is not { } all) return;
        var its = all.Where(c => c.App == target.Provider).ToList();
        var app = Providers.Label(target.Provider);
        if (its.Count == 0) { model.TellOfImport(Phrase.Of($"This file has no conversations of {app}. Choose an account of {Providers.Label(all[0].App)} for it.")); return; }
        var names = string.Join("\n", its.Take(5).Select(c => "• " + NameOf(c.Title))) + (its.Count > 5 ? "\n" + Phrase.Count(its.Count - 5, $"and 1 more", $"and {Numbers.Count(its.Count - 5):count} more") : "");
        var others = all.Count - its.Count;
        if (Confirm(Phrase.Of("Add conversations"), $"{Phrase.Count(its.Count, $"Add 1 conversation to {ChatsModel.TitleOf(target)}?", $"Add {Numbers.Count(its.Count):count} conversations to {ChatsModel.TitleOf(target)}?")}\n\n{names}\n\n"
            + Phrase.Of("Only add files from people you trust. A conversation can have instructions in it that the AI follows when you go on with it. What it was allowed to do without asking isn’t taken over.") + "\n\n"
            + Phrase.Of(its.Count == 1 ? "Usage and cost counts it on this PC too." : "Usage and cost counts them on this PC too.")
            + (others > 0 ? "\n\n" + Phrase.Count(others, $"1 conversation of another app isn’t added to this account.", $"{Numbers.Count(others):count} conversations of another app aren’t added to this account.") : "")))
            await model.AddFromAnotherPcAsync(file, target);
    }

    internal async Task CopyAsync(IReadOnlyList<Chat> chats, Account target)
    {
        var (one, home) = (chats.Count == 1, ChatsModel.TitleOf(target));
        if (Confirm(Phrase.Of(one ? "Copy conversation" : "Copy conversations"), (one ? Phrase.Of($"Copy “{NameOf(chats[0].Title)}” to {home}?") : Phrase.Count(chats.Count, $"Copy 1 conversation to {home}?", $"Copy {Numbers.Count(chats.Count):count} conversations to {home}?")) + "\n\n"
            + Phrase.Of(one ? "Whoever goes on with it there sends its text to that account." : "Whoever goes on with them there sends their text to that account.") + " " + Phrase.Of("The originals stay as they are, and what is added to one isn’t added to the other.")
            + (target.Provider == Provider.Kimi ? " " + Phrase.Of("What you allowed Kimi for the session stays behind, so the copy asks again, and so do instructions of an organization.") : "") + "\n\n"
            + Phrase.Of(one ? "Usage and cost shows what it used so far at both accounts, and counts it once in the total." : "Usage and cost shows what they used so far at both accounts, and counts them once in the total.")))
            await model.CopyAsync(chats, target);
    }

    internal async Task DeleteAsync(IReadOnlyList<Chat> chats)
    {
        if (await model.NotesOnDeletingAsync(chats) is not { } notes) return;
        var one = chats.Count == 1;
        // Nobody should delete another one than they mean.
        if (one && HiddenNames.Has(chats[0].Title) && !HiddenNames.MayShowReal(Host)) return;
        bool Has(Provider app) => chats.Any(c => c.Home.Provider == app);
        static string All(IReadOnlyList<string> names) => names.Count == 1 ? names[0] : Phrase.Of($"{string.Join(Phrase.Comma, names.SkipLast(1))} and {names[^1]}");
        var (claude, codex) = (Has(Provider.Claude), Has(Provider.ChatGpt));
        IReadOnlyList<string> tools = claude && codex ? ["Claude Code", "Codex"] : claude ? ["Claude Code"] : codex ? ["Codex"] : [];
        IReadOnlyList<string> lists = claude && codex ? [Phrase.Of("the lists of their apps", "what a conversation is deleted from")] : claude ? [Phrase.Of("the Claude app’s list", "what a conversation is deleted from")] : codex ? [Phrase.Of("ChatGPT’s list", "what a conversation is deleted from")] : [];
        var others = new[] { Provider.Kimi, Provider.Grok }.Where(Has).Select(Providers.Label).ToList();
        var place = All([.. tools, .. lists, .. others]);
        var goes = (one, claude) switch
        {
            (true, true) => Phrase.Of($"It goes from {place}, with its helper agents and the earlier versions of files that Claude Code saved."),
            (true, _) => Phrase.Of($"It goes from {place}, with its helper agents."),
            (_, true) => Phrase.Of($"They go from {place}, with their helper agents and the earlier versions of files that Claude Code saved."),
            _ => Phrase.Of($"They go from {place}, with their helper agents."),
        };
        var text = (one ? Phrase.Of($"Delete “{NameOf(chats[0].Title, isReal: true)}”?") : Phrase.Count(chats.Count, $"Delete 1 conversation?", $"Delete {Numbers.Count(chats.Count):count} conversations?"))
            + $"\n\n{goes} {Phrase.Of(one ? "Show > Deleted can bring it back." : "Show > Deleted can bring them back.")}\n\n{Phrase.Of($"Prompts you typed can stay in the history of {All([.. tools, .. others])}.")}"
            + (Has(Provider.Grok) ? " " + Phrase.Of("Grok can have saved a copy at xAI, which OmniGraft can’t delete.") : "");
        if (Confirm(Phrase.Of(one ? "Delete conversation" : "Delete conversations"), string.Join("\n\n", notes.Prepend(text)))) await model.DeleteAsync(chats);
    }

    private IReadOnlyList<ChatAction> ForDeleted(IReadOnlyList<Chat> chats)
    {
        var several = chats.Count > 1;
        var (actions, back) = (new List<ChatAction>(), chats.Count(ChatsModel.CanRestore));
        if (back > 0) actions.Add(new(ChatAction.Open, "\uE7A7", several ? Phrase.Count(back, $"_Restore 1 conversation", $"_Restore {Numbers.Count(back):count} conversations") : Phrase.Of("_Restore", "a button"), async () => await model.RestoreAsync(chats)));
        if (chats is [{ Deleted.Older.Length: > 0 } only]) actions.Add(new(ChatAction.Open, "\uE8B7", Phrase.Of("Show _folder"), async () => await model.ShowOlderAsync(only)));
        if (chats.Any(c => c.Deleted is { IsWhole: false })) actions.Add(new(ChatAction.Delete, "\uE74D", Phrase.Of("_Finish deleting"), async () => await model.FinishDeletingAsync(chats)));
        if (chats.All(c => c.Deleted is { IsWhole: true })) actions.Add(new(ChatAction.Delete, "\uE74D", several ? Phrase.Count(chats.Count, $"_Delete 1 conversation for good…", $"_Delete {Numbers.Count(chats.Count):count} conversations for good…") : Phrase.Of("_Delete for good…"), async () =>
        {
            var text = back == 0
                ? Phrase.Count(chats.Count, $"Move the earlier versions of files of this conversation to the Recycle Bin?", $"Move the earlier versions of files of these {Numbers.Count(chats.Count):count} conversations to the Recycle Bin?")
                    + "\n\n" + Phrase.Of(several ? "The conversations themselves stay." : "The conversation itself stays.")
                : Phrase.Count(chats.Count, $"Move this conversation to the Recycle Bin?", $"Move these {Numbers.Count(chats.Count):count} conversations to the Recycle Bin?")
                    + "\n\n" + Phrase.Of(several ? "OmniGraft can’t restore them after that." : "OmniGraft can’t restore it after that.");
            if (Confirm(Phrase.Of("Delete for good"), text)) await model.ForgetDeletedAsync(chats);
        }));
        return actions;
    }

    /// Replaced by tests, which can't answer a dialog.
    internal Func<IReadOnlyList<string>> ChooseExport { get; set; }
    internal Func<string, string, bool> Confirm { get; set; }

    private IReadOnlyList<string> AskForExport()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = Phrase.Of("Choose the ZIP or conversations.json from claude.ai or ChatGPT"), Filter = $"{Phrase.Of("Exports", "files")}|*.zip;*.json|{Phrase.Of("All files")}|*.*", Multiselect = true };
        return dialog.ShowDialog(Host) == true ? dialog.FileNames : [];
    }

    private async Task OpenExportAsync() { if (ChooseExport() is { Count: > 0 } files) await model.OpenExportAsync(files); }

    private void ShowExports(object sender, RoutedEventArgs e)
    {
        var menu = ExportsMenu();
        (menu.PlacementTarget, menu.Placement) = (ExportsButton, PlacementMode.Bottom);
        menu.IsOpen = true;
    }

    internal ContextMenu ExportsMenu()
    {
        var menu = new ContextMenu { LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale) };
        var open = new MenuItem { Header = Phrase.Of("_Open an export of claude.ai or ChatGPT…") };
        open.Click += async (_, _) => await OpenExportAsync();
        menu.Items.Add(open);
        var add = new MenuItem { Header = Phrase.Of("_Add conversations from another PC to") };
        foreach (var target in model.Receivers)
        {
            var item = new MenuItem { Header = ChatsModel.TitleOf(target).Replace("_", "__") + "…" };
            item.Click += async (_, _) => await AddFromAnotherPcAsync(target);
            add.Items.Add(item);
        }
        if (add.Items.Count > 0) menu.Items.Add(add);
        foreach (var export in model.Exports)
        {
            var remove = new MenuItem { Header = Phrase.Of($"Remove “{HiddenNames.Name(export).Replace("_", "__")}”…") };
            remove.Click += async (_, _) =>
            {
                if (HiddenNames.MayShowReal(Host) && Confirm(Phrase.Of("Remove export"), Phrase.Of($"Take “{export.Name}” off the list?") + "\n\n" + Phrase.Of("OmniGraft’s copy of these conversations goes to the Recycle Bin. The file you opened stays as it is. If it is gone too, nothing else on this PC has them."))) await model.CloseExportAsync(export);
            };
            menu.Items.Add(remove);
        }
        return menu;
    }

    private async void KeepEnding(object sender, RoutedEventArgs e) { isKeepingEnding = true; try { await model.KeepEndingAsync(); } finally { isKeepingEnding = false; } }

    private HelpersWindow? helpers;

    private void OpenHelpers(object sender, RoutedEventArgs e) => OpenHelpers((ChatRow)((FrameworkElement)sender).DataContext);

    internal void OpenHelpers(ChatRow row)
    {
        helpers?.Close();
        var (list, placeIn) = model.ListHelpers(row);
        var words = model.Search.Trim();
        helpers = new(list) { Owner = Host, OpenChat = (chat, _, _) => OpenChat(chat, words, placeIn(chat)) };
        helpers.Closed += (sender, _) => { if (helpers == sender) helpers = null; };
        helpers.Show();
    }

    private PastMapWindow? map;

    private void ShowMap(object sender, RoutedEventArgs e) => ShowMap();

    internal void ShowMap()
    {
        // All of it is names.
        if (!HiddenNames.MayShowReal(Host)) return;
        if (map is null)
        {
            map = new(model.PastMap()) { Owner = Host, Search = word => { (model.View, model.Account, model.Search) = (ChatsModel.Current, "", word); WindowFamily.BringForward(Host); SearchBox.Focus(); } };
            map.Closed += (_, _) => map = null;
            map.Show();
        }
        if (map.WindowState == WindowState.Minimized) map.WindowState = WindowState.Normal;
        WindowFamily.BringForward(map);
    }

    private SecretsWindow? secrets;

    private void LookForSecrets(object sender, RoutedEventArgs e) => LookForSecrets();

    /// One window, which keeps what it found until it is closed.
    internal void LookForSecrets()
    {
        if (secrets is null)
        {
            secrets = new(model.Secrets()) { Owner = Host, OpenChat = (chat, place) => OpenChat(chat, "", place) };
            secrets.Closed += (_, _) => secrets = null;
            secrets.Show();
        }
        if (secrets.WindowState == WindowState.Minimized) secrets.WindowState = WindowState.Normal;
        WindowFamily.BringForward(secrets);
    }

    private async void SearchHelpers(object sender, RoutedEventArgs e) => await model.SearchHelpersAsync();
    private void Stop(object sender, RoutedEventArgs e) => model.Stop();
    private async void Refresh(object sender, RoutedEventArgs e) => await model.LoadAsync();

    private void ClearSearch(object sender, RoutedEventArgs e)
    {
        SearchBox.Focus();
        model.Search = "";
    }

    private void LeaveSearchOrClose(object sender, RoutedEventArgs e)
    {
        if (model.Search.Length > 0) ClearSearch(sender, e);
        else (Host as PageWindow)?.Close();
    }
}

/// <summary>Writes a place that was found, with the words in bold.</summary>
internal static class Marked
{
    public static readonly DependencyProperty HitProperty =
        DependencyProperty.RegisterAttached("Hit", typeof(HitLine), typeof(Marked), new(null, (text, e) => Write((TextBlock)text, (HitLine?)e.NewValue)));
    public static HitLine? GetHit(DependencyObject text) => (HitLine?)text.GetValue(HitProperty);
    public static void SetHit(DependencyObject text, HitLine? hit) => text.SetValue(HitProperty, hit);

    private static void Write(TextBlock block, HitLine? hit)
    {
        block.Inlines.Clear();
        if (hit is null) return;
        block.Inlines.Add($"{hit.Label}: ");
        foreach (var (text, isWord) in Split(hit.Text, hit.Words))
        {
            var run = new Run(text);
            if (isWord)
            {
                run.FontWeight = FontWeights.SemiBold;
                run.SetResourceReference(TextElement.ForegroundProperty, "TextFillColorPrimaryBrush");
            }
            block.Inlines.Add(run);
        }
    }

    internal static IEnumerable<(string Text, bool IsWord)> Split(string text, IReadOnlyList<string> words)
    {
        var from = 0;
        while (from < text.Length)
        {
            // The first one, and the longest of those that begin there.
            var next = words.Select(w => (At: text.IndexOf(w, from, StringComparison.OrdinalIgnoreCase), w.Length)).Where(n => n.At >= 0)
                .OrderBy(n => n.At).ThenByDescending(n => n.Length).FirstOrDefault((At: text.Length, Length: 0));
            if (next.At > from) yield return (text[from..next.At], false);
            if (next.Length > 0) yield return (text.Substring(next.At, next.Length), true);
            from = next.At + next.Length;
        }
    }
}
