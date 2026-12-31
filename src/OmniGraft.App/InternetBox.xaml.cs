using System.Windows;
using System.Windows.Controls;

namespace OmniGraft.App;

/// <summary>Whether and how OmniGraft connects to the internet, in Settings.</summary>
internal partial class InternetBox : UserControl
{
    public InternetBox()
    {
        InitializeComponent();
        Languages.Dress(this);
    }

    private MainModel Model => (MainModel)DataContext;

    private void ChangeProxy(object sender, RoutedEventArgs e)
    {
        // What to do next, once it is saved.
        var dialog = new ProxyDialog(Window.GetWindow(this), Model);
        dialog.ShowDialog();
        if (dialog.IsSaved && TestButton.IsEnabled) TestButton.Focus();
    }

    private async void LookUp(object sender, RoutedEventArgs e)
    {
        await Model.LookUpAddressAsync();
        if (IsVisible) MainWindow.Announce(AddressText);
    }

    private async void Test(object sender, RoutedEventArgs e)
    {
        if (await Model.TestConnectionAsync() && IsVisible) MainWindow.Announce(TestText);
    }
}
