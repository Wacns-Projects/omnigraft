using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Terminals in OmniGraft, up to two beside each other. One page of WebView2 draws all of them, from files that came with OmniGraft. It can load nothing else, and whatever it wants goes through TerminalsModel.</summary>
internal partial class TerminalsWindow : Window
{
    /// Never looked up, as WebView2 takes it from the folder. Names that end so belong to nobody (RFC 2606).
    private const string Host = "omnigraft-terminal.example";
    internal const string Address = $"https://{Host}/index.html";
    private static readonly DependencyProperty InkProperty = DependencyProperty.Register("Ink", typeof(Brush), typeof(TerminalsWindow), new(null, (its, _) => ((TerminalsWindow)its).SendLook()));
    private static readonly DependencyProperty PaperProperty = DependencyProperty.Register("Paper", typeof(Brush), typeof(TerminalsWindow), new(null, (its, _) => ((TerminalsWindow)its).SendLook()));
    private static readonly DependencyProperty AccentProperty = DependencyProperty.Register("Accent", typeof(Brush), typeof(TerminalsWindow), new(null, (its, _) => ((TerminalsWindow)its).SendLook()));

    private readonly MainModel model;
    private readonly bool hasPage;
    private WebView2? site;
    private bool isClosed;
    private static TerminalsWindow? open;
    /// Before OmniGraft's folder goes, where WebView2 holds files. It asks when something runs in it, and false is a no.
    public static async Task<bool> CloseOpenAsync()
    {
        if (open is not { } its) return true;
        its.Close();
        if (!its.isClosed) return false;
        await its.Its.EndedAsync();
        return true;
    }

    private TerminalsModel Its => model.OwnTerminals;

    /// <param name="hasPage">False in tests on a desktop that WebView2 can't reach.</param>
    public TerminalsWindow(MainModel model, bool hasPage = true)
    {
        (this.model, this.hasPage) = (model, hasPage);
        InitializeComponent();
        Languages.Dress(this);
        TextSize.Follow(this, Strip, _ => Resized());
        (Width, Height) = (Math.Min(980, SystemParameters.WorkArea.Width), Math.Min(660, SystemParameters.WorkArea.Height));
        List.ItemsSource = Its.Tabs;
        Its.Asks = question => QuestionBox.Asks(this, question, image: MessageBoxImage.Question);
        Its.ReadClipboard = () => Tried(() => Clipboard.ContainsText() ? Clipboard.GetText() : null);
        Its.WriteClipboard = text => Tried(() => { Clipboard.SetText(text); return ""; });
        Its.OpenLink = async page => { if (await model.OpenPageAsync(page) is { Length: > 0 } problem) Its.Problem = problem; };
        Its.PropertyChanged += Changed;
        Its.MenuWanted += ShowMenu;
        Its.LeftPage += LeavePage;
        model.NamesChanged += WriteNames;
        SetResourceReference(InkProperty, "TextFillColorPrimaryBrush");
        SetResourceReference(PaperProperty, "SolidBackgroundFillColorBaseBrush");
        SetResourceReference(AccentProperty, "AccentFillColorDefaultBrush");
        Loaded += async (_, _) => { if (site is null) await ShowPageAsync(); };
        PreviewKeyDown += TabKey;
        Closing += MayClose;
        Closed += (_, _) => Leave();
        open = this;
        Fit();
    }

    /// Whether Windows has what draws them.
    public static bool CanShow()
    {
        try { return CoreWebView2Environment.GetAvailableBrowserVersionString() is { Length: > 0 }; }
        catch (Exception e) when (e is WebView2RuntimeNotFoundException or COMException or DllNotFoundException or IOException) { return false; }
    }
    internal static string Missing => $"{Phrase.Of("The terminals in OmniGraft need Microsoft’s WebView2, which is missing on this PC.")} {Phrase.Of("“Open terminal as this account” in the menu of an account works without it.")}";

