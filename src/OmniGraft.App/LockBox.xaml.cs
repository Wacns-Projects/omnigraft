using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>How OmniGraft is locked, in Settings.</summary>
internal partial class LockBox : UserControl
{
    private bool isShowing;

    public LockBox()
    {
        InitializeComponent();
        Languages.Dress(this);
        TimeChoice.ItemsSource = new[] { 0, 5, 15, 60 }.Select(m => new Choice<int>(m, m == 0 ? Phrase.Of("Only when it starts") : Phrase.Count(m, $"After 1 minute without use", $"After {Numbers.Count(m):count} minutes without use"))).ToList();
        IsVisibleChanged += async (_, e) => { if (e.NewValue is true) await LookAsync(); };
    }

    private Locking? Its => (DataContext as MainModel)?.Lock;

    internal async Task LookAsync()
    {
        if (Its is not { } its) return;
        Show(its.Choice);
        var isThere = its.Choice.Hello || await its.Hello.IsThereAsync();
        HelloLine.IsEnabled = isThere;
        HelloLine.Note = isThere ? Phrase.Of("Your fingerprint, your face or the PIN of Windows") : Phrase.Of("Windows Hello isn’t set up on this PC.");
    }

    private void Show(AppLock choice)
    {
        isShowing = true;
        HelloSwitch.IsChecked = choice.Hello;
        SetButton.Content = choice.HasPassword ? Phrase.Of("Change", "a password") : Phrase.Of("Set", "a password");
        RemoveButton.Visibility = choice.HasPassword ? Visibility.Visible : Visibility.Collapsed;
        TimeLine.IsEnabled = choice.IsOn;
        TimeChoice.SelectedValue = choice.Minutes;
        isShowing = false;
    }

    /// Hands back whether it was saved.
    private bool Save(Locking its, AppLock choice, string said)
    {
        var isDone = true;
        try { its.Save(choice); }
        catch (Exception e) when (e is not OutOfMemoryException) { (said, isDone) = (Problem.Describe(e, Phrase.Of("The lock couldn’t be saved.")), false); }
        Show(its.Choice);
        Tell(said);
        return isDone;
    }

    private void Tell(string text)
    {
        (Said.Text, Said.Visibility) = (text, text.Length > 0 ? Visibility.Visible : Visibility.Collapsed);
        if (text.Length > 0) MainWindow.Announce(Said);
    }

    private async void HelloClick(object sender, RoutedEventArgs e) => await SetHelloAsync(HelloSwitch.IsChecked == true);

    /// Tried before it is needed, or nobody could get in.
    internal async Task SetHelloAsync(bool on)
    {
        if (Its is not { } its) return;
        var window = Window.GetWindow(this);
        if (on && !await its.Hello.AskAsync(window is null ? 0 : new WindowInteropHelper(window).Handle, Phrase.Of("Use this to unlock OmniGraft")))
        {
            Show(its.Choice);
            Tell(Phrase.Of("Windows didn’t confirm that it’s you, so nothing was changed."));
            return;
        }
        Save(its, its.Choice with { Hello = on }, "");
    }

    private async void SetClick(object sender, RoutedEventArgs e) => await SetPasswordAsync();

    internal async Task SetPasswordAsync()
    {
        if (Its is not { } its) return;
        var password = PasswordText.Password;
        if (AppLock.Problem(password) is { } problem) { Tell(problem); PasswordText.Focus(); return; }
        SetButton.IsEnabled = false;
        var made = await Task.Run(() => its.Choice.WithPassword(password));
        SetButton.IsEnabled = true;
        if (Save(its, made with { Hello = its.Choice.Hello, Minutes = its.Choice.Minutes }, Phrase.Of("The password is set. If you forget it, delete lock.json in OmniGraft’s folder."))) PasswordText.Clear();
    }

    private void RemoveClick(object sender, RoutedEventArgs e)
    {
        if (Its is not { } its) return;
        Save(its, its.Choice.WithPassword(null), Phrase.Of("The password is removed."));
        PasswordText.Focus();
    }

    private void TimeChosen(object sender, SelectionChangedEventArgs e)
    {
        if (!isShowing && Its is { } its && TimeChoice.SelectedValue is int minutes) Save(its, its.Choice with { Minutes = minutes }, "");
    }

    private void NowClick(object sender, RoutedEventArgs e) => Its?.Lock();
}
