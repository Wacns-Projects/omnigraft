using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>What is inside the category Storage of the settings.</summary>
internal partial class StorageBox : UserControl
{
    /// Replaced by tests, which can't answer a dialog.
    internal Func<IReadOnlyList<CacheLine>, bool> Ask { get; set; }
    internal Func<IReadOnlyList<OwnLine>, bool> AskOwn { get; set; }
    internal Func<string, bool> Confirm { get; set; }

    public StorageBox()
    {
        InitializeComponent();
        Languages.Dress(this);
        AskOwn = lines => new CachesDialog(CachesDialog.Own, lines) { Owner = Window.GetWindow(this) }.ShowDialog() == true;
        Ask = lines => new CachesDialog(CachesDialog.Caches, lines) { Owner = Window.GetWindow(this) }.ShowDialog() == true;
        Confirm = text => QuestionBox.Asks(Window.GetWindow(this), text, Phrase.Of("Delete folder"));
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

    private void Say(string text)
    {
        if (!IsVisible) return;
        MainWindow.Tell(MeasureButton, text);
        // Not read out a second time, but it is the newest message now.
        if (StatusText is { } its) Messages.Told(its);
    }

    internal TextBlock? StatusText => AccountsPage.Parts(MeasureLine).OfType<TextBlock>().FirstOrDefault(t => t.Name == "MessageNote");
    private StorageModel? Model => DataContext as StorageModel;

    private void MeasureOrStop(object sender, RoutedEventArgs e) => _ = Model!.MeasureOrStopAsync();

    private async void Clean(object sender, RoutedEventArgs e)
    {
        await Model!.CleanAsync(Ask);
        if (Model.CleanState.Length > 0) MainWindow.Announce(CleanText);
        KeepKeyboard(CleanButton);
    }

    private async void ShowOwn(object sender, RoutedEventArgs e)
    {
        await Model!.CleanOwnAsync(AskOwn);
        if (Model.OwnState.Length > 0) MainWindow.Announce(OwnText);
        KeepKeyboard(OwnButton);
    }

    /// Buttons are off while something is deleted, and the keyboard is lost with them.
    private void KeepKeyboard(UIElement? to)
    {
        // The person may have gone on to something else by then.
        if (!IsVisible || Window.GetWindow(this) is not { } window || FocusManager.GetFocusedElement(window) is UIElement { IsEnabled: true, IsVisible: true } held && held != window) return;
        AppPage.GiveKeyboard(to is { IsEnabled: true, IsVisible: true } ? to : MeasureButton);
    }

    private IEnumerable<Button> LeftButtons(LeftLine line) => AccountsPage.Parts(LeftCard).OfType<Button>().Where(b => b.DataContext == line);

    /// The answer stands below the line, and is the newest message there is.
    private void SayAnswer(LeftLine line)
    {
        UpdateLayout();
        if (line.Answer.Length > 0 && AccountsPage.Parts(LeftCard).OfType<TextBlock>().FirstOrDefault(t => t.Name == "LineAnswer" && t.DataContext == line) is { } answer) MainWindow.Announce(answer);
    }

    private void OpenLeft(object sender, RoutedEventArgs e)
    {
        var line = (LeftLine)((FrameworkElement)sender).DataContext;
        Model!.ShowFolder(line);
        SayAnswer(line);
    }

    private async void BringBack(object sender, RoutedEventArgs e)
    {
        var line = (BinnedLine)((FrameworkElement)sender).DataContext;
        if (await Model!.BringBackAsync(line) is { } name) MainWindow.Tell(MeasureButton, Phrase.Of($"{name} is back in the list of accounts."));
        else if (line.Answer.Length > 0 && AccountsPage.Parts(BinCard).OfType<TextBlock>().FirstOrDefault(t => t.Name == "LineAnswer" && t.DataContext == line) is { } answer) MainWindow.Announce(answer);
        UpdateLayout();
        KeepKeyboard(AccountsPage.Parts(BinCard).OfType<Button>().FirstOrDefault(b => b.DataContext == line) ?? AccountsPage.Parts(BinCard).OfType<Button>().FirstOrDefault());
    }

    private async void DeleteLeft(object sender, RoutedEventArgs e)
    {
        var line = (LeftLine)((FrameworkElement)sender).DataContext;
        var at = Model!.Left.ToList().IndexOf(line);
        var isGone = await Model.RecycleAsync(line, text => HiddenNames.MayShowReal(Window.GetWindow(this)) && Confirm(text));
        if (isGone) MainWindow.Tell(MeasureButton, Phrase.Of("The folder is in the Recycle Bin.")); else SayAnswer(line);
        UpdateLayout();
        // The one that took its place, at its harmless button.
        KeepKeyboard(!isGone ? LeftButtons(line).LastOrDefault() : Model.Left.Count > 0 ? LeftButtons(Model.Left[Math.Min(at, Model.Left.Count - 1)]).FirstOrDefault() : null);
    }
}
