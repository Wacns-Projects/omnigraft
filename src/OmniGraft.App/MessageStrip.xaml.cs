using System.Windows;
using System.Windows.Controls;

namespace OmniGraft.App;

/// <summary>The newest message of the app, above a page. The main window always has it, and the window of a page has it when the person is there. Both show the same one, so dismissing it once is enough.</summary>
internal partial class MessageStrip : UserControl
{
    public MessageStrip()
    {
        InitializeComponent();
        Languages.Dress(this);
    }

    private void Dismiss(object sender, RoutedEventArgs e) => ((MainModel)DataContext).DismissMessage();
}
