using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>One account of a backup, as the person reads it.</summary>
internal sealed record RestoreAccountLine(string Name, string Text);

/// <summary>Shows what a restore or a reset would change, before anything does. It names accounts, so it goes when names get hidden.</summary>
internal partial class RestoreDialog : Window
{
    private sealed record Choice(MadeBackup Its, string Text) { public override string ToString() => Text; }

    private readonly BackupModel model;
    private int reading;

    internal Func<string?> AskForFile { get; set; }
    public RestoreOffer? Offer { get; private set; }
    public bool WithSettings => SettingsBox is { IsEnabled: true, IsChecked: true };
    public bool WithAccounts => AccountsBox is { IsEnabled: true, IsChecked: true };
    /// The last look into a file, for tests and pictures.
    internal Task Read { get; private set; } = Task.CompletedTask;

    public RestoreDialog(BackupModel model)
    {
        this.model = model;
        InitializeComponent();
        Languages.Dress(this);
        AskForFile = () => new Microsoft.Win32.OpenFileDialog { Title = Phrase.Of("Open a backup"), Filter = BackupBox.FileFilter } is var dialog && dialog.ShowDialog(this) == true ? dialog.FileName : null;
        MadeChoice.ItemsSource = model.Made.Select(m => new Choice(m, Called(m))).ToList();
        if (model.Made.Count > 0) MadeChoice.SelectedIndex = Math.Max(0, model.Made.ToList().FindIndex(m => m.IsLastGood));
        else (MadeChoice.Visibility, Status.Text) = (Visibility.Collapsed, Phrase.Of("OmniGraft has made no backup by itself yet. Open one from a file."));
        Fit(model.Made.Count > 0 ? MadeChoice : FileButton);
    }

    private string Called(MadeBackup its)
    {
        var made = Wording.Capital(model.TimeOf(its.Made));
        return its.IsLastGood ? Phrase.Of($"{made}, before the damage") : its.IsKept ? Phrase.Of($"{made}, before an earlier damage") : made;
    }

    /// For a reset, where there is nothing to choose.
    public RestoreDialog(BackupModel model, IReadOnlyList<SettingChange> changes)
    {
        this.model = model;
        InitializeComponent();
        Languages.Dress(this);
        AskForFile = () => null;
        (Title, Question.Text, Accept.Content) = (Phrase.Of("Reset settings"), Phrase.Of("Reset these settings?"), Phrase.Of("Reset and restart"));
        Chooser.Visibility = SettingsBox.Visibility = Visibility.Collapsed;
        SettingsPart.Margin = new(0, 4, 0, 0);
        Show(changes, null);
        Stays.Text = Phrase.Of("Your accounts with their names, tags and notes, sign-ins, conversations, subscriptions, prices and backups. What is set for Windows, the terminal, short commands and answering agents stays too, as do start options. Names and emails that are hidden stay hidden. You can undo the reset.") + (model.IsSynced() ? " " + Phrase.Of("Keeping settings the same on several PCs is turned off on this PC, also after an undo. The others keep theirs.") : "");
        Fit(Cancel);
    }

    /// For an undo, which has no parts to choose from either.
    public RestoreDialog(BackupModel model, RestoreOffer undo, bool ofReset)
    {
        this.model = model;
        InitializeComponent();
        Languages.Dress(this);
        AskForFile = () => null;
        (Title, Question.Text, Accept.Content) = (Phrase.Of(ofReset ? "Undo the reset" : "Undo the restore"), Phrase.Of(ofReset ? "Put your settings back as they were before the reset?" : "Put this back as it was before the restore?"), Phrase.Of("Undo and restart"));
        Chooser.Visibility = SettingsBox.Visibility = AccountsBox.Visibility = Visibility.Collapsed;
        if (!ofReset) SettingsTitle.Visibility = AccountsTitle.Visibility = Visibility.Visible;
        Offer = undo;
        Show(undo.Settings, undo.Accounts);
        if (undo.Settings.Count == 0) SettingsPart.Visibility = Visibility.Collapsed;
        Stays.Text = string.Join(" ", new[]
        {
            Phrase.Of("Changes you made since are in this list too."), !ofReset && undo.AccountsStay ? Phrase.Of("The accounts stay as they are, as there was no good list before.") : "",
            Phrase.Of(ofReset ? "Accounts, sign-ins and conversations stay." : "An account you removed since doesn’t come back. What OmniGraft counted and saved for an account that leaves the list stays too, and returns with it. A paused account stays paused. Folders with files in them, sign-ins and conversations stay."),
            Phrase.Of("Names and emails that are hidden stay hidden."),
        }.Where(t => t.Length > 0)) + Synced;
        Accept.IsEnabled = true;
        Fit(Cancel);
    }

