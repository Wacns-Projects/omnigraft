using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>The places of the menu, from top to bottom.</summary>
internal enum Place { Accounts, Usage, Conversations, Agents, Subscriptions, Settings }

/// <summary>One line of the menu.</summary>
internal sealed class MenuPlace(Place place, string label, string icon) : Observable
{
    private string count = "", keys = "";
    private bool isReady = true, isLeftOut, isDragged;
    private Drop drop;

    public Place Place { get; } = place;
    public string Label { get; } = label;
    public string Icon { get; } = icon;
    /// How many there need the person. Empty for none.
    public string Count { get => count; set { if (count == value) return; count = value; Changed(""); } }
    public string Keys { get => keys; set { if (keys == value) return; keys = value; Changed(""); } }
    public string Hint => KeyTip.In(isLeftOut ? $"{Label}{{key}}. In the menu only while it is open" : Label, keys, "");
    public bool IsReady { get => isReady; set => Set(ref isReady, value); }
    /// Hidden by the person, and here only while it is open.
    public bool IsLeftOut { get => isLeftOut; set { if (isLeftOut == value) return; isLeftOut = value; Changed(""); } }
    public bool IsDragged { get => isDragged; set => Set(ref isDragged, value); }
    /// Where the page that is dragged would land beside this one.
    public Drop Drop { get => drop; set => Set(ref drop, value); }
    public string Spoken => (count.Length > 0 ? $"{Label}, {count} waiting for you" : Label) + (isLeftOut ? ", in the menu only while it is open" : "");
    public override string ToString() => Spoken;
}

/// <summary>The menu, and the page that is chosen in it.</summary>
internal partial class MainWindow : Window
{
    public static readonly DependencyProperty IsRailProperty = DependencyProperty.Register(nameof(IsRail), typeof(bool), typeof(MainWindow));

    private readonly MainModel model;
    private readonly System.Collections.ObjectModel.ObservableCollection<MenuPlace> places = [];
    private readonly Dictionary<Place, AppPage> pages = [];
    /// By the number of the place, whatever the order in the menu is.
    private readonly MenuPlace[] all = [.. Enum.GetValues<Place>().Select(p => new MenuPlace(p, MenuPages.Label(p), MenuPages.Icon(p)))];

