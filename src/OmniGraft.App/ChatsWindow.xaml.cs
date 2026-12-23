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
internal partial class ChatsWindow : Window
{
    public static readonly DependencyProperty IsNarrowProperty =
        DependencyProperty.Register(nameof(IsNarrow), typeof(bool), typeof(ChatsWindow));

    private readonly ChatsModel model;
    /// The keyboard's place went while another window was in use.
    private bool lost;
    /// What the list shows now.
    private (string, string?, GroupBy) asked;

    /// Shows a conversation. With a place, it was found there by these words; otherwise they are empty.
    public Action<Chat, string, StepPlace?> OpenChat { get; init; } = (_, _, _) => { };

    public ChatsWindow(ChatsModel model)
    {
        DataContext = this.model = model;
        asked = Asked;
        (ChoosePackage, ChooseNewPackage) = (AskForPackage, AskForNewPackage);
        (ChooseExport, Confirm) = (AskForExport, (title, text) => MessageBox.Show(this, text, title, MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) == MessageBoxResult.OK);
        InitializeComponent();
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        MinWidth = Math.Min(Math.Max(360, 240 * TextSize.Scale), SystemParameters.WorkArea.Width);
        Width = Math.Min(720 * TextSize.Scale, SystemParameters.WorkArea.Width);
        // Lower than this, no row would fit between the boxes and the buttons.
        MinHeight = Math.Min(Math.Max(380, 376 * TextSize.Scale), SystemParameters.WorkArea.Height);
        Height = Math.Min(760 * TextSize.Scale, SystemParameters.WorkArea.Height);
        SizeChanged += (_, _) =>
        {
            IsNarrow = ActualWidth / TextSize.Scale < 480;
            Tighten(ActualHeight / TextSize.Scale < 370);
        };
        Loaded += async (_, _) => { SearchBox.Focus(); await model.LoadAsync(); };
        Activated += (_, _) => model.LookAgain();
        model.Shown += KeepPlace;
        model.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(ChatsModel.Search) or nameof(ChatsModel.Account) or nameof(ChatsModel.Group)) ShowStart(); };
        // Windows tells a screen reader only when asked to.
        model.Told += () => Say(model.EmptyText.Length > 0 ? EmptyText : StatusText);
        model.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(ChatsModel.Kept) && model.Kept.Length > 0) Say(KeptText); };
        model.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(ChatsModel.ExportAnswer) && model.ExportAnswer.Length > 0) Say(ExportText); };
        model.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(ChatsModel.Problem) && model.Problem.Length > 0) Say(ProblemText); };
        // Later, because Windows is still handing over the keyboard here, or a click gives it a place of its own.
        Activated += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (!lost || !IsActive) return;
            lost = false;
            if (FocusManager.GetFocusedElement(this) is not UIElement { IsVisible: true } held || held == this || held == List || held is ListBoxItem) FindPlace();
        });
        Closed += (_, _) => model.Close();
    }

    public Task<Chat?> FindAsync(ChatLink link) => model.FindAsync(link);

    /// The time of a chat goes under its title when there isn't room beside it.
    /// Large text on a small screen would leave no room for a row, so the space around the rest goes to the list.
    private void Tighten(bool isShort)
    {
        if (isShort == this.isShort) return;
        this.isShort = isShort;
        (Header.Margin, Boxes.Margin, Footer.Padding) = isShort
            ? (new Thickness(24, 6, 24, 2), new Thickness(0, 4, 0, 0), new Thickness(24, 4, 24, 4)) : (new Thickness(24, 16, 24, 8), new Thickness(0, 8, 0, 0), new Thickness(24, 10, 24, 10));
        foreach (FrameworkElement box in Boxes.Children) box.Margin = box.Margin with { Bottom = isShort ? 2 : 8 };
        foreach (var button in Buttons.Children.OfType<Button>()) button.Margin = button.Margin with { Top = isShort ? 1 : 2, Bottom = isShort ? 1 : 2 };
    }
    private bool isShort;

    public bool IsNarrow { get => (bool)GetValue(IsNarrowProperty); set => SetValue(IsNarrowProperty, value); }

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

    /// A row or button that goes away would take the keyboard's place in the window with it.
    private void KeepPlace()
    {
        var held = FocusManager.GetFocusedElement(this);
        // The list itself takes the keyboard from a row that is made anew.
        var inList = held is ListBoxItem || held == List;
        if (!inList && held != StopButton && held != KeepButton && held != ClearButton && held != HelpersButton) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            // A place chosen meanwhile is left alone. Without one, the window still names the old one, the list or itself.
            if (FocusManager.GetFocusedElement(this) is { } now && now != held && now != List && now != this) return;
            if (inList ? model.Rows.Count > 0 && (model.Selected is null ? List.IsFocused : FocusManager.GetFocusedElement(this) is ListBoxItem { IsVisible: true } row && row.DataContext == model.Selected)
                : ((UIElement)held).IsVisible) return;
            // Taking the keyboard would bring this window in front of the one in use.
            if (!IsActive) lost = true;
            else if (inList) FindPlace();
            else if (held == HelpersButton && StopButton.IsVisible) StopButton.Focus();
            else SearchBox.Focus();
        });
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

    private void Open(StepPlace? place)
    {
        if (model.Selected is not { Chat.Deleted: null } row) return;
        place ??= row.Hits.Count > 0 ? row.Hits[0].Place : null;
        OpenChat(row.Chat, place is null ? "" : model.Search.Trim(), place);
    }

    /// Those selected, or the one the model names.
    private List<ChatRow> Chosen => List.SelectedItems.Count > 0 ? List.SelectedItems.Cast<ChatRow>().ToList() : model.Selected is { } row ? [row] : [];

    private void ShowSorting(object sender, ContextMenuEventArgs e)
    {
        e.Handled = true;
        ShowSorting(sender, (RoutedEventArgs)e);
    }

    private void ShowSorting(object sender, RoutedEventArgs e)
    {
        var its = Chosen;
        if (its.Count == 0) return;
        var menu = SortMenu(its);
        // The keyboard asks for it without a place, and then it belongs under the row.
        var byMouse = e is ContextMenuEventArgs { CursorLeft: >= 0 };
        menu.PlacementTarget = byMouse ? List : sender == SortButton ? SortButton : List.ItemContainerGenerator.ContainerFromItem(its[0]) as UIElement ?? List;
        menu.Placement = byMouse ? PlacementMode.MousePoint : sender == SortButton ? PlacementMode.Top : PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    internal ContextMenu SortMenu(IReadOnlyList<ChatRow> its)
    {
        var menu = new ContextMenu();
        void Add(string text, Action act) { var item = new MenuItem { Header = text }; item.Click += (_, _) => act(); menu.Items.Add(item); }
        if (its.Any(r => r.Chat.Deleted is not null)) { AddForDeleted(its.Select(r => r.Chat).Where(c => c.Deleted is not null).ToList(), Add); return menu; }
        var (pin, hide, many) = (its.Any(r => !r.Note.Pinned), its.Any(r => !r.Note.Hidden), its.Count > 1 ? $" {its.Count:N0} conversations" : "");
        Add((pin ? "_Pin" : "Un_pin") + many, () => model.Sort(its, n => n with { Pinned = pin }));
        // Of several, one name would say nothing.
        if (its.Count == 1) Add("_Rename…", () => NameDialog.RenameChat(this, its[0], name => { model.Sort(its, n => n with { Name = name }); return model.SortProblem; }).ShowDialog());
        Add($"_Tags{(many.Length > 0 ? " of" + many : "")}…", () => NameDialog.TagChats(this, its, model.AllTags, (add, remove) => { model.Sort(its, n => n with { Tags = ChatNote.TagsIn(string.Join(',', n.Tags.Except(remove, StringComparer.CurrentCultureIgnoreCase).Concat(add))) }); return model.SortProblem; }).ShowDialog());
        Add((hide ? "_Hide" : "S_how again") + many, () => model.Sort(its, n => n with { Hidden = hide }));
        if (its.Any(r => !r.Chat.HasCopy && KeptChats.CanKeep(r.Chat))) Add(its.Count > 1 ? $"_Keep copies of{many}" : "_Keep a copy", async () => await model.KeepAsync(its.Select(r => r.Chat).ToList()));
        if (its.Where(r => r.Chat.HasCopy).Select(r => r.Chat).ToList() is { Count: > 0 } copies)
            Add(copies.Count > 1 ? $"_Delete {copies.Count:N0} kept copies…" : "_Delete the kept copy…", async () =>
            {
                var last = copies.Count(c => c.IsKeptCopy);
                var text = $"Move {(copies.Count == 1 ? "the copy OmniGraft kept" : $"{copies.Count:N0} copies OmniGraft kept")} to the Recycle Bin?" + (last > 0 ? $"\n\nThe original of {(copies.Count == 1 ? "this conversation" : $"{last:N0} of them")} is gone, so nothing else is left of it." : "\n\nThe original stays where it is.");
                if (MessageBox.Show(this, text, "Delete copy", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) == MessageBoxResult.OK) await model.ForgetKeptAsync(copies);
            });
        var all = its.Select(r => r.Chat).ToList();
        if (all.Count(ChatCopies.CanShow) is > 0 and var lost) Add(its.Count > 1 ? $"Show {Many(lost)} in Chat_GPT again" : "Show in Chat_GPT again", async () => await model.ShowInAppAsync(all));
        if (model.TargetsFor(all) is { Count: > 0 } targets)
        {
            var copy = new MenuItem { Header = many.Length > 0 ? $"_Copy{many} to another account" : "_Copy to another account" };
            foreach (var target in targets)
            {
                // An underscore in a name would be taken for a key.
                var item = new MenuItem { Header = ChatsModel.TitleOf(target).Replace("_", "__") + "…" };
                item.Click += async (_, _) => await CopyAsync(all, target);
                copy.Items.Add(item);
            }
            menu.Items.Add(copy);
        }
        if (all.All(ChatPackages.CanPack)) Add(many.Length > 0 ? $"Sa_ve{many} for another PC…" : "Sa_ve for another PC…", async () => await SaveForAnotherPcAsync(all));
        if (its.Select(r => r.Chat).Where(DeletedChats.CanDelete).ToList() is { Count: > 0 } chats) Add(chats.Count > 1 ? $"_Delete {chats.Count:N0} conversations…" : its.Count > 1 ? "_Delete 1 conversation…" : "_Delete…", async () => await DeleteAsync(chats));
        return menu;
    }

    private static string Many(int count) => count == 1 ? "1 conversation" : $"{count:N0} conversations";
    private static string NameOf(IReadOnlyList<Chat> chats) => chats.Count > 1 ? Many(chats.Count) : $"“{(chats[0].Title.Length > 0 ? ChatModel.OneLine(chats[0].Title, 80) : "Without a title")}”";

    /// Replaced by tests too.
    internal Func<string?> ChoosePackage { get; set; }
    internal Func<string?> ChooseNewPackage { get; set; }
    private const string PackageFilter = "Conversations from OmniGraft|*" + ChatPackages.Ending;

    private string? AskForPackage() => new Microsoft.Win32.OpenFileDialog { Title = "Choose the file from the other PC", Filter = PackageFilter } is var dialog && dialog.ShowDialog(this) == true ? dialog.FileName : null;
    private string? AskForNewPackage() => new Microsoft.Win32.SaveFileDialog { Title = "Save for another PC", Filter = PackageFilter, FileName = $"Conversations {DateTime.Now:yyyy-MM-dd}{ChatPackages.Ending}" } is var dialog && dialog.ShowDialog(this) == true ? dialog.FileName : null;

    private async Task SaveForAnotherPcAsync(IReadOnlyList<Chat> chats)
    {
        if (Confirm("Save for another PC", $"Save {NameOf(chats)} in a file for another PC?\n\nThe file has everything that was said and done in {(chats.Count == 1 ? "it" : "them")}, which can include passwords or keys. It isn’t encrypted, so keep it safe and delete it when it isn’t needed any more. Uploaded pictures and earlier versions of files may be missing from it.") && ChooseNewPackage() is { } file)
            await model.SaveForAnotherPcAsync(chats, file);
    }

    private async Task AddFromAnotherPcAsync(Account target)
    {
        if (ChoosePackage() is not { } file || await model.LookAtAsync(file) is not { } all) return;
        var its = all.Where(c => c.App == target.Provider).ToList();
        var app = Providers.Label(target.Provider);
        if (its.Count == 0) { model.TellOfImport($"This file has no conversations of {app}. Choose an account of {Providers.Label(all[0].App)} for it."); return; }
        var names = string.Join("\n", its.Take(5).Select(c => "• " + (c.Title.Length > 0 ? ChatModel.OneLine(c.Title, 80) : "Without a title"))) + (its.Count > 5 ? $"\nand {its.Count - 5:N0} more" : "");
        var others = all.Count - its.Count;
        if (Confirm("Add conversations", $"Add {Many(its.Count)} to {ChatsModel.TitleOf(target)}?\n\n{names}\n\nOnly add files from people you trust. A conversation can have instructions in it that the AI follows when you go on with it. What it was allowed to do without asking isn’t taken over.\n\nTokens and cost counts {(its.Count == 1 ? "it" : "them")} on this PC too." + (others > 0 ? $"\n\n{Many(others)} of another app {(others == 1 ? "isn’t" : "aren’t")} added to this account." : "")))
            await model.AddFromAnotherPcAsync(file, target);
    }

    private async Task CopyAsync(IReadOnlyList<Chat> chats, Account target)
    {
        var (it, its) = chats.Count == 1 ? ("it", "its") : ("them", "their");
        if (Confirm(chats.Count == 1 ? "Copy conversation" : "Copy conversations", $"Copy {NameOf(chats)} to {ChatsModel.TitleOf(target)}?\n\nWhoever goes on with {it} there sends {its} text to that account. The originals stay as they are, and what is added to one isn’t added to the other.\n\nTokens and cost counts {(chats.Count == 1 ? "it" : "them")} for both accounts."))
            await model.CopyAsync(chats, target);
    }

    private async Task DeleteAsync(IReadOnlyList<Chat> chats)
    {
        if (await model.NotesOnDeletingAsync(chats) is not { } notes) return;
        var one = chats.Count == 1;
        var (claude, codex) = (chats.Any(c => c.Home.Provider == Provider.Claude), chats.Any(c => c.Home.Provider == Provider.ChatGpt));
        var place = claude && codex ? "Claude Code, Codex and the lists of their apps" : codex ? "Codex and ChatGPT’s list" : "Claude Code and the Claude app’s list";
        var text = $"Delete {NameOf(chats)}?\n\n{(one ? "It goes" : "They go")} from {place}, with {(one ? "its" : "their")} helper agents{(claude ? " and the earlier versions of files that Claude Code saved" : "")}. Show > Deleted can bring {(one ? "it" : "them")} back.\n\nPrompts you typed can stay in the history of {(claude && codex ? "Claude Code and Codex" : codex ? "Codex" : "Claude Code")}.";
        if (Confirm(one ? "Delete conversation" : "Delete conversations", string.Join("\n\n", notes.Prepend(text)))) await model.DeleteAsync(chats);
    }

    private void AddForDeleted(IReadOnlyList<Chat> chats, Action<string, Action> add)
    {
        var many = chats.Count > 1 ? $" {chats.Count:N0} conversations" : "";
        add("_Restore" + many, async () => await model.RestoreAsync(chats));
        if (chats.Any(c => c.Deleted is { IsWhole: false })) add("_Finish deleting", async () => await model.FinishDeletingAsync(chats));
        if (chats.All(c => c.Deleted is { IsWhole: true })) add(many.Length > 0 ? $"_Delete{many} for good…" : "_Delete for good…", async () =>
        {
            if (Confirm("Delete for good", $"Move {(many.Length > 0 ? "these" + many : "this conversation")} to the Recycle Bin?\n\nOmniGraft can’t restore {(many.Length > 0 ? "them" : "it")} after that.")) await model.ForgetDeletedAsync(chats);
        });
    }


    /// Replaced by tests, which can't answer a dialog.
    internal Func<IReadOnlyList<string>> ChooseExport { get; set; }
    internal Func<string, string, bool> Confirm { get; set; }

    private IReadOnlyList<string> AskForExport()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Choose the ZIP or conversations.json from claude.ai or ChatGPT", Filter = "Exports|*.zip;*.json|All files|*.*", Multiselect = true };
        return dialog.ShowDialog(this) == true ? dialog.FileNames : [];
    }

    private async Task OpenExportAsync() { if (ChooseExport() is { Count: > 0 } files) await model.OpenExportAsync(files); }

    private void ShowExports(object sender, RoutedEventArgs e)
    {
        var menu = ExportsMenu();
        (menu.PlacementTarget, menu.Placement) = (ExportsButton, PlacementMode.Top);
        menu.IsOpen = true;
    }

    internal ContextMenu ExportsMenu()
    {
        var menu = new ContextMenu();
        var open = new MenuItem { Header = "_Open an export of claude.ai or ChatGPT…" };
        open.Click += async (_, _) => await OpenExportAsync();
        menu.Items.Add(open);
        var add = new MenuItem { Header = "_Add conversations from another PC to" };
        foreach (var target in model.Receivers)
        {
            var item = new MenuItem { Header = ChatsModel.TitleOf(target).Replace("_", "__") + "…" };
            item.Click += async (_, _) => await AddFromAnotherPcAsync(target);
            add.Items.Add(item);
        }
        if (add.Items.Count > 0) menu.Items.Add(add);
        foreach (var export in model.Exports)
        {
            var remove = new MenuItem { Header = $"Remove “{export.Name}”…" };
            remove.Click += async (_, _) =>
            {
                if (Confirm("Remove export", $"Take “{export.Name}” off the list?\n\nOmniGraft’s copy of these conversations goes to the Recycle Bin. The file you opened stays as it is. If it is gone too, nothing else on this PC has them.")) await model.CloseExportAsync(export);
            };
            menu.Items.Add(remove);
        }
        return menu;
    }

    private async void KeepEnding(object sender, RoutedEventArgs e) => await model.KeepEndingAsync();

    private HelpersWindow? helpers;

    private void OpenHelpers(object sender, RoutedEventArgs e) => OpenHelpers((ChatRow)((FrameworkElement)sender).DataContext);

    private void OpenHelpers(ChatRow row)
    {
        helpers?.Close();
        var (list, placeIn) = model.ListHelpers(row);
        var words = model.Search.Trim();
        helpers = new(list) { Owner = this, OpenChat = (chat, _, _) => OpenChat(chat, words, placeIn(chat)) };
        helpers.Closed += (sender, _) => { if (helpers == sender) helpers = null; };
        helpers.Show();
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
        else Close();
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
