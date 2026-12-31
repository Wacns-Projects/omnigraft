using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Shows what an account has on claude.ai or chatgpt.com, on the site's own pages, with a sign-in only for this account. OmniGraft doesn't look into the page:
/// it runs nothing in it, reads nothing from it and only knows its address.</summary>
internal partial class OnlineWindow : Window
{
    private static readonly List<OnlineWindow> open = [];
    private readonly MainModel model;
    private readonly AccountRow row;
    private readonly Action<string?> outside;
    private WebView2? site;
    private string page;

    /// One for each account, as its folder can be used only once.
    public static void Show(Window owner, MainModel model, AccountRow row, Action<string?> outside)
    {
        var its = open.Find(w => AppUpdate.IsSame(w.row.Account, row.Account));
        if (its is null) (its = new(model, row, outside) { Owner = owner }).Show();
        if (its.WindowState == WindowState.Minimized) its.WindowState = WindowState.Normal;
        its.Activate();
    }

    /// Before the account's folder goes, or all of them. Without an account, every one.
    public static void CloseOf(Account? account)
    {
        foreach (var its in open.Where(w => account is null || AppUpdate.IsSame(w.row.Account, account)).ToList()) its.Close();
    }

    public OnlineWindow(MainModel model, AccountRow row, Action<string?> outside, string? first = null)
    {
        var page = first ?? (row.Provider == Provider.Claude ? "artifacts" : OwnBrowser.Pages(row.Provider)[0].Key);
        (this.model, this.row, this.outside, this.page) = (model, row, outside, page);
        InitializeComponent();
        Languages.Dress(this);
        var name = OwnBrowser.Site(row.Provider).Name;
        Title = Phrase.Of($"{row.Name} on {name}");
        Place.Text = name;
        foreach (var (key, _) in OwnBrowser.Pages(row.Provider))
        {
            var button = new ToggleButton { Content = NameOf(key), Tag = key, Margin = new(0, 0, 4, 4) };
            button.Click += (_, _) => Go(key);
            Pages.Children.Add(button);
        }
        Mark(page);
        // The usual account has no browser of its own.
        OutButton.Visibility = row.IsExtra ? Visibility.Visible : Visibility.Collapsed;
        TextSize.Follow(this, Strip, _ => { if (site is not null) site.ZoomFactor = TextSize.Scale; });
        (MinWidth, MinHeight) = (360, 360);
        Width = Math.Min(1100, SystemParameters.WorkArea.Width);
        Height = Math.Min(800, SystemParameters.WorkArea.Height);
        Loaded += async (_, _) => await StartAsync();
        Closed += (_, _) => { open.Remove(this); site?.Dispose(); };
        open.Add(this);
    }

    internal Task Started { get; private set; } = Task.CompletedTask;
    /// Raised with the address each time one has loaded, for trials.
    internal event Action<Uri, bool>? Came;