    public MainWindow(MainModel model)
    {
        this.model = model;
        Confirm = question => QuestionBox.Asks(this, question, image: MessageBoxImage.Question);
        DataContext = model;
        KeyTip.SetKeys(this, model.Keys);
        WindowFamily.Follow(this, model);
        InitializeComponent();
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        // Narrower than this, or lower, large text would leave no room for a page beside the menu.
        MinWidth = Math.Min(Math.Max(440, 400 * TextSize.Scale), SystemParameters.WorkArea.Width);
        MinHeight = Math.Min(Math.Max(420, 340 * TextSize.Scale), SystemParameters.WorkArea.Height);
        Width = Math.Min(1180 * TextSize.Scale, SystemParameters.WorkArea.Width);
        Height = Math.Min(780 * TextSize.Scale, SystemParameters.WorkArea.Height);
        SizeChanged += (_, _) => Fit();
        Menu.ItemsSource = places;
        StartMenu();
        ShowPlaces();
        model.PropertyChanged += (_, _) => { if (!model.ShowConversations) CloseChats(); ShowPlaces(); LookIfShown(); GoBack(); };
        model.AgentAlerts.WaitingChanged += ShowWaiting;
        model.AgentAlerts.IsShown = IsMenuShown;
        IsVisibleChanged += (_, _) => { LookIfShown(); GoBack(); };
        StateChanged += (_, _) => LookIfShown();
        model.MessageShown += () => Announce(MessageText);
        model.UpdateAnswered += () => Announce(UpdateText);
        model.WithheldShown += SayWithheld;
        model.NamesChanged += NamesChanged;
        PreviewKeyDown += (_, e) =>
        {
            // A box that takes a combination says itself what is wrong with this one.
            if (!model.IsChoosingKey && model.Keys.Pressed(e) is { } action) e.Handled = Do(action, held: e.IsRepeat);
        };
        Menu.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; GoTo((MenuDrag.LineAt(e.OriginalSource)?.DataContext as MenuPlace)?.Place ?? at); } };
        KeyDown += PageKey;
        Closed += (_, _) => { model.NamesChanged -= NamesChanged; foreach (var page in pages.Values) page.Close(); CloseReaders(); };
        Go(Place.Accounts);
    }

    /// False when it does nothing here. While the key is held, it counts once.
    private bool Do(KeyAction action, bool held)
    {
        if (action is KeyAction.Find or KeyAction.Refresh)
        {
            var command = action == KeyAction.Find ? AppCommands.Find : AppCommands.Refresh;
            if (!command.CanExecute(null, Page)) return false;
            if (!held) command.Execute(null, Page);
            return true;
        }
        // Also one that is hidden from the menu, as only a key of the person's own choice gets here for it.
        var place = Reachable.FirstOrDefault(p => p.IsReady && MenuPages.KeyOf(p.Place) == action);
        if (place is null && action is not (KeyAction.Palette or KeyAction.Names or KeyAction.AddAccount)) return false;
        if (held) return true;
        if (place is not null) GoTo(place.Place);
        else if (action == KeyAction.Palette) FindOrDo();
        else if (action == KeyAction.Names) SwitchNames();
        else AddAccount(this, new());
        return true;
    }

    /// Keys of the page also work while the menu, or nothing at all, has the keyboard.
    private void PageKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && Page is AccountsPage { HasMore: true } accounts)
        {
            e.Handled = true;
            accounts.Leave();
            return;
        }
        if (Page.InputBindings.OfType<KeyBinding>().FirstOrDefault(k => k.Key == e.Key && k.Modifiers == Keyboard.Modifiers)?.Command is not RoutedCommand command || !command.CanExecute(null, Page)) return;
        e.Handled = true;
        command.Execute(null, Page);
    }

    /// WPF doesn't tell a screen reader about new text by itself. What isn't on screen is told by a notification or not at all, so that nothing is heard twice.
    internal static void Announce(UIElement text)
    {
        if (Messages.IsOnlyRewritten(text)) return;
        Messages.Told(text);
        if (!text.IsVisible || GetWindow(text) is { WindowState: WindowState.Minimized }) return;
        (UIElementAutomationPeer.FromElement(text) ?? UIElementAutomationPeer.CreatePeerForElement(text)).RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        Announced?.Invoke(text);
    }

    /// Says something that isn't written anywhere, such as a new place in a list.
    internal static void Tell(UIElement about, string text)
    {
        (UIElementAutomationPeer.FromElement(about) ?? UIElementAutomationPeer.CreatePeerForElement(about))?.RaiseNotificationEvent(System.Windows.Automation.AutomationNotificationKind.ActionCompleted, System.Windows.Automation.AutomationNotificationProcessing.MostRecent, text, "OmniGraft.Moved");
        Told?.Invoke(text);
    }

    internal static event Action<string>? Told;

    /// For the tests, as Windows doesn't tell what was read out.
    internal static event Action<UIElement>? Announced;

    /// The menu has only room for its pictures.
    public bool IsRail { get => (bool)GetValue(IsRailProperty); set => SetValue(IsRailProperty, value); }

    /// The page on screen.
    internal AppPage Page { get; private set; } = null!;
    private Place at;
    internal AccountsPage Accounts => (AccountsPage)PageOf(Place.Accounts);

    /// The list of accounts is on screen, and not another page.
    internal bool ShowsAccounts => Accounts.IsVisible && WindowState != WindowState.Minimized;

    private void Fit()
    {
        IsRail = ActualWidth / TextSize.Scale < 760;
        Menu.Width = IsRail ? 56 : 212;
        Grid.SetRowSpan(PagePart, IsRail ? 1 : 2);
        Grid.SetColumnSpan(Updates, IsRail ? 2 : 1);
        Updates.MaxWidth = IsRail ? double.PositiveInfinity : 212 - Updates.Margin.Left - Updates.Margin.Right;
        // On one line there, as every line is taken from the page.
        DockPanel.SetDock(UpdateButtons, IsRail ? Dock.Right : Dock.Bottom);
        UpdateButtons.Margin = IsRail ? new(12, 0, 0, 0) : new(0, 6, 0, 0);
    }

    private void ShowPlaces()
    {
        var inMenu = MenuPages.InMenu(model.Settings);
        // One that is hidden stands at the end while it is open, as a program that isn't pinned does in the taskbar. So the numbers of the others stay.
        var wanted = inMenu.Concat(MenuPages.LeftOut(model.Settings).Where(p => p == at)).Select(p => all[(int)p]).ToList();
        isPlacing = true;
        places.Follow(wanted);
        foreach (var place in all)
        {
            place.Keys = model.Keys.Text(MenuPages.KeyOf(place.Place));
            place.IsReady = model.ShowsList || MenuPages.Stays(place.Place);
            place.IsLeftOut = MenuPages.IsHidden(model.Settings, place.Place);
        }
        Menu.SelectedItem = all[(int)at];
        isPlacing = false;
        ShowWaiting();
    }

    /// The list says what it lost and got while the lines are put in their places. Nobody chose that.
    private bool isPlacing;
    private bool wasShown;
    private bool IsMenuShown() => IsVisible && WindowState != WindowState.Minimized && places.Contains(all[(int)Place.Agents]);
    private void LookIfShown()
    {
        if (wasShown == IsMenuShown()) return;
        wasShown = !wasShown;
        _ = model.AgentAlerts.ShownChanged();
    }

    private void ShowWaiting() =>
        all[(int)Place.Agents].Count = model.AgentAlerts.Waiting is > 0 and var waits ? waits.ToString(CultureInfo.CurrentCulture) : "";

    private void PlaceChosen(object sender, SelectionChangedEventArgs e)
    {
        if (isPlacing) return;
        // A page that is dragged past others opens none of them, whatever the list chooses meanwhile.
        if (Dragging?.Dragged is null && Menu.SelectedItem is MenuPlace place) Open(place.Place);
        // A click with Ctrl takes the choice away, but the page is still there.
        else if (places.Contains(all[(int)at]) && Menu.SelectedItem != all[(int)at]) Menu.SelectedItem = all[(int)at];
    }

    /// Opens a page from anywhere, also one that is hidden from the menu, unless its feature is turned off.
    internal AppPage Go(Place place)
    {
        if (MenuPages.IsThere(model.Settings, place)) Open(place);
        return Page;
    }

    /// The same, and the person goes on there with the keyboard.
    internal AppPage GoTo(Place place)
    {
        Go(place);
        // The parts of a page that is new aren't there before this.
        UpdateLayout();
        Page.TakeKeyboard();
        return Page;
    }

    private void Open(Place place)
    {
        var page = PageOf(place);
        (at, wished) = (place, null);
        if (page != Page)
        {
            if (Page is not null) Page.Visibility = Visibility.Collapsed;
            (Page = page).Visibility = Visibility.Visible;
        }
        ShowPlaces();
        LookIfShown();
    }

    /// The page of the last time. It waits until the window and the accounts are there, and for nobody who goes elsewhere meanwhile.
    internal void ComeBackTo(string page)
    {
        if (!Enum.GetNames<Place>().Contains(page)) return;
        wished = Enum.Parse<Place>(page);
        GoBack();
    }

    private Place? wished;
    private void GoBack() { if (wished is { } place && IsVisible && model.ShowsList) { wished = null; Go(place); } }
    internal string PageNow => (wished ?? at).ToString();

    /// Set by the running app. A picture or a test can't be quit.
    public Action? Quit { get; init; }
    /// For the palette, where it is only a word away.
    internal Func<string, bool> Confirm { get; init; }

    internal IReadOnlyList<MenuPlace> PlacesNow => places;
    internal SettingsPage SettingsHere => (SettingsPage)PageOf(Place.Settings);
    internal PaletteWindow MakePalette() => new(new PaletteLines(this, model));

    internal void SwitchNames()
    {
        model.HideNames = !model.HideNames;
        Tell(this, model.HideNames ? "Names are hidden" : "Names are shown");
    }

    private void FindOrDo()
    {
        var palette = MakePalette();
        palette.Owner = this;
        OnScreen.Centre(palette, this);
        palette.ShowDialog();
        // Only now, as it can ask something in a dialog of its own.
        palette.Chosen?.Go();
    }

    private AppPage PageOf(Place place)
    {
        if (pages.TryGetValue(place, out var page)) return page;
        pages[place] = page = place switch
        {
            Place.Usage => new TokensPage(model.Tokens()) { OpenSubscriptions = () => GoTo(Place.Subscriptions) },
            Place.Conversations => new ChatsPage(model.Chats()) { OpenChat = OpenChat },
            Place.Agents => new AgentsPage(model.Agents()) { OpenChat = OpenChat, Waiting = model.AgentAlerts.SeenOnPage },
            Place.Subscriptions => new SubscriptionsPage(model),
            Place.Settings => new SettingsPage(model),
            _ => new AccountsPage(model),
        };
        page.Visibility = Visibility.Collapsed;
        System.Windows.Automation.AutomationProperties.SetName(page, page.Title);
        Pages.Children.Add(page);
        return page;
    }

    internal void AddAccount(object sender, RoutedEventArgs e) { GoTo(Place.Accounts); Accounts.Add(); }

    internal async void ShowNews(object sender, RoutedEventArgs e)
    {
        if (model.NewsPage is { } page)
        {
            try { await Task.Run(() => News.OpenPage(page)); }
            catch (Exception ex) { model.SayUpdate(Problem.Describe(ex, "The page couldn’t be opened."), true); }
        }
        else new NewsWindow(model) { Owner = this }.ShowDialog();
    }

    internal static void BringForward(Window window)
    {
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }

    /// The open conversations, by their key. This window doesn't own them, or Windows would keep them in front of the list. They stay
    /// while this one is only hidden by the clock, and end with it.
    private readonly Dictionary<string, ChatWindow> readers = [];

    /// From outside the app. It only ever shows a conversation.
    public async Task OpenLinkAsync(ChatLink link)
    {
        if (!model.ShowConversations) { model.Say("Conversations are turned off. Turn on Show conversations in Settings to open this link.", true); return; }
        if (GoTo(Place.Conversations) is not ChatsPage chats) return;
        if (await chats.FindAsync(link) is not { } chat || !model.ShowConversations) return;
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

    internal IReadOnlyCollection<ChatWindow> Readers => readers.Values;
    private void CloseReaders() { foreach (var reader in readers.Values.ToList()) reader.Close(); }

    /// From a notification. This window can't be used while a dialog is open, so that comes first.
    public void ShowAgents()
    {
        if (!model.ShowConversations) return;
        if (OpenDialog() is not { } dialog) { GoTo(Place.Agents); return; }
        BringForward(dialog);
        if (waitedFor == dialog) return;
        waitedFor = dialog;
        // Another one can be open under it.
        agentsWait = true;
        dialog.Closed += (_, _) => { waitedFor = null; Dispatcher.BeginInvoke(() => { if (IsVisible && agentsWait) ShowAgents(); }); };
    }
    /// Until the dialog that is in the way is closed. A later choice in it goes first.
    private bool agentsWait;
    private Window? waitedFor;

    /// The only window of ours that can be used now, or null when all can.
    internal Window? OpenDialog()
    {
        static IEnumerable<Window> Under(Window window) => window.OwnedWindows.Cast<Window>().SelectMany(o => Under(o).Append(o));
        return ComponentDispatcher.IsThreadModal ? readers.Values.Append<Window>(this).SelectMany(Under).FirstOrDefault(w => w.IsVisible && IsWindowEnabled(new WindowInteropHelper(w).Handle)) : null;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsWindowEnabled(nint window);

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
        var reader = new ChatWindow(model.Conversation(chat, words, place)) { OpenChat = OpenChat };
        KeyTip.SetKeys(reader, model.Keys);
        // Or it would open behind this one.
        WindowFamily.Follow(reader, model);
        readers[chat.Key] = reader;
        reader.Closed += (_, _) => readers.Remove(chat.Key);
        OnScreen.Centre(reader, this);
        reader.Show();
        BringForward(reader);
    }

    /// Turned off in Settings, so nothing of a conversation stays on screen.
    private void CloseChats()
    {
        foreach (var place in new[] { Place.Conversations, Place.Agents })
        {
            if (!pages.TryGetValue(place, out var page)) continue;
            if (Page == page) Go(Place.Accounts);
            pages.Remove(place);
            Pages.Children.Remove(page);
            page.Close();
        }
        CloseReaders();
    }

    /// The pages write their names anew. Hiding also closes or covers what is open over any window, as that can be a real name in a box.
    private void NamesChanged()
    {
        // The small window has dialogs of its own.
        var all = readers.Values.Append<Window>(this).Union(Application.Current?.Windows.Cast<Window>().Where(w => w.Owner is null) ?? []).ToList();
        if (model.HideNames)
        {
            QuestionBox.CloseAll();
            Covered.CloseOver(all);
            foreach (var reader in readers.Values.ToList()) Covered.Close(reader);
        }
        else
        {
            foreach (var reader in readers.Values) Covered.Show(reader);
            Covered.ShowOver(all);
        }
        foreach (var page in pages.Values) page.NamesChanged();
    }

    private async void CheckForUpdate(object sender, RoutedEventArgs e) => await model.CheckForUpdateAsync(asked: true);
    private async void Update(object sender, RoutedEventArgs e) => await model.UpdateAsync();
    private void Dismiss(object sender, RoutedEventArgs e) => model.Say("");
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