    private void Fit(UIElement first)
    {
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        OpenDialogs.Fit(this, 500);
        MaxHeight = SystemParameters.WorkArea.Height;
        Loaded += (_, _) => first.Focus();
        SizeChanged += (_, _) => OnScreen.Keep(this);
    }

    private void MadeChosen(object sender, SelectionChangedEventArgs e)
    {
        if (MadeChoice.SelectedItem is Choice choice) Read = ReadAsync(choice.Its.File, "");
    }

    private void OpenFile(object sender, RoutedEventArgs e)
    {
        if (AskForFile() is not { } file) return;
        MadeChoice.SelectedIndex = -1;
        Read = ReadAsync(file, System.IO.Path.GetFileName(file));
    }

    private async Task ReadAsync(string file, string name)
    {
        var mine = ++reading;
        (Offer, Accept.IsEnabled, Status.Text) = (null, false, Phrase.Of("Reading the backup…"));
        SettingsPart.Visibility = AccountsPart.Visibility = StaysPart.Visibility = Visibility.Collapsed;
        var (offer, problem) = await model.ReadAsync(file);
        // Another one was chosen meanwhile.
        if (mine != reading) return;
        if (offer is not null)
        {
            Offer = offer;
            Show(offer.Settings, offer.Accounts);
        }
        Status.Text = offer is null ? problem : string.Join(" ", new[] { name.Length > 0 ? Phrase.Of($"{name}, made {model.TimeOf(offer.Backup.Made)}.") : "", WithSettings || WithAccounts ? "" : Phrase.Of("Everything is as in this backup already.") }.Where(t => t.Length > 0));
        if (Status.Text.Length > 0) MainWindow.Announce(Status);
    }

    private void Show(IReadOnlyList<SettingChange> settings, RestorePlan? accounts)
    {
        SettingsPart.Visibility = StaysPart.Visibility = Visibility.Visible;
        ShowSettings(settings, true);
        AccountsPart.Visibility = accounts is null ? Visibility.Collapsed : Visibility.Visible;
        var lines = (accounts?.Lines ?? []).Where(l => l.Kind != RestoreKind.Same).ToList();
        var ordered = accounts?.ChangesOrder == true;
        AccountsList.ItemsSource = lines.Select(l => new RestoreAccountLine(Called(l), Text(l))).Concat(ordered ? [new(Phrase.Of("Order of the accounts"), Phrase.Of("Goes back to what it was then."))] : Array.Empty<RestoreAccountLine>()).ToList();
        var damaged = accounts?.Damaged ?? [];
        var canDo = lines.Any(l => l.Kind is not RestoreKind.LeftOut) || ordered || damaged.Count > 0;
        // None of the lost accounts can come back, and yet the person can go on with a list again.
        var isAnew = !canDo && accounts?.IsListMissing == true && lines.Count > 0;
        canDo |= isAnew;
        var names = string.Join(Phrase.Comma, damaged);
        AccountsNote.Text = string.Join(" ", new[]
        {
            damaged.Count > 0 ? Phrase.Count(damaged.Count, $"Damaged here: {names}. It is kept beside the new one.", $"Damaged here: {names}. They are kept beside the new ones.") : "",
            isAnew ? Phrase.Of("The list of accounts is missing here, so a new one is begun.") : lines.Count == 0 && !ordered ? Phrase.Of("All as in the backup already.") : "",
        }.Where(t => t.Length > 0));
        AccountsNote.Visibility = AccountsNote.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        (AccountsBox.IsEnabled, AccountsBox.IsChecked) = (canDo, canDo);
        var kept = accounts?.Kept is > 0 and var n ? Phrase.Count(n, $"1 account that isn’t in the backup, and every account folder, sign-in and conversation.", $"{Numbers.Count(n):count} accounts that aren’t in the backup, and every account folder, sign-in and conversation.")
            : Phrase.Of("Every account folder, sign-in and conversation.");
        Stays.Text = $"{kept} {Phrase.Of("A paused account stays paused.")} {Phrase.Of("Names and emails that are hidden stay hidden.")}{Synced}";
        Count(this, new());
    }

