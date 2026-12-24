using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OmniGraft.Core;

namespace OmniGraft.App;

internal partial class MainWindow : Window
{
    public static readonly DependencyProperty IsNarrowProperty =
        DependencyProperty.Register(nameof(IsNarrow), typeof(bool), typeof(MainWindow));

    public static readonly DependencyProperty IsFooterNarrowProperty =
        DependencyProperty.Register(nameof(IsFooterNarrow), typeof(bool), typeof(MainWindow));

    public static readonly DependencyProperty CardColumnsProperty =
        DependencyProperty.Register(nameof(CardColumns), typeof(int), typeof(MainWindow), new(2));

    private readonly MainModel model;

    public MainWindow(MainModel model)
    {
        this.model = model;
        DataContext = model;
        InitializeComponent();
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(860 * TextSize.Scale, SystemParameters.WorkArea.Width);
        Height = Math.Min(760 * TextSize.Scale, SystemParameters.WorkArea.Height);
        SizeChanged += (_, _) =>
        {
            (IsNarrow, IsFooterNarrow, CardColumns) = (ActualWidth / TextSize.Scale < 660, ActualWidth / TextSize.Scale < 860, Math.Max(1, (int)((ActualWidth / TextSize.Scale - 48) / 350)));
            // The buttons can then wrap in the room the text leaves.
            var (all, own) = (new GridLength(1, GridUnitType.Star), GridLength.Auto);
            (FooterButtons.Width, FooterText.Width) = IsFooterNarrow ? (all, own) : (own, all);
        };
        model.PropertyChanged += (_, _) => { if (!model.ShowConversations) CloseChats(); };
        model.MessageShown += () => Announce(MessageText);
        model.UpdateAnswered += () => Announce(UpdateText);
        model.RefreshAnswered += () => Announce(RefreshText);
    }

    /// WPF doesn't tell a screen reader about new text by itself.
    internal static void Announce(UIElement text)
    {
        (UIElementAutomationPeer.FromElement(text) ?? UIElementAutomationPeer.CreatePeerForElement(text)).RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        Announced?.Invoke(text);
    }

    /// For the tests, as Windows doesn't tell what was read out.
    internal static event Action<UIElement>? Announced;

    /// Usage moves under the name when there isn't room beside it.
    public bool IsNarrow { get => (bool)GetValue(IsNarrowProperty); set => SetValue(IsNarrowProperty, value); }

    /// The text at the bottom gets a line of its own when there isn't room between the buttons.
    public bool IsFooterNarrow { get => (bool)GetValue(IsFooterNarrowProperty); set => SetValue(IsFooterNarrowProperty, value); }

    /// How many cards fit beside each other.
    public int CardColumns { get => (int)GetValue(CardColumnsProperty); set => SetValue(CardColumnsProperty, value); }

    private static AccountRow Row(object sender) => (AccountRow)((FrameworkElement)sender).DataContext;

    private async void OpenOrClose(object sender, RoutedEventArgs e)
    {
        var row = Row(sender);
        if (!row.WillClose) await model.OpenAsync(row);
        else if (AccountTray.Confirm(this, row, "Close")) await model.CloseAsync(row);
    }

    private void ShowMenu(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        button.ContextMenu.PlacementTarget = button;
        button.ContextMenu.Placement = PlacementMode.Bottom;
        button.ContextMenu.IsOpen = true;
    }

    // Popups don't inherit the scale of the window they belong to.
    private void ScaleMenu(object sender, RoutedEventArgs e) => ((ContextMenu)sender).LayoutTransform = Root.LayoutTransform;

    private async void BringForward(object sender, RoutedEventArgs e) => await model.OpenAsync(Row(sender));

    private async void Quit(object sender, RoutedEventArgs e)
    {
        var row = Row(sender);
        if (AccountTray.Confirm(this, row, "Quit")) await model.QuitAsync(row);
    }

    private void AddAccount(object sender, RoutedEventArgs e)
    {
        if (model.ShowsList) NameDialog.Add(this, model).ShowDialog();
    }