    internal Task Started { get; private set; } = Task.CompletedTask;
    internal CoreWebView2? Page => site?.CoreWebView2;

    private Task ShowPageAsync() => Started = hasPage ? BeginAsync() : Task.CompletedTask;
    private async Task BeginAsync()
    {
        try
        {
            AgainButton.Visibility = Visibility.Collapsed;
            // It asks nobody on the internet for anything: what it shows lies on the disk.
            var options = new CoreWebView2EnvironmentOptions { AdditionalBrowserArguments = "--disable-background-networking --disable-component-update --disable-domain-reliability --no-pings", AreBrowserExtensionsEnabled = false };
            var environment = await CoreWebView2Environment.CreateAsync(null, Its.PageFolder, options);
            if (isClosed) return;
            // One that failed before.
            site?.Dispose();
            Site.Child = site = new WebView2 { AllowExternalDrop = false };
            System.Windows.Automation.AutomationProperties.SetName(site, Phrase.Of("Terminals"));
            await site.EnsureCoreWebView2Async(environment);
            if (isClosed) { site.Dispose(); return; }
            var its = site.CoreWebView2;
            var may = its.Settings;
            (may.AreHostObjectsAllowed, may.AreBrowserAcceleratorKeysEnabled, may.AreDevToolsEnabled, may.AreDefaultContextMenusEnabled, may.AreDefaultScriptDialogsEnabled) = (false, false, false, false, false);
            (may.IsStatusBarEnabled, may.IsZoomControlEnabled, may.IsPinchZoomEnabled, may.IsSwipeNavigationEnabled, may.IsBuiltInErrorPageEnabled) = (false, false, false, false, false);
            (may.IsPasswordAutosaveEnabled, may.IsGeneralAutofillEnabled, may.IsReputationCheckingRequired) = (false, false, false);
            its.SetVirtualHostNameToFolderMapping(Host, Path.Combine(AppContext.BaseDirectory, "TerminalPage"), CoreWebView2HostResourceAccessKind.Deny);
            // Nothing but this one page, whatever a program in a terminal comes up with.
            its.NavigationStarting += (_, e) => e.Cancel = e.Uri != Address;
            its.FrameNavigationStarting += (_, e) => e.Cancel = true;
            its.NewWindowRequested += (_, e) => e.Handled = true;
            its.DownloadStarting += (_, e) => e.Cancel = true;
            its.PermissionRequested += (_, e) => (e.State, e.Handled) = (CoreWebView2PermissionState.Deny, true);
            // Later, as WebView2 tells nothing more while it waits for an answer here, and a question of ours can wait long.
            its.WebMessageReceived += (_, e) => { if (e.Source == Address && e.WebMessageAsJson is var message) Dispatcher.BeginInvoke(() => { if (!isClosed) Its.Heard(message); }); };
            its.ProcessFailed += (_, e) => { if (e.ProcessFailedKind is CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited) Dispatcher.BeginInvoke(Lost); };
            Its.Send = message => { try { site?.CoreWebView2?.PostWebMessageAsJson(message); } catch (Exception e) when (e is COMException or InvalidOperationException) { } };
            SendLook();
            its.Navigate(Address);
        }
        catch (WebView2RuntimeNotFoundException) { Its.Problem = Missing; }
        // WebView2 can fail in many ways, and none of them may end OmniGraft.
        catch (Exception e) when (e is not OutOfMemoryException) { Its.Problem = Problem.Describe(e, Phrase.Of("The terminals couldn’t be shown.")); AgainButton.Visibility = Visibility.Visible; }
    }

    private void Lost()
    {
        if (isClosed) return;
        Its.Send = null;
        Its.PageLost();
        AgainButton.Visibility = Visibility.Visible;
        Its.Problem = Phrase.Of("The window that draws the terminals has stopped. What runs in them goes on.");
    }
    private async void ShowAgain(object sender, RoutedEventArgs e) { Its.Problem = ""; await ShowPageAsync(); }