    private Task StartAsync() => Started = BeginAsync();
    private async Task BeginAsync()
    {
        try
        {
            if (model.IsOffline) throw new GraftException(InternetChoice.Said(model.Settings.Internet.Refusal!));
            var (folder, isNew) = await Task.Run(() => model.OnlineFolder(row.Account));
            var options = new CoreWebView2EnvironmentOptions { AdditionalBrowserArguments = OnlinePages.WayOut(model.Settings.Internet), AreBrowserExtensionsEnabled = false };
            var environment = await CoreWebView2Environment.CreateAsync(null, folder, options);
            // Closed meanwhile.
            if (!open.Contains(this)) return;
            if (isNew) Tell(Phrase.Of("Sign in here once. OmniGraft’s folder for this account then holds a live web sign-in, so whoever can use your Windows account can open these pages."));
            // One that failed before.
            site?.Dispose();
            Site.Child = site = new WebView2();
            await site.EnsureCoreWebView2Async(environment);
            var its = site.CoreWebView2;
            (its.Settings.AreHostObjectsAllowed, its.Settings.IsWebMessageEnabled, its.Settings.IsPasswordAutosaveEnabled, its.Settings.IsGeneralAutofillEnabled) = (false, false, false, false);
            site.ZoomFactor = TextSize.Scale;
            its.SourceChanged += (_, _) => ShowPlace();
            its.HistoryChanged += (_, _) => BackButton.IsEnabled = its.CanGoBack;
            its.NavigationCompleted += (_, e) =>
            {
                if (e.IsSuccess) Say("");
                else if (e.WebErrorStatus is not CoreWebView2WebErrorStatus.OperationCanceled && e.HttpStatusCode == 0) Say(Phrase.Of("The page couldn’t be loaded. Check your connection, then load it again."));
                if (Uri.TryCreate(its.Source, UriKind.Absolute, out var at)) Came?.Invoke(at, e.IsSuccess);
            };
            its.NewWindowRequested += (_, e) =>
            {
                if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var to) && (OnlinePages.StaysInside(to) || to.Scheme == "about")) return;
                e.Handled = true;
                // Never on the page's own account, and nothing but a web page.
                if (e.IsUserInitiated && to?.Scheme == Uri.UriSchemeHttps) News.OpenPage(to.AbsoluteUri);
            };
            its.ProcessFailed += (_, e) => { if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited) Say(Phrase.Of("The page has stopped. Close this window and open it again.")); };
            Go(page);
        }
        catch (WebView2RuntimeNotFoundException) { Say(Phrase.Of("This needs Microsoft’s WebView2, which is missing on this PC. Use “Open in browser” instead.")); }
        // WebView2 can fail in many ways, and none of them may end OmniGraft.
        catch (Exception e) when (e is not OutOfMemoryException) { Say(OmniGraft.App.Problem.Describe(e, Phrase.Of("The page couldn’t be opened."))); }
    }

    private void Go(string key)
    {
        page = key;
        Mark(key);
        site?.CoreWebView2?.Navigate(OwnBrowser.Pages(row.Provider).First(p => p.Key == key).Address);
    }

    private void Mark(string? key) { foreach (var button in Pages.Children.OfType<ToggleButton>()) button.IsChecked = (string)button.Tag == key; }

    /// The address says who made the page that asks for a sign-in.
    private void ShowPlace()
    {
        if (!Uri.TryCreate(site?.CoreWebView2?.Source, UriKind.Absolute, out var at)) return;
        Place.Text = at.Host;
        var here = OnlinePages.PageOf(row.Provider, at);
        if (here is not null) page = here;
        Mark(here);
        if (at.AbsolutePath.StartsWith("/login", StringComparison.Ordinal)) Tell(Phrase.Of("Sign in here once. Google often refuses its sign-in in a window like this. Going on with your email address works."));
        else if (here is not null) Hint.Visibility = Visibility.Collapsed;
    }

    private void Tell(string text) => (Hint.Text, Hint.Visibility) = (text, Visibility.Visible);

    private void Say(string problem)
    {
        (Problem.Text, Problem.Visibility) = (problem, problem.Length > 0 ? Visibility.Visible : Visibility.Collapsed);
        if (problem.Length > 0) MainWindow.Announce(Problem);
    }

    private void GoBack(object sender, RoutedEventArgs e) { if (site?.CoreWebView2 is { CanGoBack: true } its) its.GoBack(); }
    private async void Reload(object sender, RoutedEventArgs e) { if (site?.CoreWebView2 is { } its) its.Reload(); else if (Started.IsCompleted) await StartAsync(); }
    private void OpenOutside(object sender, RoutedEventArgs e) => outside(page);

    private static string NameOf(string key) => key switch
    {
        "chats" => Phrase.Of("Chats"), "projects" => Phrase.Of("Projects"), "artifacts" => Phrase.Of("Artifacts"), _ => Phrase.Of("Usage and limits"),
    };
}
