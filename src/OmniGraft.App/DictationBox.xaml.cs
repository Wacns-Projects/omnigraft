using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;

namespace OmniGraft.App;

/// <summary>What is inside the category Dictation of the settings.</summary>
internal partial class DictationBox : UserControl
{
    private string said = "";

    public DictationBox()
    {
        InitializeComponent();
        // The key may be free by now.
        IsVisibleChanged += (_, _) => { if (!IsVisible) return; said = StateText.Text; (DataContext as Dictation)?.Renew(); };
    }

    private void Said(object? sender, DataTransferEventArgs e)
    {
        if (!IsVisible || StateText.Text == said) return;
        said = StateText.Text;
        if (said.Length > 0) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => MainWindow.Announce(StateText));
    }

    private void TakeKey(object sender, RoutedEventArgs e)
    {
        var its = (Dictation)DataContext;
        // The button goes away, and would take the keyboard along.
        AppPage.GiveKeyboard(KeyChoice);
        if (its.TakeKey()) return;
        AppPage.GiveKeyboard(TakeKeyButton);
        MainWindow.Announce(KeyText);
    }

    private async void ChangeModel(object sender, RoutedEventArgs e)
    {
        await ((Dictation)DataContext).ChangeModelAsync();
        MainWindow.Announce(ModelText);
    }
}
