using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace OmniGraft.App;

/// <summary>What is inside the category Storage of the settings.</summary>
internal partial class StorageBox : UserControl
{
    /// Replaced by tests, which can't answer a dialog.
    internal Func<IReadOnlyList<CacheLine>, bool> Ask { get; set; }
    internal Func<string, bool> Confirm { get; set; }

    public StorageBox()
    {
        InitializeComponent();
        Ask = lines => new CachesDialog(lines) { Owner = Window.GetWindow(this) }.ShowDialog() == true;
        Confirm = text => MessageBox.Show(Window.GetWindow(this)!, text, "Delete folder", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) == MessageBoxResult.OK;
        IsVisibleChanged += (_, _) => { if (IsVisible) _ = Model?.ComeAsync(); else Model?.Leave(); };
        // The page can be there before it knows its model.
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is StorageModel old) old.Ended -= Say;
            if (Model is { } its) its.Ended += Say;
            if (IsVisible) _ = Model?.ComeAsync();
        };
        // It can stay open for days, and then the time needs its day.
        void Look(object? sender, EventArgs e) => Model?.Look();
        Loaded += (_, _) => { if (Window.GetWindow(this) is { } window) { window.Activated -= Look; window.Activated += Look; } };
    }

    private void Say(string text) { if (IsVisible) MainWindow.Tell(MeasureButton, text); }
    private StorageModel? Model => DataContext as StorageModel;

    private void MeasureOrStop(object sender, RoutedEventArgs e) => _ = Model!.MeasureOrStopAsync();

    private async void Clean(object sender, RoutedEventArgs e)
    {
        await Model!.CleanAsync(Ask);
        if (Model.CleanState.Length > 0) MainWindow.Announce(CleanText);
        KeepKeyboard(CleanButton);
    }

    /// Buttons are off while something is deleted, and the keyboard is lost with them.
    private void KeepKeyboard(UIElement? to)
    {
        // The person may have gone on to something else by then.
        if (!IsVisible || Window.GetWindow(this) is not { } window || FocusManager.GetFocusedElement(window) is UIElement { IsEnabled: true, IsVisible: true } held && held != window) return;
        AppPage.GiveKeyboard(to is { IsEnabled: true, IsVisible: true } ? to : MeasureButton);
    }

    private IEnumerable<Button> LeftButtons(LeftLine line) => AccountsPage.Parts(LeftCard).OfType<Button>().Where(b => b.DataContext == line);

    private void OpenLeft(object sender, RoutedEventArgs e)
    {
        var line = (LeftLine)((FrameworkElement)sender).DataContext;
        Model!.ShowFolder(line);
        if (line.Answer.Length > 0) MainWindow.Tell((UIElement)sender, line.Answer);
    }

    private async void DeleteLeft(object sender, RoutedEventArgs e)
    {
        var line = (LeftLine)((FrameworkElement)sender).DataContext;
        var at = Model!.Left.ToList().IndexOf(line);
        var isGone = await Model.RecycleAsync(line, Confirm);
        if (isGone || line.Answer.Length > 0) MainWindow.Tell(MeasureButton, isGone ? "The folder is in the Recycle Bin." : line.Answer);
        UpdateLayout();
        // The one that took its place, at its harmless button.
        KeepKeyboard(!isGone ? LeftButtons(line).LastOrDefault() : Model.Left.Count > 0 ? LeftButtons(Model.Left[Math.Min(at, Model.Left.Count - 1)]).FirstOrDefault() : null);
    }
}