    private static string? Tried(Func<string?> its)
    {
        // Another program can hold the clipboard.
        try { return its(); }
        catch (Exception e) when (e is ExternalException or OutOfMemoryException) { return null; }
    }

    // What the window shows.

    private void Changed(object? sender, PropertyChangedEventArgs e) => Fit();
    private bool isFitting;
    private void Fit()
    {
        isFitting = true;
        List.SelectedItem = Its.Active;
        isFitting = false;
        (SplitButton.IsChecked, SplitButton.IsEnabled) = (Its.IsSplit, Its.CanSplit);
        CommandsButton.IsEnabled = !Its.IsEmpty;
        List.Visibility = Its.IsEmpty ? Visibility.Collapsed : Visibility.Visible;
        EmptyPart.Visibility = Its.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
        // Hidden and not gone, or the page would have no size for the first terminal.
        Site.Visibility = Its.IsEmpty ? Visibility.Hidden : Visibility.Visible;
        ProblemText.Text = Its.Problem;
        ProblemPart.Visibility = Its.Problem.Length > 0 || AgainButton.Visibility == Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
        Title = $"{Its.Active?.Label ?? Phrase.Of("Terminals")} - OmniGraft";
    }

    private void WriteNames() { foreach (var tab in Its.Tabs) tab.NamesChanged(); if (!Covered.Is(this)) Its.Select(Its.Active!); }

    private void Resized()
    {
        EmptyText.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        List.MaxHeight = 130;
        (MinWidth, MinHeight) = (Math.Min(320 * TextSize.Scale, SystemParameters.WorkArea.Width), Math.Min(320 * TextSize.Scale, SystemParameters.WorkArea.Height));
        SendLook();
    }

    /// The colours of the app, as those of a page: on what lies behind them, since the theme's are see-through.
    private void SendLook()
    {
        // Without a theme those of Windows, as the page can draw nothing before it has colours.
        var (ink, paper, accent) = (GetValue(InkProperty) as SolidColorBrush ?? SystemColors.WindowTextBrush, GetValue(PaperProperty) as SolidColorBrush ?? SystemColors.WindowBrush, GetValue(AccentProperty) as SolidColorBrush ?? SystemColors.HighlightBrush);
        string On(Color its, double most = 1)
        {
            var a = its.A / 255.0 * most;
            byte Mix(byte front, byte back) => (byte)Math.Round(front * a + back * (1 - a));
            return $"#{Mix(its.R, paper.Color.R):x2}{Mix(its.G, paper.Color.G):x2}{Mix(its.B, paper.Color.B):x2}";
        }
        var isDark = AppColours.IsDark(ink.Color);
        string[] names = ["black", "red", "green", "yellow", "blue", "magenta", "cyan", "white", "brightBlack", "brightRed", "brightGreen", "brightYellow", "brightBlue", "brightMagenta", "brightCyan", "brightWhite"];
        string[] its = isDark
            ? ["#3b3b3b", "#f0736a", "#6cc46a", "#d9b44a", "#6ea8fe", "#c792ea", "#4ec9c0", "#d6d6d6", "#8a8a8a", "#ff8f87", "#8be08a", "#f2d06b", "#94c1ff", "#dcb0f7", "#7be3db", "#ffffff"]
            : ["#1f1f1f", "#b3261e", "#1c7a2e", "#7d5a00", "#0b57d0", "#8a3ab9", "#00707a", "#5c5c5c", "#6b6b6b", "#c4362d", "#22863a", "#8f6900", "#2a6fdb", "#9d4edd", "#00838f", "#2b2b2b"];
        var colours = names.Zip(its).ToDictionary(p => p.First, p => p.Second);
        foreach (var (name, value) in new[] { ("background", On(paper.Color)), ("foreground", On(ink.Color)), ("cursor", On(ink.Color)), ("cursorAccent", On(paper.Color)), ("selectionBackground", On(accent.Color, 0.35)), ("selectionInactiveBackground", On(accent.Color, 0.2)),
            ("scrollbarSliderBackground", On(ink.Color, 0.25)), ("scrollbarSliderHoverBackground", On(ink.Color, 0.4)), ("scrollbarSliderActiveBackground", On(ink.Color, 0.5)) }) colours[name] = value;
        if (site is not null) site.DefaultBackgroundColor = System.Drawing.Color.FromArgb(paper.Color.R, paper.Color.G, paper.Color.B);
        Its.Look = new("'Cascadia Mono', Consolas, monospace", Math.Round(13 * TextSize.Scale, 1), $"'{FontFamily.Source.Split(',')[0].Split('#')[^1].Trim().Replace("'", "")}', 'Segoe UI', sans-serif", Math.Round(12 * TextSize.Scale, 1), colours,
            On(ink.Color, 0.75), On(ink.Color, 0.15), On(accent.Color), SystemParameters.HighContrast ? 7 : 4.5, SystemParameters.ClientAreaAnimation, HasReader(), Environment.OSVersion.Version.Build);
    }

