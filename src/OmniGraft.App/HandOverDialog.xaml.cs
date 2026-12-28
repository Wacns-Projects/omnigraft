using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Shows what another app gets of a conversation and what it doesn't, and hands it over once the person wants that.</summary>
internal partial class HandOverDialog : Window
{
    private readonly HandOverModel model;
    private readonly Action<string> copy;
    internal Func<string?> ChooseFolder { get; set; }
    private bool isChoosing;

    public HandOverDialog(Window? owner, HandOverModel model, Action<string>? copy = null)
    {
        (this.model, this.copy) = (model, copy ?? Clipboard.SetText);
        InitializeComponent();
        Languages.Dress(this);
        (Owner, DataContext) = (owner, model);
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        OpenDialogs.Fit(this, 600, 700, leastWidth: 340, leastHeight: 300);
        ChooseFolder = () =>
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Phrase.Of("Choose the folder in which it goes on") };
            return dialog.ShowDialog(this) == true ? dialog.FolderName : null;
        };
        ShowCautions();
        model.PropertyChanged += (_, _) => ShowCautions();
        // What came of it would be said to nobody.
        Closing += (_, e) => e.Cancel |= Covered.IsHiding(this) && (model.IsWorking || isChoosing);
        Closed += (_, _) => model.Close();
        Loaded += async (_, _) =>
        {
            CloseButton.Focus();
            await model.LoadAsync();
            if (!IsVisible) return;
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
            if (CloseButton.IsKeyboardFocused) TargetBox.Focus();
        };
    }

    /// For a picture of the lower half, which is out of sight at first, with an account chosen and an answer. The demo writes and copies nothing.
    internal static HandOverDialog At(string view, HandOverModel model)
    {
        var dialog = new HandOverDialog(null, model);
        if (view.EndsWith("-end", StringComparison.Ordinal)) dialog.ContentRendered += async (_, _) =>
        {
            await Task.Delay(300);
            model.Target = model.Targets.FirstOrDefault();
            await dialog.GoAsync();
            dialog.Scroller.ScrollToEnd();
        };
        return dialog;
    }

    private void ShowCautions()
    {
        (TooMuch.Text, TooMuch.Visibility) = (model.Caution, model.Caution.Length > 0 ? Visibility.Visible : Visibility.Collapsed);
        (Loose.Text, Loose.Visibility) = (model.StartCaution, model.StartCaution.Length > 0 ? Visibility.Visible : Visibility.Collapsed);
        var look = Phrase.Of("The company behind the other app gets this text when you send the message. Look through it for passwords, keys and anything private first.");
        Secrets.Text = model.SecretsText.Length > 0 ? $"{model.SecretsText} {look}" : look;
    }

    /// A closed box would choose something else at each notch, here another company.
    private void PassWheelOn(object sender, MouseWheelEventArgs e)
    {
        if (((ComboBox)sender).IsDropDownOpen) return;
        e.Handled = true;
        Scroller.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent });
    }

    private async void Browse(object sender, RoutedEventArgs e)
    {
        string? chosen;
        isChoosing = true;
        try { chosen = ChooseFolder(); }
        finally { isChoosing = false; }
        if (chosen is not null) await model.UseFolderAsync(chosen);
    }

    private async void Go(object sender, RoutedEventArgs e) => await GoAsync();

    internal async Task GoAsync()
    {
        await model.HandOverAsync(copy);
        if (!IsVisible) return;
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
        // The button is off now, and would leave the keyboard nowhere.
        if (model.IsDone) AgainButton.Focus(); else GoButton.Focus();
    }

    private void CopyAgain(object sender, RoutedEventArgs e) => model.CopyAgain(copy);
}