    private void NoteChanged(object? sender, DataTransferEventArgs e)
    {
        // Only an answer the person waits for. It has to be on screen before it can be read out.
        // The row's other changes come here as well, and must not repeat it.
        if (sender is not TextBlock { DataContext: AccountRow row } text || Equals(text.Tag, row.Answer)) return;
        text.Tag = row.Answer;
        // A window about the limits of this account reads it out itself.
        if (row.Answer.Length > 0 && !OwnedWindows.OfType<LimitWindow>().Any()) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => Announce(text));
    }

    private void UpdateNoteChanged(object? sender, DataTransferEventArgs e)
    {
        // The other changes of the group come here as well, every minute at least.
        if (sender is not TextBlock text || Equals(text.Tag, text.Text)) return;
        text.Tag = text.Text;
        if (text.Text.Length > 0) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => Announce(text));
    }

    private async void OpenAgain(object sender, RoutedEventArgs e) => await model.ClaudeUpdates.OpenAgainAsync();
    private async void CloseStray(object sender, RoutedEventArgs e) => await model.ClaudeUpdates.CloseStrayAsync();
    private void KeepStray(object sender, RoutedEventArgs e) => model.ClaudeUpdates.KeepStray();

    private void Fold(object sender, RoutedEventArgs e) => Row(sender).Fold();
    private void ShowAll(object sender, RoutedEventArgs e) => model.ShowAll();
    private void ShowDetails(object sender, RoutedEventArgs e) => new DetailsDialog(this, model, Row(sender)).ShowDialog();
    private void ShowLimit(object sender, RoutedEventArgs e) => new LimitWindow(this, model, Row(sender)).ShowDialog();
    private async void MoveUp(object sender, RoutedEventArgs e) => await model.MoveAsync(Row(sender), up: true);
    private async void MoveDown(object sender, RoutedEventArgs e) => await model.MoveAsync(Row(sender), up: false);
    private void ShowSettings(object sender, RoutedEventArgs e) => new SettingsWindow(model) { Owner = this }.ShowDialog();

    private async void ShowNews(object sender, RoutedEventArgs e)
    {
        if (model.NewsPage is { } page)
        {
            try { await Task.Run(() => News.OpenPage(page)); }
            catch (Exception ex) { model.SayUpdate(Problem.Describe(ex, "The page couldn’t be opened."), true); }
        }
        else new NewsWindow(model) { Owner = this }.ShowDialog();
    }

    private TokensWindow? tokens;
    private void ShowTokens(object sender, RoutedEventArgs e)
    {
        if (tokens is null)
        {
            tokens = new(model.Tokens()) { Owner = this, OpenSubscriptions = () => ShowSubscriptions(this, new()) };
            tokens.Closed += (_, _) => tokens = null;
            tokens.Show();
        }
        BringForward(tokens);
    }

    private static void BringForward(Window window)
    {
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }

    private SubscriptionsWindow? subscriptions;
    private void ShowSubscriptions(object sender, RoutedEventArgs e)
    {
        if (subscriptions is null)
        {
            subscriptions = new(model) { Owner = this };
            subscriptions.Closed += (_, _) => subscriptions = null;
            subscriptions.Show();
        }
        BringForward(subscriptions);
    }

    private ChatsWindow? chats;
    /// The open conversations, by their key. They belong to this window, so that the list can come in front of them.
    private readonly Dictionary<string, ChatWindow> readers = [];

    /// From outside the app. It only ever shows a conversation.
    public async Task OpenLinkAsync(ChatLink link)
    {
        if (!model.ShowConversations) { model.Say("Conversations are turned off. Turn on Show conversations in Settings to open this link.", true); return; }
        ShowChats(this, new());
        if (await chats!.FindAsync(link) is not { } chat || !model.ShowConversations) return;
        StepPlace? place = null;
        if (link.HasStep)
        {
            try { place = await Task.Run(() => link.PlaceIn(chat)); }
            catch (Exception e) when (e is not OutOfMemoryException) { }
            // One that no step has, so that the reader says it is gone.
            place ??= new("", link.Offset, link.Part);
        }
        // What is being looked for in a window that is open already stays.
        if (model.ShowConversations) OpenChat(chat, readers.GetValueOrDefault(chat.Key) is { DataContext: ChatModel open } ? open.Words : "", place);
    }

    private void ShowChats(object sender, RoutedEventArgs e)
    {
        if (!model.ShowConversations) return;
        if (chats is null)
        {
            chats = new(model.Chats()) { Owner = this, OpenChat = OpenChat };
            chats.Closed += (_, _) => chats = null;
            chats.Show();
        }
        BringForward(chats);
    }

    private AgentsWindow? agents;
    private void ShowAgents(object sender, RoutedEventArgs e) => ShowAgents();
    public void ShowAgents()
    {
        if (!model.ShowConversations) return;
        if (agents is null)
        {
            agents = new(model.Agents()) { Owner = this, OpenChat = OpenChat };
            agents.Closed += (_, _) => agents = null;
            agents.Show();
        }
        BringForward(agents);
    }

    private async void OpenChat(Chat chat, string words, StepPlace? place)
    {
        if (readers.TryGetValue(chat.Key, out var open))
        {
            if (Files.Same(open.Chat.File, chat.File))
            {
                BringForward(open);
                await open.ShowAsync(words, place);
                return;
            }
            // Its record was moved, such as when Codex archives it, and the window would look for it in the old place.
            open.Close();
        }
        var reader = new ChatWindow(model.Conversation(chat, words, place)) { Owner = this, OpenChat = OpenChat };
        readers[chat.Key] = reader;
        reader.Closed += (_, _) => readers.Remove(chat.Key);
        reader.Show();
        BringForward(reader);
    }

    /// Turned off in Settings, so nothing of a conversation stays on screen.
    private void CloseChats()
    {
        chats?.Close();
        agents?.Close();
        foreach (var reader in readers.Values.ToList()) reader.Close();
    }

    private void Find(object sender, RoutedEventArgs e) { if (model.CanSearch) { SearchBox.Focus(); SearchBox.SelectAll(); } }
    private void SearchKey(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) model.Search = ""; }

    private void Rename(object sender, RoutedEventArgs e) => NameDialog.Rename(this, model, Row(sender)).ShowDialog();

    private void Remove(object sender, RoutedEventArgs e) => new RemoveDialog(this, model, Row(sender)).ShowDialog();

    private async void CreateShortcut(object sender, RoutedEventArgs e)
    {
        var row = Row(sender);
        await model.DoAsync(b => b.CreateShortcut(row.Account), $"A shortcut to “{row.Name}” is on your desktop.", "The shortcut couldn’t be created.");
    }

    private void SignIn(object sender, RoutedEventArgs e) => new BrowserSignInDialog(this, new(model, Row(sender))).ShowDialog();

    private async void OpenTerminal(object sender, RoutedEventArgs e)
    {
        var account = Row(sender).Account;
        await model.DoAsync(b => b.OpenTerminal(account), "", "The terminal couldn’t be opened.");
    }

    private async void OpenBrowser(object sender, RoutedEventArgs e)
    {
        var row = Row(sender);
        string? problem = null;
        // The first time, the person should know what the folder will hold.
        if (model.HasBrowser(row) && (problem = await model.OpenBrowserAsync(row)) is null) return;
        new BrowserDialog(this, model, row, problem).ShowDialog();
    }

    private async void ShowFolder(object sender, RoutedEventArgs e)
    {
        var account = Row(sender).Account;
        await model.DoAsync(b => b.ShowFolder(account), "", "The folder couldn’t be opened.");
    }

    private async void RefreshOne(object sender, RoutedEventArgs e) => await model.RefreshOneAsync(Row(sender));
    private async void Refresh(object sender, RoutedEventArgs e) => await model.RefreshAsync(asked: true);
    private async void CheckForUpdate(object sender, RoutedEventArgs e) => await model.CheckForUpdateAsync(asked: true);
    private async void Update(object sender, RoutedEventArgs e) => await model.UpdateAsync();

    private async void Import(object sender, RoutedEventArgs e)
    {
        var withLogins = false;
        if (model.SavedLogins is { Count: > 0 } names)
        {
            var answer = MessageBox.Show(this,
                $"Bring the saved logins for {string.Join(", ", names)} too, so you don’t have to sign in again?\n\n"
                + "Quit Codex Account Switcher first, and stop using it for these accounts afterwards: a login used by both apps can stop working.\n\n"
                + "Choose No to add only the names and sign in to each once.",
                "Import accounts", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (answer == MessageBoxResult.Cancel) return;
            withLogins = answer == MessageBoxResult.Yes;
        }
        await model.ImportAsync(withLogins);
    }

    private void Dismiss(object sender, RoutedEventArgs e) => model.Say("");

    private async void TryAgain(object sender, RoutedEventArgs e)
    {
        await model.LoadAsync();
        await Task.WhenAll(model.PollAsync(), model.RefreshAsync());
    }
}

/// <summary>Shows something only when its text isn't empty.</summary>
internal sealed class TextToVisibility : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string { Length: > 0 } ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>The "Text size" setting in Windows, which WPF doesn't apply by itself.</summary>
internal static class TextSize
{
    public static double Scale { get; set; } =
        Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Accessibility", "TextScaleFactor", 100) is int percent
            ? Math.Clamp(percent, 100, 225) / 100.0 : 1;
}
