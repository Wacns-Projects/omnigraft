using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>What is inside the category Backup and reset of the settings.</summary>
internal partial class BackupBox : UserControl
{
    internal static string FileFilter => Phrase.Of("OmniGraft backup") + $" (*{BackupFile.Ending})|*{BackupFile.Ending}|" + Phrase.Of("All files") + "|*.*";

    /// Replaced by tests, which can't answer a dialog.
    internal Func<string, string?> AskWhere { get; set; }
    internal Func<RestoreDialog, bool> AskWhat { get; set; }
    internal Func<EraseDialog, bool> AskToErase { get; set; }

    public BackupBox()
    {
        InitializeComponent();
        Languages.Dress(this);
        var owner = () => Window.GetWindow(this);
        AskWhere = name => new Microsoft.Win32.SaveFileDialog { Title = Phrase.Of("Save a backup"), Filter = FileFilter, DefaultExt = BackupFile.Ending, FileName = name } is var dialog && dialog.ShowDialog(owner()) == true ? dialog.FileName : null;
        AskWhat = dialog => { dialog.Owner = owner(); return dialog.ShowDialog() == true; };
        AskToErase = dialog => { dialog.Owner = owner(); return dialog.ShowDialog() == true; };
        IsVisibleChanged += (_, _) => { if (IsVisible) _ = Model?.LookAsync(); };
    }

    private BackupModel? Model => (DataContext as MainModel)?.Backup;

    /// The result beside the button that was pressed, which gets the keyboard back after it was off.
    private void Answer(TextBlock text, UIElement button)
    {
        if (text.Text.Length > 0)
        {
            MainWindow.Announce(text);
            // After the button, which scrolls to itself when it gets the keyboard. The answer stands below it and can have many lines.
            _ = Dispatcher.InvokeAsync(text.BringIntoView, System.Windows.Threading.DispatcherPriority.Loaded);
        }
        if (!IsVisible || Window.GetWindow(this) is not { } window || FocusManager.GetFocusedElement(window) is UIElement { IsEnabled: true, IsVisible: true } held && held != window) return;
        AppPage.GiveKeyboard(button);
    }

    /// What the start did.
    internal void ShowResult(NextKind kind)
    {
        var (text, button) = ResetText.Text.Length > 0 ? (ResetText, ResetButton) : kind == NextKind.Erase ? (EraseText, EraseButton) : (RestoreText, RestoreButton);
        text.BringIntoView();
        button.Focus();
        MainWindow.Announce(text);
    }

    private async void Save(object sender, RoutedEventArgs e)
    {
        if (AskWhere(Model!.NameForFile) is not { } file) return;
        await Model.SaveAsync(file);
        Answer(SaveText, SaveButton);
    }

    internal Func<string?> AskFolder { get; set; } = () => new Microsoft.Win32.OpenFolderDialog { Title = Phrase.Of("Choose a second folder for backups") } is var dialog && dialog.ShowDialog() == true ? dialog.FolderName : null;

    private async void ChooseSecond(object sender, RoutedEventArgs e)
    {
        var folder = Model!.HasSecond ? null : AskFolder();
        if (folder is null && !Model.HasSecond) return;
        await Model.ChooseAsync(new(folder, Model.BacksUpLogins));
        Answer(SecondText, SecondButton);
    }

    private async void PutLoginsBack(object sender, RoutedEventArgs e)
    {
        await Model!.PutLoginsBackAsync();
        Answer(LoginsText, PutBackButton);
    }

    private async void Restore(object sender, RoutedEventArgs e)
    {
        // It names the accounts, and hiding the names again closes it.
        if (!HiddenNames.MayShowReal(Window.GetWindow(this))) return;
        await Model!.LookAsync();
        var dialog = new RestoreDialog(Model);
        if (!AskWhat(dialog) || dialog.Offer is not { } offer) { Answer(RestoreText, RestoreButton); return; }
        await Model.RestoreAsync(offer.Backup, dialog.WithSettings, dialog.WithAccounts);
        Answer(RestoreText, RestoreButton);
    }

    private async void Undo(object sender, RoutedEventArgs e)
    {
        var (text, button) = Model!.CanUndoReset ? (ResetText, UndoResetButton) : (RestoreText, UndoRestoreButton);
        var isReset = Model.CanUndoReset;
        // As for a restore, it names the accounts.
        if (!isReset && !HiddenNames.MayShowReal(Window.GetWindow(this))) return;
        if (await Model.LookAtUndoAsync() is { } offer && AskWhat(new(Model, offer, isReset))) await Model.UndoAsync();
        Answer(text, button);
    }

    private async void Reset(object sender, RoutedEventArgs e)
    {
        var changes = await Model!.LookAtResetAsync();
        if (changes.Count > 0 && AskWhat(new(Model, changes))) await Model.ResetAsync();
        Answer(ResetText, ResetButton);
    }

    private async void EraseAll(object sender, RoutedEventArgs e)
    {
        // They use folders that are to go.
        OnlineWindow.CloseOf(null);
        if (!await TerminalsWindow.CloseOpenAsync()) return;
        if (await Model!.LookAtEraseAsync() is { } look)
        {
            var goes = false;
            try { goes = HiddenNames.MayShowReal(Window.GetWindow(this)) && AskToErase(new(look, (DataContext as MainModel)?.Sync.OwnFile)); }
            finally { if (!goes) Model.LetChecks(); }
            if (goes) await Model.EraseAsync(look);
        }
        Answer(EraseText, EraseButton);
    }
}