    private string Synced => model.IsSynced() ? " " + Phrase.Of("When settings are put back, keeping them the same on several PCs is turned off on this PC. The others keep theirs.") : "";

    private void ShowSettings(IReadOnlyList<SettingChange> settings, bool ticked)
    {
        var isDamaged = Offer?.HasDamagedSettings == true;
        SettingsList.ItemsSource = settings.GroupBy(c => c.Group).ToList();
        SettingsNote.Text = (isDamaged ? Phrase.Of("The settings here are damaged. They are kept beside the new ones.") + " " : "")
            + (settings.Count == 0 ? Phrase.Of("All as in the backup already.") : Phrase.Count(settings.Count, $"1 choice changes.", $"{Numbers.Count(settings.Count):count} choices change."));
        var canDo = settings.Count > 0 || isDamaged;
        (SettingsBox.IsEnabled, SettingsBox.IsChecked) = (canDo, canDo && ticked);
    }

    /// Some choices are about an account that only comes with the others.
    private void AccountsTicked(object sender, RoutedEventArgs e)
    {
        if (Offer is { } offer && Chooser.Visibility == Visibility.Visible) ShowSettings(WithAccounts ? offer.Settings : offer.SettingsAlone, SettingsBox.IsChecked == true || !SettingsBox.IsEnabled);
        Count(sender, e);
    }

    private static string Called(RestoreLine line) => line.IsDefault ? Phrase.Of($"{Providers.Label(line.App)} default account") : $"{Providers.Label(line.App)}, {line.Name}";

    private static string Text(RestoreLine line) => line.Kind switch
    {
        RestoreKind.Changed => Phrase.Of($"Changes: {string.Join(Phrase.Comma, line.Changes)}."),
        RestoreKind.Found => Phrase.Of("Isn’t in this backup, and the list that had it is damaged or missing. Its folder is here, so it is listed again under the folder’s name, paused."),
        RestoreKind.Back => (line.CalledNow is { } name ? Phrase.Of($"Comes back to the list with its folder, which is called {name} now and gets its name back.") : Phrase.Of("Comes back to the list with its folder, which is still here."))
            + (line.ComesPaused ? " " + Phrase.Of("It comes back paused, as its sign-in may be in use on another PC by now.") : ""),
        RestoreKind.Leaves => Phrase.Of("Came with the restore and leaves the list. Its folder stays, unless it is still empty."),
        RestoreKind.New => Phrase.Of("Is added. Its folder isn’t here, so it needs a sign-in."),
        _ when !AppParts.HasDesktop(line.App) => Phrase.Of("Is left out. You made its folder yourself, so add it again with Add account."),
        _ => Phrase.Of("Is left out. Its folder isn’t from OmniGraft, so import it or choose the folder again with Add account."),
    };

    private void Count(object sender, RoutedEventArgs e)
    {
        Accept.IsEnabled = WithSettings || WithAccounts;
        // Only when choosing a backup. The other two say it themselves.
        if (Chooser.Visibility != Visibility.Visible || Offer is not { } offer) { Undoing.Visibility = Visibility.Collapsed; return; }
        var (settings, accounts) = (!WithSettings || !offer.HasDamagedSettings, !WithAccounts || offer.Accounts?.CanUndo != false);
        Undoing.Visibility = Visibility.Visible;
        Undoing.Text = settings && accounts ? Phrase.Of("You can undo the restore.") : (WithSettings && settings, WithAccounts && accounts) switch
        {
            (true, _) => Phrase.Of("You can undo the restore of the settings, but not of the accounts, as there is no good list of them here."),
            (_, true) => Phrase.Of("You can undo the restore of the accounts, but not of the settings, as those here are damaged."),
            _ => Phrase.Of("This can’t be undone, as what is here now can’t be read."),
        };
    }
    private void AcceptClick(object sender, RoutedEventArgs e) => DialogResult = true;
}
