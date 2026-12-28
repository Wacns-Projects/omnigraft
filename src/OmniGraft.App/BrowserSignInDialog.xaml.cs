using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;

namespace OmniGraft.App;

/// <summary>Signs an account in, with every answer beside the buttons. Closing it cancels, so it stays open when the names are hidden.</summary>
internal partial class BrowserSignInDialog : Window, IWritesNames
{
    private readonly BrowserSignIn model;

    public BrowserSignInDialog(Window? owner, BrowserSignIn model)
    {
        DataContext = this.model = model;
        InitializeComponent();
        Languages.Dress(this);
        Owner = owner;
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(500 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        Loaded += (_, _) => MainButton.Focus();
        model.FollowNames(true);
        Closed += (_, _) => { model.FollowNames(false); model.Cancel(); };
    }

    private async void Open(object sender, RoutedEventArgs e) => await model.OpenAsync();
    private async void Copy(object sender, RoutedEventArgs e) => await model.CopyAsync();
    private async void Switch(object sender, RoutedEventArgs e) => await model.SwitchAsync();

    private void StatusChanged(object? sender, DataTransferEventArgs e)
    {
        // It has to be on screen before it can be read out.
        if (StatusText.Text.Length > 0) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            StatusText.BringIntoView();
            MainWindow.Announce(StatusText);
            // The button that had the keyboard can be gone.
            if (model.IsOver) CloseButton.Focus();
            else if (!CopyButton.IsVisible && !SwitchButton.IsKeyboardFocused && !CloseButton.IsKeyboardFocused) MainButton.Focus();
        });
    }
}
