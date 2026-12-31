using System.Windows;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>An account that could show the same conversations. One that does already can only go its own way in its own dialog.</summary>
internal sealed class ShareLine(AccountRow row, bool shares) : Observable
{
    private bool chosen = shares;
    public AccountRow Row => row;
    public bool CanChoose { get; } = !shares;
    public string Text => CanChoose ? row.FullName : Phrase.Of($"{row.FullName} (shares already)");
    public string Spoken => Text;
    public bool Chosen { get => chosen; set => Set(ref chosen, value); }
    public void NamesChanged() => Changed("");
}

/// <summary>Which accounts show the same conversations as this one. It stays open while files are being copied, as it then says what came of it.</summary>
internal partial class ShareDialog : Window
{
    private readonly MainModel model;
    private readonly AccountRow row;
    private IReadOnlyList<ShareLine> lines = [];
    private readonly CancellationTokenSource closed = new();
    private bool busy;

    public ShareDialog(Window? owner, MainModel model, AccountRow row)
    {
        (this.model, this.row) = (model, row);
        InitializeComponent();
        Languages.Dress(this);
        Owner = owner;
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(540 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        SizeChanged += (_, _) => OnScreen.Keep(this);
        Fill();
        model.NamesChanged += NamesChanged;
        Closed += (_, _) => { model.NamesChanged -= NamesChanged; closed.Cancel(); };
    }

    private void Fill()
    {
        var others = model.SharesWith(row);
        lines = [.. model.CanShareWith(row).Select(r => new ShareLine(r, others.Contains(r.Account)))];
        List.ItemsSource = lines;
        EndPart.Visibility = others.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        NamesChanged();
        Refresh();
    }

    private void NamesChanged()
    {
        Title = Phrase.Of($"Share conversations of {row.FullName}");
        Intro.Text = Phrase.Of($"The chosen accounts show the same conversations of this PC as {row.FullName}. Each keeps files of its own, which OmniGraft brings in step while nobody uses them.");
        foreach (var line in lines) line.NamesChanged();
    }

    private void ChoiceChanged(object sender, RoutedEventArgs e) => Refresh();

    private bool HasNew => lines.Any(l => l.CanChoose && l.Chosen);

    private void Refresh()
    {
        if (Note is null) return;
        var shares = lines.Any(l => !l.CanChoose);
        ShareText.Text = HasNew || !shares ? Phrase.Of("_Share") : Phrase.Of("_Bring in step now");
        System.Windows.Automation.AutomationProperties.SetName(ShareButton, ShareText.Text.Replace("_", ""));
        ShareButton.IsEnabled = !busy && (HasNew || shares);
        List.IsEnabled = EndPart.IsEnabled = !busy;
        Note.Text = lines.Count == 0 ? Phrase.Of($"There is no other account of {Providers.Label(row.Provider)} to share with. Add one first.")
            : Phrase.Of("Whoever goes on with a conversation sends its text to the account they use then. One that two accounts went on with differently becomes two conversations.");
    }

    private async void ShareClick(object sender, RoutedEventArgs e) => await ShareAsync();
    internal Task ShareAsync() => DoAsync(Phrase.Of("Copying conversations. This can take a while the first time…"), () => HasNew ? model.ShareAsync(row, [.. lines.Where(l => l.CanChoose && l.Chosen).Select(l => l.Row)], closed.Token) : model.BringSharedAsync(row, closed.Token));

    private async void EndClick(object sender, RoutedEventArgs e) => await EndAsync();
    internal Task EndAsync() => DoAsync(Phrase.Of("Stopping…"), () => model.StopSharingAsync(row, KeepBox.IsChecked == true, closed.Token));

    private async Task DoAsync(string meanwhile, Func<Task<string>> act)
    {
        if (busy) return;
        busy = true;
        Say(meanwhile);
        Refresh();
        var answer = await act();
        busy = false;
        Fill();
        Say(answer);
        // It was off meanwhile, which takes the keyboard away from it.
        ShareButton.Focus();
    }

    private void Say(string text) { Status.Text = text; MainWindow.Announce(Status); }
}
