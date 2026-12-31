using System.Windows;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>One group of choices with its box.</summary>
internal sealed class SyncGroupLine(SyncGroup its, bool chosen)
{
    public SyncGroup Its => its;
    public bool Chosen { get; set; } = chosen;
}

/// <summary>Chooses the folder and what goes along, and shows what would change on this PC and what it would put there, before anything does.</summary>
internal partial class SyncDialog : Window
{
    private readonly SyncModel model;
    private readonly IReadOnlyList<SyncGroupLine> lines;
    private int reading;
    private IReadOnlyList<string> blocked = [];

    internal Func<string?> AskForFolder { get; set; }
    public string Folder { get; private set; } = "";
    public IReadOnlyList<string> Groups => [.. lines.Where(l => l.Chosen).Select(l => l.Its.Key)];
    /// The PCs whose files can't be read, when the person goes on all the same.
    public IReadOnlyList<string> Without => GoesWithout.IsChecked == true ? blocked : [];
    /// The last look into the folder, for tests and pictures.
    internal Task Read { get; private set; } = Task.CompletedTask;

    public SyncDialog(SyncModel model)
    {
        this.model = model;
        InitializeComponent();
        Languages.Dress(this);
        AskForFolder = () => new Microsoft.Win32.OpenFolderDialog { Title = Phrase.Of("Choose the folder that your PCs share") } is var dialog && dialog.ShowDialog(this) == true ? dialog.FolderName : null;
        GroupList.ItemsSource = lines = [.. SyncGroups.All.Select(g => new SyncGroupLine(g, model.Groups.Count == 0 ? g.IsUsual : model.Groups.Contains(g.Key)))];
        if (model.IsOn) Accept.Content = Phrase.Of("Save");
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        OpenDialogs.Fit(this, 500);
        MaxHeight = SystemParameters.WorkArea.Height;
        Loaded += (_, _) => FolderButton.Focus();
        SizeChanged += (_, _) => OnScreen.Keep(this);
        if (model.Folder.Length > 0) Take(model.Folder);
    }

    private void ChooseFolder(object sender, RoutedEventArgs e) { if (AskForFolder() is { } folder) Take(folder); }
    private void ChooseService(object sender, RoutedEventArgs e)
    {
        var dialog = new StorageServiceDialog(model) { Owner = this };
        dialog.ShowDialog();
        if (dialog.Folder.Length > 0) Take(dialog.Folder);
    }
    internal void Take(string folder)
    {
        (Folder, FolderText.Text) = (folder, Phrase.Apart(model.Named(folder)));
        Forget();
        Read = LookAsync();
    }
    private void Forget() => (blocked, GoesWithout.IsChecked, GoesWithout.Visibility) = ([], false, Visibility.Collapsed);
    private void WithoutClick(object sender, RoutedEventArgs e) => Read = LookAsync();
    private void GroupTicked(object sender, RoutedEventArgs e) { if (IsLoaded) Read = LookAsync(); }

    private async Task LookAsync()
    {
        var mine = ++reading;
        (Accept.IsEnabled, PreviewPart.Visibility) = (false, Visibility.Collapsed);
        if (Folder.Length == 0) return;
        if (Groups.Count == 0) { Say(Phrase.Of("Tick at least one group.")); return; }
        Status.Text = Phrase.Of("Looking at the folder…");
        var look = await model.LookAtAsync(Folder, Groups, Without);
        // Something else was chosen meanwhile.
        if (mine != reading) return;
        // Agreed to for these files only.
        if (look.Blocked.Count > 0) (blocked, GoesWithout.IsChecked, GoesWithout.Visibility) = (look.Blocked, false, Visibility.Visible);
        else if (look.Problem.Length > 0 || Without.Count == 0) Forget();
        if (look.Problem.Length > 0) { Say(look.Problem); return; }
        ChangesList.ItemsSource = look.Changes;
        var before = model.Named(model.Folder);
        var moves = model.Folder.Length == 0 || Files.Same(model.Folder, Folder) ? "" : model.IsOn ? Phrase.Of($"This PC’s file in {before} stays there. To remove it, cancel and turn this off first.")
            : Phrase.Of($"This PC’s file in {before} stays there. To remove it, cancel and choose Remove first.");
        FewerNote.Text = look.Fewer.Count == 0 ? "" : SyncModel.Joined(Phrase.Of($"You will be told less on this PC: {string.Join(Phrase.Comma, look.Fewer)}."), Groups.Contains("quiet") ? Phrase.Of("Muted apps and quiet hours hold back warnings about agents too.") : "");
        var count = look.Changes.Count;
        ChangesNote.Text = count == 0 ? Phrase.Of("Nothing changes on this PC.")
            : Phrase.Count(count, $"1 choice changes on this PC. You can put it back afterwards:", $"{Numbers.Count(count):count} choices change on this PC. You can put them back afterwards:");
        SentNote.Text = SyncModel.Joined(look.Sent.Count == 0 ? Phrase.Of("This PC has nothing of its own to add yet.") : Phrase.Of($"This PC’s file gets what differs from the original settings: {string.Join(Phrase.Comma, look.Sent)}."), moves);
        PreviewPart.Visibility = Visibility.Visible;
        Accept.IsEnabled = true;
        // At the top, as the list can be below the end of the window.
        Say(SyncModel.Joined(look.Others == 0 ? Phrase.Of("No other PC has a file there yet.") : SyncModel.Others(look.Others),
            count == 0 ? Phrase.Of("Nothing changes on this PC.") : Phrase.Count(count, $"1 choice changes on this PC, listed below.", $"{Numbers.Count(count):count} choices change on this PC, listed below."),
            look.Fewer.Count > 0 ? Phrase.Of("You will be told less on this PC.") : "", look.Note));
    }

    private void Say(string text)
    {
        Status.Text = text;
        MainWindow.Announce(Status);
    }

    private void AcceptClick(object sender, RoutedEventArgs e) => DialogResult = true;
}
