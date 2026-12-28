using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>An account in a file, and whether to import it.</summary>
internal sealed class OfferLine(AccountOffer offer, bool hidesEmail) : Observable
{
    private bool chosen = offer.Suggested;
    public AccountOffer Offer => offer;
    public string App => Providers.Label(offer.App);
    public bool CanChoose => offer.Kind != OfferKind.Known;
    public bool CanRename => offer.Kind == OfferKind.New;
    public bool Chosen { get => chosen; set => Set(ref chosen, value); }
    public string Name { get => offer.Name; set { offer.Name = value; Changed(); Changed(nameof(Spoken)); } }
    public string Spoken => $"{Phrase.Of($"Import {App} ({offer.Name})")}. {About}";
    public string NameSpoken => Phrase.Of($"Name of this {App} account");
    public string About => string.Join(". ", new[]
    {
        offer.Remark, offer.Kind == OfferKind.Known ? "" : offer.HasLogin ? Phrase.Of("Comes with its login") : Phrase.Of("Needs a sign-in"),
        offer.Email is { } email ? hidesEmail ? Phrase.Of("Its email address is hidden, as chosen in Settings") : Phrase.Of($"The file says it is {email}") : "", AccountRow.TextOf(offer.Tags), offer.Note ?? "",
    }.Where(t => t.Length > 0));
}

/// <summary>Adds accounts from a file, after showing what is in it.</summary>
internal partial class ImportAccountsDialog : Window
{
    internal static string OwnFiles => Phrase.Of($"Accounts from OmniGraft ({Kind()})") + "|" + Kind();
    private static string Kind() => "*" + AccountFile.Ending;
    private readonly MainModel model;
    private List<OfferLine> lines = [];
    private string file = "";
    private bool busy;

    /// Replaced by tests, which can't answer a dialog.
    internal Func<string?> Choose { get; set; }

    public ImportAccountsDialog(MainModel model)
    {
        this.model = model;
        InitializeComponent();
        Languages.Dress(this);
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(540 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        Choose = () =>
        {
            // Codex' folder is hidden in some places.
            var dialog = new Microsoft.Win32.OpenFileDialog { Title = Phrase.Of("Choose a file with accounts"), ShowHiddenItems = true, Filter = Phrase.Of($"Accounts ({Kind()}, *.json)") + $"|{Kind()};*.json|{Phrase.Of("All files")}|*.*" };
            return dialog.ShowDialog(this) == true ? dialog.FileName : null;
        };
        Loaded += (_, _) => ChooseButton.Focus();
    }

    private async void ChooseFile(object sender, RoutedEventArgs e)
    {
        if (busy || Choose() is not { } chosen) return;
        file = chosen;
        FileName.Text = HiddenNames.Folder(Path.GetFileName(file));
        PasswordField.Clear();
        PasswordPart.Visibility = Visibility.Collapsed;
        await LookAsync(null);
    }

    private async void OpenClick(object sender, RoutedEventArgs e) => await LookAsync(PasswordField.Password);

    private async void PasswordKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await LookAsync(PasswordField.Password);
    }

    internal async Task LookAsync(string? password)
    {
        if (busy) return;
        Fill([]);
        Work(true, Phrase.Of("Reading the file…"));
        var (offers, problem, needsPassword) = await model.LookAtAccountsAsync(file, password);
        if (needsPassword) PasswordPart.Visibility = Visibility.Visible;
        else if (offers.Count > 0)
        {
            PasswordPart.Visibility = Visibility.Collapsed;
            PasswordField.Clear();
        }
        Fill(offers);
        Work(false, needsPassword ? Phrase.Of("This file has a password. Type it, then choose Open.") : problem.Length > 0 ? problem
            : offers.All(o => o.Kind == OfferKind.Known) ? Phrase.Of("Everything in this file is here already.")
            : Phrase.Count(offers.Count, $"1 account in this file. Choose which to import.", $"{Numbers.Count(offers.Count):count} accounts in this file. Choose which to import."));
        if (PasswordPart.IsVisible || needsPassword) { PasswordField.Focus(); PasswordField.SelectAll(); }
    }


    private void Fill(IReadOnlyList<AccountOffer> offers)
    {
        List.ItemsSource = lines = offers.Select(o => new OfferLine(o, model.HidesEmails)).ToList();
        OnlyHere.IsChecked = false;
        Refresh();
    }

    private void ChoiceChanged(object sender, RoutedEventArgs e) => Refresh();

    private void Refresh()
    {
        var chosen = lines.Where(l => l.Chosen && l.CanChoose).ToList();
        ImportButton.Visibility = lines.Any(l => l.CanChoose) ? Visibility.Visible : Visibility.Collapsed;
        ImportButton.Content = Phrase.Count(chosen.Count, $"Import 1 account", $"Import {Numbers.Count(chosen.Count):count} accounts");
        ImportButton.IsEnabled = !busy && chosen.Count > 0;
        ChooseButton.IsEnabled = OpenButton.IsEnabled = List.IsEnabled = !busy;
        LoginPart.Visibility = chosen.Any(l => l.Offer.HasLogin) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Work(bool isBusy, string text)
    {
        busy = isBusy;
        Refresh();
        // What had the keyboard was off meanwhile.
        if (!isBusy && Keyboard.FocusedElement is null or Window) (ImportButton is { IsVisible: true, IsEnabled: true } ? ImportButton : ChooseButton).Focus();
        Status.Text = text;
        MainWindow.Announce(Status);
    }

    private async void ImportClick(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        foreach (var line in lines.Where(l => l.Chosen && l.CanRename))
        {
            if (line.Name != line.Name.Trim()) line.Name = line.Name.Trim();
            if (AccountFile.IsName(line.Name)) continue;
            Work(false, Phrase.Of($"“{line.Name}” can’t be the name of an account. Use 1 to 40 letters, digits, “-” or “_”, without spaces, not starting with “-”."));
            if (List.ItemContainerGenerator.ContainerFromItem(line) is ContentPresenter row && row.ContentTemplate.FindName("NameBox", row) is TextBox box) { box.Focus(); box.SelectAll(); }
            return;
        }
        var chosen = lines.Where(l => l.Chosen && l.CanChoose).Select(l => l.Offer).ToList();
        var left = lines.Where(l => !l.Chosen && l.CanChoose && l.Offer.HasLogin).Select(l => l.Name).ToList();
        Work(true, Phrase.Of("Importing…"));
        var (done, answer) = await model.ImportAccountsAsync(chosen, OnlyHere.IsChecked == true, left);
        // Nothing is left to do under the cover, so what came of it is said in the main window. When it failed, all is still there to try again.
        if (done && Covered.Is(this))
        {
            busy = false;
            Close();
            model.Say(answer);
            return;
        }
        // What is left would now say something else.
        if (done) Fill([]);
        Work(false, answer());
        // Its button is gone, and the keyboard would be left nowhere.
        if (done) ChooseButton.Focus();
    }

    /// What comes of it would be gone with the window, and so would what was chosen and typed for a file when the names are hidden.
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        e.Cancel |= busy || Covered.IsHiding(this) && (ImportButton.Visibility == Visibility.Visible || PasswordPart.Visibility == Visibility.Visible);
        base.OnClosing(e);
    }
}
