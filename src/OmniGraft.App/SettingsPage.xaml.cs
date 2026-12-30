using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>One app, to show or hide and to move.</summary>
internal sealed class AppLine(MainModel model, Provider app) : Observable
{
    public Provider App => app;
    /// With the letter that Alt goes with.
    public string Label => app switch { Provider.Claude => "_Claude", Provider.ChatGpt => "C_hatGPT", Provider.Antigravity => "Antigra_vity", Provider.Kimi => "Ki_mi", _ => "_Grok" };
    public bool Shown { get => model.Shows(app); set => model.Show(app, value); }
    public bool CanGoUp => model.Settings.AppOrder[0] != app;
    public bool CanGoDown => model.Settings.AppOrder[^1] != app;
    public string ShowSpoken => Phrase.Of($"Show {Providers.Label(app)}", "what is listed");
    public string UpSpoken => Phrase.Of($"Move {Providers.Label(app)} up");
    public string DownSpoken => Phrase.Of($"Move {Providers.Label(app)} down");
    /// The search of Settings finds the line by this.
    public override string ToString() => Label;
    public void Moved() => Changed("");
}

/// <summary>One category in the list of them.</summary>
internal sealed record CategoryLine(SettingCategory Part)
{
    public string Title => Part.Title;
    public string Icon => Part.Icon;
    public override string ToString() => Title;
}

/// <summary>Every choice the person can make. Each one is saved as it is made.</summary>
internal partial class SettingsPage : AppPage
{
    private readonly MainModel model;
    private readonly ObservableCollection<AppLine> apps;
    private CategoryLine? chosen;

