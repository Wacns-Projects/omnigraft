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
internal enum Place { Accounts, Usage, Conversations, Agents, Subscriptions, Tools, Projects, Settings }

/// <summary>One line of the menu.</summary>
internal sealed class MenuPlace(Place place, string label, string icon) : Observable
{
    private string count = "", keys = "";
    private bool isReady = true, isLeftOut, isDragged, isOut;
    private Drop drop;

    public Place Place { get; } = place;
    public string Label { get; } = label;
    public string Icon { get; } = icon;
    /// How many there need the person. Empty for none.
    public string Count { get => count; set { if (count == value) return; count = value; Changed(""); } }
    public string Keys { get => keys; set { if (keys == value) return; keys = value; Changed(""); } }
    public string Hint => KeyTip.In(isLeftOut || isOut ? $"{Label}{{key}}{(isLeftOut ? ". " + Phrase.Of("In the menu only while it is open") : "")}{(isOut ? ". " + Phrase.Of("In its own window") : "")}" : Label, keys, "");
    public bool IsReady { get => isReady; set => Set(ref isReady, value); }
    /// Hidden by the person, and here only while it is open.
    public bool IsLeftOut { get => isLeftOut; set { if (isLeftOut == value) return; isLeftOut = value; Changed(""); } }
    /// In a window of its own.
    public bool IsOut { get => isOut; set { if (isOut == value) return; isOut = value; Changed(""); } }
    public bool IsDragged { get => isDragged; set => Set(ref isDragged, value); }
    /// Where the page that is dragged would land beside this one.
    public Drop Drop { get => drop; set => Set(ref drop, value); }
    public string Spoken => (count.Length > 0 ? Phrase.Count(int.TryParse(count, CultureInfo.CurrentCulture, out var waits) ? waits : 0, $"{Label}, {count} waiting for you", $"{Label}, {count:count} waiting for you") : Label)
        + (isLeftOut ? Phrase.Comma + Phrase.Of("in the menu only while it is open") : "") + (isOut ? Phrase.Comma + Phrase.Of("in its own window") : "");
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
        MakeTerminals = () => new(model);
        model.ShowTerminals = ShowTerminals;
        ComeForward = () => { if (!IsVisible) Show(); Bring(this); };
        DataContext = model;
        KeyTip.SetKeys(this, model.Keys);
        WindowFamily.Follow(this, model);
        InitializeComponent();
        Languages.Dress(this);
        GrowingWindow.Follow(this, Root, () => Least, () => { if (IsLoaded) Fit(); });
        Width = Math.Min(1180 * TextSize.Scale, SystemParameters.WorkArea.Width);
        Height = Math.Min(780 * TextSize.Scale, SystemParameters.WorkArea.Height);
        SizeChanged += (_, _) => Fit();
        Root.SizeChanged += (_, _) => FitPlaces();
        Updates.SizeChanged += (_, _) => FitPlaces();
        places.CollectionChanged += (_, _) => FitPlaces();
        Menu.ItemsSource = places;
        StartMenu();
        ShowPlaces();
        model.PropertyChanged += (_, _) => { if (!model.ShowConversations) CloseChats(); ShowPlaces(); LookIfShown(); GoBack(); };
        model.AgentAlerts.WaitingChanged += ShowWaiting;
        model.AgentAlerts.IsShown = IsMenuShown;
        IsVisibleChanged += (_, _) => { LookIfShown(); GoBack(); };
        StateChanged += (_, _) => { LookIfShown(); GoBack(); };
        model.MessageShown += SayMessage;
        Activated += (_, _) => TakeKeyboardLater();
        model.UpdateAnswered += () => Announce(UpdateText);
        model.HasTyped = () => HasTyped;
        FollowUpdates();
        FollowGuide();
        model.WithheldShown += SayWithheld;
        model.NamesChanged += NamesChanged;
        FollowLook();
        FollowZoomKeys(this);
        PreviewKeyDown += (_, e) =>
        {
            // A box that takes a combination says itself what is wrong with this one.
            if (!model.IsChoosingKey && !Locking.Covers(this) && model.Keys.Pressed(e) is { } action) e.Handled = Do(action, held: e.IsRepeat);
        };
        Menu.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; GoTo((MenuDrag.LineAt(e.OriginalSource)?.DataContext as MenuPlace)?.Place ?? at); } };
        KeyDown += (_, e) => PageKey(Page, e);
        Closed += (_, _) => { model.NamesChanged -= NamesChanged; CloseOuts(); foreach (var page in pages.Values) page.Close(); CloseReaders(); live?.End(); crew?.Close(); };
        Go(Place.Accounts);
    }

    /// False when it does nothing here. While the key is held, it counts once. In the window of a page, the keys are about that page, and what belongs to this window brings it to the front.
    private bool Do(KeyAction action, bool held, OutWindow? from = null)
    {
        var on = from?.Page ?? Page;
        if (action is KeyAction.Find or KeyAction.Refresh)
        {
            var command = action == KeyAction.Find ? AppCommands.Find : AppCommands.Refresh;
            if (!command.CanExecute(null, on)) return false;
            if (!held) command.Execute(null, on);
            return true;
        }
        // Also one that is hidden from the menu, as only a key of the person's own choice gets here for it.
        var place = Reachable.FirstOrDefault(p => p.IsReady && MenuPages.KeyOf(p.Place) == action);
        if (place is null && action is not (KeyAction.Palette or KeyAction.Names or KeyAction.AddAccount or KeyAction.Help)) return false;
        if (held) return true;
        if (from is not null && (place is { } its ? !IsOut(its.Place) : action == KeyAction.AddAccount)) ComeForward();
        if (place is not null) GoTo(place.Place);
        else if (action == KeyAction.Help) ShowHelp(HowTos.For(from?.Place ?? at));
        else if (action == KeyAction.Palette) FindOrDo(from);
        else if (action == KeyAction.Names) SwitchNames(from);
        else AddAccount(this, new());
        return true;
    }

    /// Keys of the page also work while the menu, or nothing at all, has the keyboard.
    private static void PageKey(AppPage page, KeyEventArgs e)
    {
        // Under the cover of a lock it has no window.
        if (Window.GetWindow(page) is null) return;
        if (e.Key == Key.Escape && page is AccountsPage { HasMore: true } accounts)
        {
            e.Handled = true;
            accounts.Leave();
            return;
        }
        if (page.InputBindings.OfType<KeyBinding>().FirstOrDefault(k => k.Key == e.Key && k.Modifiers == Keyboard.Modifiers)?.Command is not RoutedCommand command || !command.CanExecute(null, page)) return;
        e.Handled = true;
        command.Execute(null, page);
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
        ToldAbout?.Invoke(about, text);
    }

    internal static event Action<string>? Told;
    internal static event Action<UIElement, string>? ToldAbout;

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
        // On one line there, as every line is taken from the page. Why an update waits would be a tall column beside the buttons in a narrow window.
        var isBeside = IsRail && !(model.ExplainsWait && ActualWidth / TextSize.Scale < 620);
        DockPanel.SetDock(UpdateButtons, isBeside ? Dock.Right : Dock.Bottom);
        UpdateButtons.Margin = isBeside ? new(12, 0, 0, 0) : new(0, 6, 0, 0);
    }

    /// The lines of the menu are lower where a small window with large text hasn't the room for all of them. With still less it scrolls.
    public static readonly DependencyProperty PlaceHeightProperty = DependencyProperty.Register(nameof(PlaceHeight), typeof(double), typeof(MainWindow), new(38.0));
    public double PlaceHeight { get => (double)GetValue(PlaceHeightProperty); set => SetValue(PlaceHeightProperty, value); }
    public static readonly DependencyProperty PlaceGapProperty = DependencyProperty.Register(nameof(PlaceGap), typeof(Thickness), typeof(MainWindow), new(new Thickness(0, 2, 0, 2)));
    public Thickness PlaceGap { get => (Thickness)GetValue(PlaceGapProperty); set => SetValue(PlaceGapProperty, value); }

    private void FitPlaces()
    {
        if (Root.ActualHeight <= 0 || places.Count == 0) return;
        // The one that is there only while it is open has a line above it.
        var room = Root.ActualHeight - Updates.ActualHeight - Updates.Margin.Top - Updates.Margin.Bottom - 7;
        var isLow = room < 20 + places.Count * 42;
        PlaceHeight = isLow ? Math.Clamp(Math.Floor((room - 8) / places.Count) - 2, 26, 38) : 38;
        PlaceGap = isLow ? new(0, 1, 0, 1) : new(0, 2, 0, 2);
        Menu.Padding = isLow ? new(6, 4, 6, 4) : new(6, 14, 6, 6);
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
            place.IsOut = IsOut(place.Place);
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

    /// Opens a page from anywhere, also one that is hidden from the menu, unless its feature is turned off. One in a window of its own comes to the front there.
    internal AppPage Go(Place place)
    {
        // The newest way counts, also when an earlier one still waits for a dialog.
        awaited = null;
        if (outs.TryGetValue(place, out var window))
        {
            led = window;
            Bring(window);
            return window.Page;
        }
        led = null;
        if (MenuPages.IsThere(model.Settings, place)) Open(place);
        return Page;
    }

    /// The same, and the person goes on there with the keyboard.
    internal AppPage GoTo(Place place)
    {
        var page = Go(place);
        // The parts of a page that is new aren't there before this.
        page.UpdateLayout();
        page.TakeKeyboard();
        return page;
    }

    private void Open(Place place)
    {
        var page = ShownAt(place);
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
        comesBack = true;
        GoBack();
        if (!Enum.GetNames<Place>().Contains(page)) return;
        wished = Enum.Parse<Place>(page);
        GoBack();
    }

    private Place? wished;
    private void GoBack()
    {
        if (!IsVisible || !model.ShowsList) return;
        PutBackLeft();
        ShowOutsAgain();
        if (wished is not { } place) return;
        wished = null;
        if (MenuPages.IsThere(model.Settings, place)) Open(place);
    }
    internal string PageNow => (wished ?? at).ToString();

    /// Set by the running app. A picture or a test can't be quit.
    public Action? Quit { get; init; }
    /// For the palette, where it is only a word away.
    internal Func<string, bool> Confirm { get; init; }

    /// Asked in the window that the button is in.
    private void AskToQuit(Window from) { if (Quit is { } quit && (model.AsksToEndPages || QuestionBox.Asks(from, PaletteLines.QuitQuestion, image: MessageBoxImage.Question))) quit(); }

    internal IReadOnlyList<MenuPlace> PlacesNow => places;
    internal SettingsPage SettingsHere => (SettingsPage)PageOf(Place.Settings);
    /// In the window it is opened from, which also hears what came of it.
    internal PaletteWindow MakePalette(Window? from = null) => new(new PaletteLines(this, model, from));

    internal void SwitchNames(Window? from = null)
    {
        model.HideNames = !model.HideNames;
        Tell(from ?? this, model.HideNames ? Phrase.Of("Names are hidden") : Phrase.Of("Names are shown"));
    }

    private void FindOrDo(Window? from)
    {
        var palette = MakePalette(from);
        palette.Owner = from ?? this;
        OnScreen.Centre(palette, palette.Owner);
        palette.ShowDialog();
        // Only now, as it can ask something in a dialog of its own.
        if (palette.Chosen is not { } chosen) return;
        // Most of it is asked, answered or shown in this window.
        if (from is not null && !chosen.IsAnywhere) ComeForward();
        chosen.Go();
    }

    private AppPage PageOf(Place place)
    {
        if (pages.TryGetValue(place, out var page)) return page;
        pages[place] = page = place switch
        {
            Place.Usage => new TokensPage(model.Tokens()) { Resets = new(model), OpenComputers = () => new ComputersDialog(GetWindow(pages[Place.Usage]) ?? this, model).ShowDialog(), OpenPhone = () => new PhoneDialog(GetWindow(pages[Place.Usage]) ?? this, model).ShowDialog(),
                OpenMetrics = () => new MetricsDialog(GetWindow(pages[Place.Usage]) ?? this, model).ShowDialog(),
                OpenCodeSettings = (from, its) => { if (model.AllRows.FirstOrDefault(r => r.Account.Provider == its.Provider && r.Account.DataDir == its.DataDir) is { } row && CodeSettings.Has(row.Account)) new CodeSettingsDialog(from, model, row).ShowDialog(); },
                OpenSubscriptions = () => { if (IsOut(Place.Usage) && !IsOut(Place.Subscriptions)) ComeForward(); GoTo(Place.Subscriptions); } },
            Place.Conversations => new ChatsPage(model.Chats()) { OpenChat = OpenChat, StartChat = () => StartChat() },
            Place.Agents => new AgentsPage(model.Agents()) { OwnTerminals = model.OwnTerminals, OpenTerminals = AskForTerminals, Planned = model.Planned, Crew = model.Crew, OpenCrew = () => ShowCrew(), OpenPlanned = () => new PlannedDialog(GetWindow(pages[Place.Agents]) ?? this, model).ShowDialog(), OpenChat = OpenChat, Waiting = model.AgentAlerts.SeenOnPage, OpenLeft = left => new LeftDialog(model, left) { Owner = GetWindow(pages[Place.Agents]) ?? this }.ShowDialog(),
                OpenStopped = stopped => new StoppedDialog(model, stopped) { Owner = GetWindow(pages[Place.Agents]) ?? this }.ShowDialog() },
            Place.Subscriptions => new SubscriptionsPage(model),
            Place.Tools => new ToolsPage(model),
            Place.Projects => new ProjectsPage(model),
            Place.Settings => new SettingsPage(model) { Quit = AskToQuit },
            _ => new AccountsPage(model),
        };
        page.Visibility = Visibility.Collapsed;
        System.Windows.Automation.AutomationProperties.SetName(page, page.Title);
        Pages.Children.Add(page);
        PutBack(place, page);
        return page;
    }

    internal void AddAccount(object sender, RoutedEventArgs e) { GoTo(Place.Accounts); Accounts.Add(); }

    internal async void ShowNews(object sender, RoutedEventArgs e)
    {
        if (model.NewsPage is { } page)
        {
            if (await model.OpenPageAsync(page) is { Length: > 0 } problem) model.SayUpdate(problem, true);
        }
        else new NewsWindow(model) { Owner = this }.ShowDialog();
    }

    /// Every way to a window of ours goes through here: a notification, a link, a key, the palette and the menu. A dialog that has to be answered first comes before it.
    private void Bring(Window window)
    {
        if (window.WindowState == WindowState.Minimized) window.WindowState = window is OutWindow its ? its.Spot.Before : WindowState.Normal;
        // The dialog went away with this window, so only this one can bring it back.
        if (!WindowFamily.BringForward(window) && window != this) ComeForward();
    }

    /// The open conversations, by their key. This window doesn't own them, or Windows would keep them in front of the list. They stay
    /// while this one is only hidden by the clock, and end with it.
    private readonly Dictionary<string, ChatWindow> readers = [];

    /// From outside the app. It only ever shows a conversation.
    public async Task OpenLinkAsync(ChatLink link)
    {
        if (!model.ShowConversations) { model.Say(Phrase.Of("Conversations are turned off. Turn on Show conversations in Settings to open this link."), true); return; }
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
    private void CloseReaders()
    {
        // Closing one brings another window forward, which can lead here again. A window that is closing can't be closed twice.
        while (readers.Count > 0)
        {
            var (key, reader) = readers.First();
            readers.Remove(key);
            reader.Close();
        }
    }

    public void ShowAgents() => ShowPage(Place.Agents);

    /// From a notification. No page can be used while a dialog is open, so that comes first.
    internal void ShowPage(Place place)
    {
        if (!MenuPages.IsThere(model.Settings, place)) return;
        if (OpenDialog() is not { } dialog) { GoTo(place); return; }
        led = outs.GetValueOrDefault(place);
        Bring(led ?? dialog);
        awaited = place;
        if (waitedFor == dialog) return;
        waitedFor = dialog;
        // Another one can be open under it.
        dialog.Closed += (_, _) => { waitedFor = null; Dispatcher.BeginInvoke(() => { if (awaited is { } page && (IsVisible || IsOut(page))) ShowPage(page); }); };
    }
    /// Shown once the dialog that is in the way is closed. A later choice in it goes first.
    private Place? awaited;
    /// The person has chosen something else to look at.
    internal void AwaitNothing() => awaited = null;
    private Window? waitedFor;

    /// The only window of ours that can be used now, or null when all can.
    internal Window? OpenDialog()
    {
        static IEnumerable<Window> Under(Window window) => window.OwnedWindows.Cast<Window>().SelectMany(o => Under(o).Append(o));
        return ComponentDispatcher.IsThreadModal ? readers.Values.Concat<Window>(outs.Values).Append(this).Concat(live is null ? [] : [live]).Concat(crew is null ? [] : [crew]).Concat(terminals is null ? [] : [terminals]).SelectMany(Under).FirstOrDefault(w => w.IsVisible && IsWindowEnabled(new WindowInteropHelper(w).Handle)) : null;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsWindowEnabled(nint window);

    private async void OpenChat(Chat chat, string words, StepPlace? place)
    {
        if (readers.TryGetValue(chat.Key, out var open))
        {
            if (Files.Same(open.Chat.File, chat.File))
            {
                Bring(open);
                await open.ShowAsync(words, place);
                return;
            }
            // Its record was moved, such as when Codex archives it, and the window would look for it in the old place.
            open.Close();
        }
        var reader = new ChatWindow(model.Conversation(chat, words, place)) { OpenChat = OpenChat, GoOn = GoOnHere };
        KeyTip.SetKeys(reader, model.Keys);
        // Or it would open behind this one.
        WindowFamily.Follow(reader, model);
        readers[chat.Key] = reader;
        FollowZoomKeys(reader);
        reader.Closed += (_, _) => readers.Remove(chat.Key);
        OnScreen.Centre(reader, outs.Values.FirstOrDefault(o => o.IsActive) ?? (Window)this);
        reader.Show();
        Bring(reader);
    }

    private LiveWindow? live;
    internal LiveWindow? Live => live;

    /// The window with the chats that are held here. What was open in it the last time comes back with it.
    internal async Task<LiveWindow> ShowLiveAsync()
    {
        if (live is { } open) { Bring(open); return open; }
        var its = live = new LiveWindow(model.Live) { Accepts = owner => RiskDialog.Accepts(owner, model, Risk.Chat) };
        KeyTip.SetKeys(its, model.Keys);
        WindowFamily.Follow(its, model);
        FollowZoomKeys(its);
        its.Closed += (_, _) => { if (live == its) live = null; };
        OnScreen.Centre(its, outs.Values.FirstOrDefault(o => o.IsActive) ?? (Window)this);
        its.Show();
        Bring(its);
        await model.Live.RestoreAsync();
        return its;
    }
    internal async void StartChat(string folder = "", Account? account = null) { await ShowLiveAsync(); if (live is not null) model.Live.New(folder, account); }
    internal async Task ChatWithAsync(OwnAgent agent)
    {
        await model.Crew.LoadAsync();
        if (model.AllRows.FirstOrDefault(r => MainModel.LinkTo(r) == agent.Account) is not { } home) return;
        await ShowLiveAsync();
        if (live is not null) await model.Live.NewAsync(agent, home);
    }

    private CrewWindow? crew;
    internal CrewWindow? Crew => crew;
    /// The board and the person's own agents.
    internal void ShowCrew(CrewPart part = CrewPart.Board)
    {
        if (crew is { } open) { open.Show(part); Bring(open); return; }
        var its = crew = new CrewWindow(model, part) { Chat = agent => _ = ChatWithAsync(agent), GoOn = GoOnHere };
        KeyTip.SetKeys(its, model.Keys);
        WindowFamily.Follow(its, model);
        FollowZoomKeys(its);
        its.Closed += (_, _) => { if (crew == its) crew = null; };
        OnScreen.Centre(its, outs.Values.FirstOrDefault(o => o.IsActive) ?? (Window)this);
        its.Show();
        Bring(its);
    }
    private async void GoOnHere(Chat chat) { await ShowLiveAsync(); if (live is not null) await model.Live.TakeUpAsync(chat); }

    /// Turned off in Settings, so nothing of a conversation stays on screen.
    private void CloseChats()
    {
        foreach (var place in new[] { Place.Conversations, Place.Agents })
        {
            EndOut(place);
            if (!pages.TryGetValue(place, out var page)) continue;
            if (at == place) Go(Place.Accounts);
            pages.Remove(place);
            Pages.Children.Remove(page);
            page.Close();
        }
        CloseReaders();
        live?.Close();
        crew?.Close();
    }

    /// The pages write their names anew. Hiding also closes or covers what is open over any window, as that can be a real name in a box.
    private void NamesChanged() => model.Lock.Lifted(WriteNames);
    private void WriteNames()
    {
        // The small window has dialogs of its own.
        var all = readers.Values.Concat<Window>(outs.Values).Append(this).Union(Application.Current?.Windows.Cast<Window>().Where(w => w.Owner is null) ?? []).ToList();
        if (model.HideNames)
        {
            QuestionBox.CloseAll();
            Covered.CloseOver(all);
            foreach (var reader in readers.Values.ToList()) Covered.Close(reader);
            if (live is not null) Covered.Close(live);
            if (crew is not null) Covered.Close(crew);
            if (terminals is not null) Covered.Close(terminals);
        }
        else
        {
            foreach (var reader in readers.Values) Covered.Show(reader);
            if (live is not null) Covered.Show(live);
            if (crew is not null) Covered.Show(crew);
            if (terminals is not null) Covered.Show(terminals);
            Covered.ShowOver(all);
        }
        foreach (var page in pages.Values) page.NamesChanged();
        if (live is not null) model.Live.NamesChanged();
        model.Crew.NamesChanged();
    }

}

/// <summary>Shows something only when its text isn't empty.</summary>
internal sealed class TextToVisibility : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string { Length: > 0 } ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