    /// A screen reader gets the text in a form of its own, which costs time and so isn't there for everybody.
    private static bool HasReader() { const uint screenReader = 0x46; return SystemParametersInfo(screenReader, 0, out var isOn, 0) && isOn; }
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] private static extern bool SystemParametersInfo(uint what, uint more, out bool its, uint how);

    // What the person does.

    private void Chosen(object sender, SelectionChangedEventArgs e) { if (!isFitting && List.SelectedItem is TerminalTab tab) Its.Select(tab); }
    /// Who clicks on one wants to type there.
    private void Clicked(object sender, MouseButtonEventArgs e)
    {
        for (var at = e.OriginalSource as DependencyObject; at is Visual && at != List; at = VisualTreeHelper.GetParent(at))
        {
            if (at is Button) return;
            if (at is ListBoxItem) { Dispatcher.BeginInvoke(TakeKeyboard); return; }
        }
    }
    private async void CloseOne(object sender, RoutedEventArgs e) => await CloseAsync((TerminalTab)((FrameworkElement)sender).DataContext);
    private async void ListKey(object sender, KeyEventArgs e)
    {
        if (List.SelectedItem is not TerminalTab tab) return;
        if (e.Key == Key.Delete) { e.Handled = true; await CloseAsync(tab); List.Focus(); }
        else if (e.Key is Key.Enter or Key.F6) { e.Handled = true; TakeKeyboard(); }
    }
    internal Task<bool> CloseAsync(TerminalTab tab) => Its.CloseAsync(tab);

    private void TabKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Tab || Covered.Is(this) || (Keyboard.Modifiers & ~ModifierKeys.Shift) != ModifierKeys.Control || site?.IsKeyboardFocusWithin == true) return;
        e.Handled = true;
        Its.SelectNext(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1);
    }

    private void TakeKeyboard() { if (Its.IsEmpty) return; site?.Focus(); Its.TakeKeyboard(); }
    private void LeavePage()
    {
        if (List.ItemContainerGenerator.ContainerFromItem(Its.Active) is ListBoxItem line) line.Focus(); else NewButton.Focus();
    }

    private void SwitchSplit(object sender, RoutedEventArgs e) { Its.SwitchSplit(); TakeKeyboard(); }

    private static MenuItem Line(string text, Action act, string about = "")
    {
        // A name can have an underscore in it.
        var line = new MenuItem { Header = new TextBlock { Text = text }, InputGestureText = about };
        System.Windows.Automation.AutomationProperties.SetName(line, text);
        line.Click += (_, _) => act();
        return line;
    }

    private static void Open(ContextMenu menu, UIElement at) => (menu.PlacementTarget, menu.Placement, menu.IsOpen) = (at, PlacementMode.Bottom, true);

    private void ShowNew(object sender, RoutedEventArgs e) => Open(NewMenu(), NewButton);
    internal ContextMenu NewMenu()
    {
        var menu = new ContextMenu();
        menu.Items.Add(Line("PowerShell", () => _ = OpenAsync(null)));
        var rows = model.AllRows.Where(r => r.OpensApart).ToList();
        if (rows.Count > 0) menu.Items.Add(new Separator());
        foreach (var row in rows) menu.Items.Add(Line(HiddenNames.WithApp(row.Account), () => _ = OpenAsync(row)));
        return menu;
    }

    internal async Task OpenAsync(AccountRow? row)
    {
        if (await Its.OpenAsync(row?.Account) is { } problem) Its.Problem = problem; else TakeKeyboard();
    }

    private async void ShowCommands(object sender, RoutedEventArgs e) { if (await CommandsMenuAsync() is { } menu) Open(menu, CommandsButton); }
    internal async Task<ContextMenu?> CommandsMenuAsync()
    {
        IReadOnlyList<SavedCommand> all;
        try { all = await Its.CommandsAsync(); }
        catch (Exception e) when (e is not OutOfMemoryException) { Its.Problem = Problem.Describe(e, Phrase.Of("The saved commands couldn’t be read.")); return null; }
        var menu = new ContextMenu();
        foreach (var its in all) menu.Items.Add(Line(ChatModel.OneLine(its.Name.Length > 0 ? its.Name : its.Text, 60), () => Its.Type(its), its.Name.Length > 0 ? ChatModel.OneLine(its.Text, 40) : ""));
        if (all.Count > 0) menu.Items.Add(new Separator());
        menu.Items.Add(Line(Phrase.Of("Edit saved commands…"), () => { new SavedCommandsDialog(this, Its).ShowDialog(); TakeKeyboard(); }));
        return menu;
    }

    private void ShowMenu(bool hasChosen)
    {
        var menu = new ContextMenu { Placement = PlacementMode.MousePoint, PlacementTarget = this };
        var (copy, paste) = (Line(Phrase.Of("Copy"), Its.Copy, "Ctrl+Shift+C"), Line(Phrase.Of("Paste"), Its.Paste, "Ctrl+V"));
        (copy.IsEnabled, paste.IsEnabled) = (hasChosen, Its.Active?.IsRunning == true);
        foreach (var line in new[] { copy, paste, Line(Phrase.Of("Select all"), Its.SelectAll) }) menu.Items.Add(line);
        menu.Closed += (_, _) => TakeKeyboard();
        menu.IsOpen = true;
    }

    private void MayClose(object? sender, CancelEventArgs e)
    {
        if (e.Cancel) return;
        // Names were hidden, and nobody closed it. It is covered instead, and what runs goes on.
        if (Covered.IsHiding(this)) { e.Cancel = !Its.IsEmpty; return; }
        e.Cancel = !Its.MayCloseAll();
    }

    private void Leave()
    {
        isClosed = true;
        if (open == this) open = null;
        Its.PropertyChanged -= Changed;
        Its.MenuWanted -= ShowMenu;
        Its.LeftPage -= LeavePage;
        model.NamesChanged -= WriteNames;
        Its.Send = null;
        Its.PageLost();
        Its.Asks = _ => false;
        _ = Its.CloseAllAsync();
        Its.Problem = "";
        site?.Dispose();
    }

    /// For a picture, which has nothing of what another program drew.
    internal async Task HoldStillAsync()
    {
        await Started;
        if (site?.CoreWebView2 is not { } its) return;
        using var made = new MemoryStream();
        await its.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, made);
        made.Position = 0;
        Site.Child = new Image { Source = System.Windows.Media.Imaging.BitmapFrame.Create(made, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad), Stretch = Stretch.Fill };
        site.Dispose();
        site = null;
    }
}
