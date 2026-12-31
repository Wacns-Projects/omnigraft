using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace OmniGraft.App;

/// <summary>Keeps settings the same on several PCs: the state, the way back and turning it off. SyncModel does it.</summary>
internal partial class SyncBox : UserControl
{
    /// Replaced by tests, which can't answer a dialog.
    internal Func<Window, bool> Ask { get; set; }

    public SyncBox()
    {
        InitializeComponent();
        Languages.Dress(this);
        Ask = dialog => { dialog.Owner = Window.GetWindow(this); return dialog.ShowDialog() == true; };
        IsVisibleChanged += (_, _) => { if (IsVisible) _ = Model?.ComeAsync(); };
    }

    private SyncModel? Model => DataContext as SyncModel;

    /// Read out once, and the keyboard goes to a button that is still there.
    private void Answer(Button button)
    {
        var text = EndedText.Text.Length > 0 ? EndedText : StateText;
        if (text.Text.Length > 0) MainWindow.Announce(text);
        _ = Dispatcher.InvokeAsync(() => { if (IsVisible) AppPage.GiveKeyboard(button.IsVisible ? button : SetUpButton); text.BringIntoView(); }, DispatcherPriority.Loaded);
    }

    private async void SetUp(object sender, RoutedEventArgs e)
    {
        await Model!.ComeAsync();
        var dialog = new SyncDialog(Model);
        if (!Ask(dialog)) { await Model.DropAsync(); return; }
        await Model.TurnOnAsync(dialog.Folder, dialog.Groups, dialog.Without);
        Answer(SetUpButton);
    }

    private async void LookNow(object sender, RoutedEventArgs e) { await Model!.LookAsync(); Answer(LookButton); }
    private void TurnOff(object sender, RoutedEventArgs e) { Model!.TurnOff(); Answer(SetUpButton); }
    private async void Remove(object sender, RoutedEventArgs e) { await Model!.RemoveAsync(); Answer(RemoveButton); }

    private async void ShowBack(object sender, RoutedEventArgs e)
    {
        var dialog = new SyncBackDialog(Model!.Back());
        if (!Ask(dialog)) return;
        if (dialog.KeepsAll) Model.KeepAll();
        else await Model.PutBackAsync(dialog.Chosen);
        Answer(BackButton);
    }
}
