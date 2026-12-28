using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>What agents left running, and stopping what the person chooses. The page Agents looks again while it is open. When names are hidden, it stays and writes them anew.</summary>
internal partial class LeftDialog : Window, IWritesNames
{
    private readonly LeftModel left;

    public LeftDialog(MainModel model, LeftModel left)
    {
        this.left = left;
        InitializeComponent();
        Languages.Dress(this);
        DataContext = left;
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        OpenDialogs.Fit(this, 560, 560, leastWidth: 340, leastHeight: 300);
        left.Forget();
        left.Confirm = text =>
        {
            if (!QuestionBox.Asks(this, text, Title)) return false;
            // It can take some seconds, and the button is off meanwhile, which would leave the keyboard nowhere.
            CloseButton.Focus();
            MainWindow.Tell(CloseButton, Phrase.Of("Stopping…"));
            return true;
        };
        model.NamesChanged += left.Rewrite;
        Closed += (_, _) => { model.NamesChanged -= left.Rewrite; left.Confirm = _ => false; };
        Loaded += (_, _) => CloseButton.Focus();
    }

    private async void Stop(object sender, RoutedEventArgs e) => await StopAsync((LeftRow)((Button)sender).DataContext);

    internal async Task StopAsync(LeftRow row)
    {
        if (!await left.StopAsync(row) || !IsVisible) return;
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
        if (Find<TextBlock>(row, "Answer") is { } answer) { answer.BringIntoView(); MainWindow.Announce(answer); }
        // Its button is gone or was off. Never to the button of another program, where the next press would mean that one.
        if (row.CanStop && Find<Button>(row, "") is { } button) button.Focus(); else CloseButton.Focus();
    }

    private T? Find<T>(LeftRow row, string name) where T : FrameworkElement
    {
        var list = left.Sure.Contains(row) ? SureList : UnsureList;
        return list.ItemContainerGenerator.ContainerFromItem(row) is { } from ? In(from) : null;

        T? In(DependencyObject part)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(part); i++)
                if (VisualTreeHelper.GetChild(part, i) is var child && (child is T its && (name.Length == 0 || its.Name == name) ? its : In(child)) is { } found) return found;
            return null;
        }
    }
}
