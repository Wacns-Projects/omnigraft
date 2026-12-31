using System.Windows;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Adds an account in a folder that the person made themselves. Says what is in it before anything is added.</summary>
internal partial class FolderDialog : Window
{
    private readonly MainModel model;
    private readonly Provider app;
    private readonly string begun;
    private PersonsFolder? its;
    private bool busy;

    /// Replaced by tests, which can't answer a dialog.
    internal Func<string?> Choose { get; set; }

    /// <param name="name">What was typed so far.</param>
    public FolderDialog(MainModel model, Provider app, string name = "")
    {
        (this.model, this.app, begun) = (model, app, name);
        InitializeComponent();
        Languages.Dress(this);
        var (label, variable) = (Providers.Label(app), AppParts.HomeVariable(app)!);
        Title = Phrase.Of($"Use a folder you have for {label}");
        Intro.Text = Phrase.Of($"If you made a data folder for a second {label} account yourself, with the variable {variable}, OmniGraft can use it as an account.")
            + (AppParts.HasDesktop(app) ? " " + Phrase.Of($"The window of {label} gets a folder of its own, where you sign in once more.") : "");
        NameBox.Text = name;
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        OpenDialogs.Fit(this, 460);
        MaxHeight = SystemParameters.WorkArea.Height;
        Choose = () =>
        {
            // Such folders often begin with a dot or are hidden.
            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Phrase.Of($"Choose the data folder of {label}"), ShowHiddenItems = true };
            return dialog.ShowDialog(this) == true ? dialog.FolderName : null;
        };
        // What was typed stays under a cover, and what goes wrong would be said to nobody.
        Closing += (_, e) => e.Cancel |= Covered.IsHiding(this) && (busy || NameBox.Text != begun);
        Loaded += (_, _) => ChooseButton.Focus();
        SizeChanged += (_, _) => OnScreen.Keep(this);
    }

    /// For pictures.
    internal static FolderDialog Example(MainModel model, string name, string? folder)
    {
        var dialog = new FolderDialog(model, Provider.Kimi, name);
        // Only a window that is there has a size, which decides what comes into sight.
        if (folder is not null) dialog.Loaded += async (_, _) => await dialog.LookAsync(folder);
        return dialog;
    }

    private async void ChooseClick(object sender, RoutedEventArgs e)
    {
        if (!busy && Choose() is { } folder) await LookAsync(folder);
    }

    internal async Task LookAsync(string folder)
    {
        Busy(true);
        (its, Found.Visibility, Problem.Text, Status.Text) = (null, Visibility.Collapsed, "", Phrase.Of("Looking at the folder…"));
        (its, Status.Text) = await model.LookAtFolderAsync(app, folder);
        Busy(false);
        if (its is null)
        {
            MainWindow.Announce(Status);
            ChooseButton.Focus();
            return;
        }
        FolderText.Text = Phrase.Apart(its.Folder);
        Facts.Text = string.Join("\n", new[]
        {
            its.IsProfile ? Phrase.Of("A folder of the Claude app’s window. Claude Code gets one of its own.") : its.Conversations == 0 ? Phrase.Of("No conversations yet") : Phrase.Count(its.Conversations, $"1 conversation", $"{Numbers.Count(its.Conversations):count} conversations"),
            its.HasSettings ? Phrase.Of("Its settings") : "",
            its.IsProfile ? "" : its.HasSignIn ? Phrase.Of("A sign-in, which wasn’t opened for this") : Phrase.Of("No sign-in yet. Afterwards, choose “Sign in” in the menu of the account."),
        }.Where(t => t.Length > 0));
        Found.Visibility = Visibility.Visible;
        await Dispatcher.InvokeAsync(() =>
        {
            if (!IsVisible) return;
            MainWindow.Announce(Facts);
            // With large text the box would push what was found out of sight before anybody has read it.
            if (Scroller.ScrollableHeight > 0) { ChooseButton.Focus(); Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset + Found.TranslatePoint(new(), Scroller).Y); return; }
            NameBox.Focus();
            NameBox.SelectAll();
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void Busy(bool on) => (busy, ChooseButton.IsEnabled, Accept.IsEnabled) = (on, !on, !on && its is not null);

    private async void AcceptClick(object sender, RoutedEventArgs e)
    {
        if (busy || its is not { } chosen) return;
        Busy(true);
        var problem = await model.UseFolderAsync(chosen, NameBox.Text);
        Busy(false);
        if (problem is null) { Close(); return; }
        Problem.Text = problem;
        Problem.BringIntoView();
        MainWindow.Announce(Problem);
        NameBox.Focus();
        NameBox.SelectAll();
    }
}
