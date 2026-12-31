using System.IO;
using System.Windows;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

internal sealed record FolderLine(string Folder, string? Problem, string? TiedTo = null)
{
    public string Name => Path.GetFileName(Path.TrimEndingDirectorySeparator(Folder)) is { Length: > 0 } name ? name : Folder;
    public string Under => Problem ?? (TiedTo is null ? Phrase.Apart(Folder) : Phrase.Of($"{Folder}, tied to “{TiedTo}”"));
    public string Spoken => Phrase.Of($"Open a terminal in {Folder}") + (Problem is null ? "" : ". " + Problem) + (TiedTo is null ? "" : ". " + Phrase.Of($"It is tied to “{TiedTo}”"));
}

/// <summary>Opens a terminal as an account in a folder for this time.</summary>
internal partial class TerminalFolderDialog : Window
{
    private readonly MainModel model;
    private readonly AccountRow row;
    private readonly bool forRemote;
    private bool isBusy;

    public TerminalFolderDialog(Window? owner, MainModel model, AccountRow row, bool forRemote = false)
    {
        (this.model, this.row, this.forRemote) = (model, row, forRemote);
        InitializeComponent();
        Languages.Dress(this);
        Owner = owner;
        Title = forRemote ? Phrase.Of($"Remote control of {row.FullName}") : Phrase.Of($"Open a terminal as {row.FullName}");
        if (forRemote)
        {
            About.Visibility = Visibility.Visible;
            Usual.Visibility = Visibility.Collapsed;
            About.Text = row.Provider == Provider.Antigravity
                ? Phrase.Of("You go on with your work on this PC from a phone or a browser, through Google. Whoever is signed in there with this account can then have it change files in the folder you choose. It goes on in the background until you type “agy remote-control stop” in a terminal of this account.")
                : Phrase.Of("You go on with your work on this PC from the Claude app on your phone or from claude.ai, through Anthropic. Whoever is signed in there with this account can then have it change files in the folder you choose. It ends when you close the terminal.");
        }
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(440 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        SizeChanged += (_, _) => OnScreen.Keep(this);
        // What goes wrong would be said to nobody.
        Closing += (_, e) => e.Cancel |= Covered.IsHiding(this) && isBusy;
        Loaded += async (_, _) => { BrowseButton.Focus(); await ShowAsync(); };
    }

    private async Task ShowAsync()
    {
        try
        {
            var (last, usual) = await model.TerminalFoldersAsync(row);
            // Whoever opens it here has named the account, so another one that the folder is tied to is only told.
            IReadOnlyList<(string Folder, string? Problem)> own = [];
            IReadOnlyDictionary<string, string> others = new Dictionary<string, string>();
            try { (own, others) = await model.TiedFoldersAsync(row, [.. last.Select(l => l.Folder)]); }
            // The last folders can still be used without that.
            catch (Exception e) { Fail(Problem.Describe(e, Phrase.Of("The project folders couldn’t be read."))); }
            TiedList.ItemsSource = own.Select(l => new FolderLine(l.Folder, l.Problem)).ToList();
            Tied.Visibility = own.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            // Once is enough.
            last = [.. last.Where(l => !own.Any(o => Files.Same(o.Folder, l.Folder)))];
            List.ItemsSource = last.Select(l => new FolderLine(l.Folder, l.Problem, others.GetValueOrDefault(l.Folder) is { } whose ? HiddenNames.Name(row.Provider, whose, null) : null)).ToList();
            Heading.Visibility = last.Count > 0 || own.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            ListCard.Visibility = ForgetButton.Visibility = last.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            None.Visibility = last.Count > 0 || own.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
            Usual.Text = usual.Length > 0 ? Phrase.Of($"“Open terminal as this account” always uses {usual}. You can change that under Terminal options.")
                : Phrase.Of("“Open terminal as this account” always uses your own user folder. You can change that under Terminal options.");
        }
        catch (Exception e) { Fail(Problem.Describe(e, Phrase.Of("The last folders couldn’t be read."))); }
    }

    private async void OpenLast(object sender, RoutedEventArgs e) => await OpenAsync(((FolderLine)((FrameworkElement)sender).DataContext).Folder);

    private async void Browse(object sender, RoutedEventArgs e)
    {
        if (isBusy) return;
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Phrase.Of("Choose the folder in which the terminal starts") };
        // Its window must not close under it when names are hidden.
        isBusy = true;
        bool isChosen;
        try { isChosen = dialog.ShowDialog(this) == true; }
        finally { isBusy = false; }
        if (isChosen) await OpenAsync(dialog.FolderName);
    }

    internal async Task OpenAsync(string folder)
    {
        if (isBusy) return;
        isBusy = true;
        try
        {
            if (await model.OpenTerminalAsync(row, folder, forRemote) is { } problem) Fail(problem);
            else Close();
        }
        finally { isBusy = false; }
    }

    private async void Forget(object sender, RoutedEventArgs e)
    {
        if (await model.ForgetTerminalFoldersAsync() is { } problem) { Fail(problem); return; }
        ProblemText.Visibility = Visibility.Collapsed;
        await ShowAsync();
        // The button is gone.
        BrowseButton.Focus();
    }

    private void Fail(string problem)
    {
        (ProblemText.Text, ProblemText.Visibility) = (problem, Visibility.Visible);
        UpdateLayout();
        MainWindow.Announce(ProblemText);
    }
}
