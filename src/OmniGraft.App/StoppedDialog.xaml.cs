using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Sessions that stopped in the middle, and opening those the person chooses. The page Agents looks again while it is open. When names are hidden, it stays and writes them anew.</summary>
internal partial class StoppedDialog : Window, IWritesNames
{
    private readonly StoppedModel stopped;

    public StoppedDialog(MainModel model, StoppedModel stopped)
    {
        this.stopped = stopped;
        InitializeComponent();
        Languages.Dress(this);
        DataContext = stopped;
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        OpenDialogs.Fit(this, 580, 560, leastWidth: 340, leastHeight: 300);
        stopped.Forget();
        stopped.Confirm = text => QuestionBox.Asks(this, text, Title);
        model.NamesChanged += stopped.Rewrite;
        Closed += (_, _) => { model.NamesChanged -= stopped.Rewrite; stopped.Confirm = _ => false; };
        Loaded += (_, _) => CloseButton.Focus();
    }

    private void ChooseAll(object sender, RoutedEventArgs e) => stopped.ChooseAll();
    private async void Continue(object sender, RoutedEventArgs e) => await ContinueAsync();
    private async void Hide(object sender, RoutedEventArgs e) => await HideAsync((StoppedRow)((Button)sender).DataContext);

    internal async Task ContinueAsync()
    {
        // The button is off meanwhile, which would leave the keyboard nowhere.
        CloseButton.Focus();
        SaidText.Text = Phrase.Of("Opening…");
        SaidText.Text = await stopped.ContinueAsync();
        if (!IsVisible) return;
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
        if (stopped.Rows.FirstOrDefault(r => r.HasFailed) is not { } first) { if (SaidText.IsVisible) MainWindow.Announce(SaidText); return; }
        // Why one wasn't opened can be out of sight in a long list, and is said with the sum.
        (RowList.ItemContainerGenerator.ContainerFromItem(first) as FrameworkElement)?.BringIntoView();
        MainWindow.Tell(SaidText, $"{SaidText.Text} {first.Title}: {first.Answer}");
    }

    internal async Task HideAsync(StoppedRow row)
    {
        await stopped.HideAsync(row);
        // Its button is gone. Never to that of another session, where the next press would mean that one.
        if (IsVisible && !stopped.Rows.Contains(row)) CloseButton.Focus();
    }
}
