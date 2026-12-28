using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A folder with a Claude sign-in that isn't in the list yet.</summary>
internal sealed class SignInLine(string folder) : Observable
{
    private string answer = "";
    private bool canAdd = true;

    public string Folder => folder;
    public string ShowSpoken => Phrase.Of($"Show limits of {folder}");
    public bool CanAdd { get => canAdd; set => Set(ref canAdd, value); }
    /// What came of the button, beside it.
    public string Answer { get => answer; set => Set(ref answer, value); }
}

/// <summary>Adds folders of other tools to the list, only to show the limits of the Claude sign-ins in them.
/// Nothing is searched before the person opens this.</summary>
internal partial class SignInsDialog : Window
{
    private readonly MainModel model;
    private bool busy;

    /// Replaced by tests, which can't answer a dialog.
    internal Func<string?> Choose { get; set; }

    public SignInsDialog(MainModel model)
    {
        this.model = model;
        InitializeComponent();
        Languages.Dress(this);
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(540 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        Choose = () =>
        {
            // Such folders are often hidden in Explorer.
            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Phrase.Of("Choose a folder with a Claude sign-in"), ShowHiddenItems = true };
            return dialog.ShowDialog(this) == true ? dialog.FolderName : null;
        };
        // What goes wrong would be said to nobody.
        Closing += (_, e) => e.Cancel |= Covered.IsHiding(this) && busy;
        Loaded += async (_, _) => { ChooseButton.Focus(); await FindAsync(); };
    }

    private async Task FindAsync()
    {
        try
        {
            var found = await model.FindSignInsAsync();
            List.ItemsSource = found.Select(f => new SignInLine(f)).ToList();
            Found.Text = found.Count == 0 ? Phrase.Of("No other Claude sign-ins were found in your user folder.") : Phrase.Of("Found in your user folder:");
        }
        catch (Exception e) { Found.Text = Problem.Describe(e, Phrase.Of("Your user folder couldn’t be searched.")); }
        MainWindow.Announce(Found);
    }

    private async void ChooseFolder(object sender, RoutedEventArgs e)
    {
        if (busy || Choose() is not { } folder) return;
        await AddAsync(folder, text =>
        {
            Status.Text = text;
            Status.BringIntoView();
            MainWindow.Announce(Status);
        });
    }

    private async void ShowLimits(object sender, RoutedEventArgs e)
    {
        var line = (SignInLine)((FrameworkElement)sender).DataContext;
        if (busy) return;
        // Its button goes, and the keyboard would be left nowhere.
        if (await AddAsync(line.Folder, text => line.Answer = text)) ChooseButton.Focus();
    }

    private async Task<bool> AddAsync(string folder, Action<string> say)
    {
        busy = true;
        say(Phrase.Of("Adding…"));
        var (added, problem) = await model.WatchAsync(folder);
        busy = false;
        // A folder that was chosen can be one of those found.
        if (added is not null && (List.ItemsSource as IEnumerable<SignInLine>)?.FirstOrDefault(l => Files.Same(l.Folder, added.DataDir!)) is { } line) line.CanAdd = false;
        say(added is null ? problem : Phrase.Of($"Added as “{HiddenNames.Name(added)}”. Its limits show in the list of accounts."));
        return added is not null;
    }

    private void AnswerChanged(object? sender, DataTransferEventArgs e)
    {
        // It has to be on screen before it can be read out.
        if (sender is TextBlock { Text.Length: > 0 } text) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { text.BringIntoView(); MainWindow.Announce(text); });
    }
}