    public SettingsPage(MainModel model)
    {
        this.model = model;
        DataContext = model;
        (Title, Wanted, Least) = (Phrase.Of("Settings"), new(860, 760), new(360, 320));
        InitializeComponent();
        TypedText.Keep(SearchBox);
        Languages.Dress(this);
        StartSearch();
        if (Languages.Ready.Count > 0) (LanguageCard.Visibility, LanguageChoice.ItemsSource) = (Visibility.Visible, Languages.Choices);
        HelpPart.HealthPart.Leads += Lead;
        HowToPart.Leads += Lead;
        Closed += (_, _) => Keep();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) { model.ForgetStartAnswers(); ShowTrayChoices(); ShowScreens(); model.LookAtStart(); model.LookAtClaudeLinks(); _ = model.LookForCommandAsync(); _ = model.Sound.LookAsync(); _ = model.Terminal.LookAsync(); _ = LookForOmniGraftAsync(); _ = LookAtClaudeStopAsync(); return; }
            Keep();
        };
        // The person comes back from the settings of Windows. Nobody tells what was changed there.
        void Look(object? sender, EventArgs e) { if (IsVisible) { model.LookAtStart(); model.LookAgainAtClaudeLinks(); } }
        Loaded += (_, _) => { if (Host is { } window) { window.Activated -= Look; window.Activated += Look; } };
        var wasBlocked = model.StartIsBlocked;
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(MainModel.StartIsBlocked) || model.StartIsBlocked is var isBlocked && isBlocked == wasBlocked) return;
            wasBlocked = isBlocked;
            if (isBlocked) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { if (BlockedText.IsVisible) MainWindow.Announce(BlockedText); });
        };
        model.OldChats.Answered += () => MainWindow.Announce(KeepState);
        model.NamesChanged += ShowTrayChoices;
        model.ClockChanged += ShowQuietTimes;
        model.ScreensChanged += ShowScreens;
        // The search asks which lines there are before the page is shown.
        ShowScreens();
        Closed += (_, _) => { model.NamesChanged -= ShowTrayChoices; model.ClockChanged -= ShowQuietTimes; model.ScreensChanged -= ShowScreens; };
        model.Sound.Answered += () => { if (IsVisible) MainWindow.Announce(LimitSoundState); };
        SizeChanged += (_, _) => Fit();
        CategoryList.ItemsSource = CategoryChoice.ItemsSource = Categories.Children.OfType<SettingCategory>().Select(c => new CategoryLine(c)).ToList();
        CategoryList.SelectedIndex = 0;
        AppList.ItemsSource = apps = new(model.Settings.AppOrder.Select(a => new AppLine(model, a)));
        model.AppsCame += ShowApps;
        Closed += (_, _) => model.AppsCame -= ShowApps;
    }

    /// The category on screen.
    internal SettingCategory Category => chosen!.Part;

    internal void Choose(SettingCategory category) => CategoryList.SelectedItem = CategoryList.Items.Cast<CategoryLine>().First(c => c.Part == category);

    /// Another order or other hidden apps, from another PC.
    private void ShowApps()
    {
        apps.Clear();
        foreach (var app in model.Settings.AppOrder) apps.Add(new(model, app));
    }

    private void CategoryChosen(object sender, SelectionChangedEventArgs e)
    {
        // The choices inside a category send this event up as well.
        if (((Selector)sender).SelectedItem is not CategoryLine line) return;
        Keep();
        var isOther = chosen != line;
        chosen = line;
        SearchBox.Clear();
        CategoryList.SelectedItem = CategoryChoice.SelectedItem = chosen;
        foreach (var part in Categories.Children.OfType<SettingCategory>()) part.Visibility = part == chosen.Part ? Visibility.Visible : Visibility.Collapsed;
        if (isOther) Scroller.ScrollToTop();
    }

    private IEnumerable<SettingLine> Opened => AccountsPage.Parts(Category).OfType<SettingLine>().Where(l => l.Named is Unfold);
    /// Not by the words on screen, which another version or language can say in another way.
    private static string KeyOf(SettingLine line) => (line.English ?? line.Text).Replace("_", "");
    internal override LeftPage? Noted() => model.CanPutThemeBack ? null : new()
    {
        Part = Category.Name, Search = SearchBox.Text, Scrolled = Scroller.VerticalOffset, Opened = [.. Opened.Where(l => ((Unfold)l.Named!).IsChecked == true).Select(KeyOf)],
    };

    protected override async Task PutBackAsync(LeftPage left)
    {
        // Another category was chosen meanwhile, or something is looked for.
        if (CategoryList.SelectedIndex != 0 || SearchBox.Text.Length > 0) return;
        // Version 0.7.36 wrote the title down.
        if (Categories.Children.OfType<SettingCategory>().FirstOrDefault(c => c.Name == left.Part || c.Title == left.Part) is { } category) Choose(category);
        UpdateLayout();
        var opened = left.Opened.Select(o => o.Replace("_", "")).ToList();
        foreach (var line in Opened.Where(l => opened.Contains(KeyOf(l))).ToList()) ((Unfold)line.Named!).IsChecked = true;
        SearchBox.Text = left.Search;
        await ScrollBackAsync(() => Scroller, left.Scrolled);
    }

    private bool IsNarrow => CategoryList.Visibility != Visibility.Visible;

    private void Fit()
    {
        var narrow = ActualWidth < 720;
        CategoryChoice.MinWidth = Math.Clamp(ActualWidth - 48, 0, 240);
        if (narrow == IsNarrow) return;
        var hadKeyboard = (narrow ? (UIElement)CategoryList : CategoryChoice).IsKeyboardFocusWithin;
        CategoryChoice.Visibility = narrow && !IsSearching ? Visibility.Visible : Visibility.Collapsed;
        // Beside the title and above the settings, or on a line of its own.
        Grid.SetRow(SearchPart, narrow ? 1 : 0);
        Grid.SetColumn(SearchPart, narrow ? 0 : 1);
        Grid.SetColumnSpan(SearchPart, narrow ? 2 : 1);
        SearchPart.Margin = narrow ? new(0, 10, 0, 0) : new(24, 0, 0, 0);
        TitleColumn.MinWidth = narrow ? 0 : 196;
        CategoryList.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        if (hadKeyboard) { UpdateLayout(); TakeKeyboard(); }
    }

    public override void TakeKeyboard()
    {
        // The categories are away or without a choice then, and the arrows go through what was found.
        if (IsSearching) SearchBox.Focus();
        else if (IsNarrow) CategoryChoice.Focus();
        else if (CategoryList.ItemContainerGenerator.ContainerFromItem(chosen) is ListBoxItem item) item.Focus();
        else CategoryList.Focus();
    }

    /// Asks first, and quits. Set by the window that knows how.
    internal Action<Window>? Quit { get; init; }
    private void AskToQuit(object sender, RoutedEventArgs e) => Quit?.Invoke(Host);

    private void GoToAgents(object sender, RoutedEventArgs e) => GoTo(Agents);
    private void GoToConversations(object sender, RoutedEventArgs e) => GoTo(Conversations);
    private void GoTo(SettingCategory category) { Choose(category); TakeKeyboard(); }

    /// The box in use hands over its text only when the keyboard leaves it.
    private void Keep()
    {
        (Held as System.Windows.Controls.TextBox)?.GetBindingExpression(System.Windows.Controls.TextBox.TextProperty)?.UpdateSource();
    }

    private void ChooseLimits(object sender, RoutedEventArgs e) => new LimitsDialog(model) { Owner = Host }.ShowDialog();

    private void ChooseMiniLimits(object sender, RoutedEventArgs e) => new MiniLimitsDialog(model) { Owner = Host }.ShowDialog();
    private void ShowLevels(object sender, RoutedEventArgs e) => new LevelsDialog(model) { Owner = Host }.ShowDialog();
    private void ShowNotices(object sender, RoutedEventArgs e) { if (Host is MainWindow window) window.ShowNotices(); else new PastNoticesDialog(model) { Owner = Host }.ShowDialog(); }
    private void ShowCommand(object sender, RoutedEventArgs e) => new CommandDialog(model) { Owner = Host }.ShowDialog();
    private void ChooseWidgets(object sender, RoutedEventArgs e) => new WidgetsDialog(model) { Owner = Host }.ShowDialog();
    private void ShowService(object sender, RoutedEventArgs e) => new MessageServiceDialog(Host, model).ShowDialog();
    private void TrySound(object sender, RoutedEventArgs e) => model.Sound.Try();

    private void ShowAnswers(object sender, RoutedEventArgs e) => new AnswersDialog(model) { Owner = Host }.ShowDialog();

    private void ShowAskUsage(object sender, RoutedEventArgs e) { if (HiddenNames.MayShowReal(Host)) new AskUsageDialog(model.OmniGraftProgram, model.NamesSent, McpSetup.Variables()) { Owner = Host }.ShowDialog(); }

    private void ShowSignIns(object sender, RoutedEventArgs e) { if (!HiddenNames.MayShowReal(Host)) return; new SignInsDialog(model) { Owner = Host }.ShowDialog(); ShowTrayChoices(); }

    private void ShowCommands(object sender, RoutedEventArgs e) { if (HiddenNames.MayShowReal(Host)) new CommandsDialog(model) { Owner = Host }.ShowDialog(); }

    private void ExportAccounts(object sender, RoutedEventArgs e) => new ExportAccountsDialog(model) { Owner = Host }.ShowDialog();
    private void ImportAccounts(object sender, RoutedEventArgs e) { if (!HiddenNames.MayShowReal(Host)) return; new ImportAccountsDialog(model) { Owner = Host }.ShowDialog(); ShowTrayChoices(); }

    private void Up(object sender, RoutedEventArgs e) => Move(sender, up: true);
    private void Down(object sender, RoutedEventArgs e) => Move(sender, up: false);

    private void Move(object sender, bool up)
    {
        var line = (AppLine)((FrameworkElement)sender).DataContext;
        var from = apps.IndexOf(line);
        model.MoveApp(line.App, up);
        var at = model.Settings.AppOrder.IndexOf(line.App);
        apps.Move(from, at);
        foreach (var app in apps) app.Moved();
        MovedLine.FocusArrow(AppList, at, up);
    }

    /// Accounts of an app that is hidden can't be chosen for the icon, and the others are listed in the order of the apps.
    private void AppsChanged(object sender, RoutedEventArgs e) => ShowTrayChoices();

    /// The page stays while accounts come, go and get other names.
    private void ShowTrayChoices()
    {
        TrayChoice.ItemsSource = model.TrayChoices;
        TrayChoice.GetBindingExpression(Selector.SelectedValueProperty)?.UpdateTarget();
    }

    private void ShowQuietTimes()
    {
        foreach (var box in new[] { QuietFromChoice, QuietToChoice })
        {
            box.ItemsSource = model.QuietTimes;
            box.GetBindingExpression(Selector.SelectedValueProperty)?.UpdateTarget();
        }
    }

    /// Screens can come and go, also while the page is open.
    private void ShowScreens()
    {
        MiniScreenLine.GetBindingExpression(VisibilityProperty)?.UpdateTarget();
        Fill(MiniScreenChoice, model.MiniScreens);
        // Not bound: once "Where it was last" is chosen with one screen, it would vanish while the keyboard is in it.
        OpenOnLine.Visibility = model.OffersOpenOn ? Visibility.Visible : Visibility.Collapsed;
        Fill(OpenOnChoice, model.OpenOnChoices);

        static void Fill(ComboBox box, System.Collections.IEnumerable choices)
        {
            box.ItemsSource = choices;
            box.GetBindingExpression(Selector.SelectedItemProperty)?.UpdateTarget();
        }
    }

    /// The page as it opens for the settings of agents.
    public static SettingsPage AtAgents(MainModel model)
    {
        var page = new SettingsPage(model);
        page.Choose(page.Agents);
        return page;
    }

    /// The page as it opens for dictation.
    public static SettingsPage AtDictation(MainModel model)
    {
        var page = new SettingsPage(model);
        page.Choose(page.Dictating);
        return page;
    }

    private void ChooseSound(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = Phrase.Of("Sound (*.wav)") + "|*.wav", InitialDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media") };
        if (dialog.ShowDialog(Host) == true) model.AgentSound = dialog.FileName;
    }

    private async void ChooseLimitSound(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = Phrase.Of("Sound (*.wav)") + "|*.wav" };
        if (dialog.ShowDialog(Host) == true) await TakeSoundAsync(dialog.FileName);
    }

    internal async Task TakeSoundAsync(string path)
    {
        await model.Sound.TakeAsync(path);
        LimitSoundChoice.ItemsSource = model.Sound.Choices;
        LimitSoundChoice.GetBindingExpression(Selector.SelectedValueProperty)?.UpdateTarget();
        if (model.Sound.State.Length > 0) MainWindow.Announce(LimitSoundState);
    }

    private async void ShowStartupApps(object sender, RoutedEventArgs e)
    {
        await model.ShowStartupAppsAsync();
        if (model.StartAnswer.Length > 0) MainWindow.Announce(StartupText);
    }

    private async void AskForLinks(object sender, RoutedEventArgs e)
    {
        await model.AskForClaudeLinksAsync();
        if (model.ClaudeLinkAnswer.Length > 0) MainWindow.Announce(LinkAnswer);
    }

    private async void ShowDefaultApps(object sender, RoutedEventArgs e)
    {
        await model.ShowDefaultAppsAsync();
        if (model.ClaudeLinkAnswer.Length > 0) MainWindow.Announce(LinkAnswer);
    }

    /// The next step of a finding in the health check.
    private void ShowInternet()
    {
        GoTo(WindowsAndUpdates);
        UpdateLayout();
        InternetPart.BringIntoView();
        InternetPart.OfflineSwitch.Focus();
    }

    private void Lead(HealthPlace to)
    {
        if (to == HealthPlace.Storage) GoTo(Storage);
        else if (to == HealthPlace.Internet) ShowInternet();
        else ShowCommands(this, new());
    }
}
