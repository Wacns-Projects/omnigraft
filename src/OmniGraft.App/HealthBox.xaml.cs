using System.Windows;
using System.Windows.Controls;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>The health check in Help and about: its button, and below it what was found, what needs the person first.</summary>
internal partial class HealthBox : UserControl
{
    /// For a step that leads to another place in the settings.
    internal event Action<HealthPlace>? Leads;

    public HealthBox()
    {
        InitializeComponent();
        Languages.Dress(this);
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is HealthModel old) old.Ended -= Say;
            if (e.NewValue is HealthModel its) { its.Ended += Say; _ = its.LookIntoRemovedAsync(); }
        };
    }

    private HealthModel Model => (HealthModel)DataContext;
    internal TextBlock? StatusText => AccountsPage.Parts(CheckLine).OfType<TextBlock>().FirstOrDefault(t => t.Name == "MessageNote");

    private void Say(string text)
    {
        if (!IsVisible) return;
        MainWindow.Tell(CheckButton, text);
        // Not read out a second time, but it is the newest message now.
        if (StatusText is { } its) Messages.Told(its);
    }

    private void CheckOrStop(object sender, RoutedEventArgs e) => _ = Model.CheckOrStopAsync();

    private async void Go(object sender, RoutedEventArgs e)
    {
        var line = (HealthLine)((FrameworkElement)sender).DataContext;
        if (line.Its.Step!.Place is HealthPlace.Commands or HealthPlace.Storage or HealthPlace.Internet) { Leads?.Invoke(line.Its.Step.Place); return; }
        await Model.GoAsync(line);
        TellAnswer(line);
    }

    /// Replaced by tests.
    internal Action<Window> OpenDialog { get; set; } = dialog => dialog.ShowDialog();
    /// The page that holds this has the model of the whole window.
    internal MainModel? Main { get; set; }
    private void Ask(object sender, RoutedEventArgs e) { if (Main is { } main) OpenDialog(new AskAssistantDialog(Window.GetWindow(this), main, ((HealthLine)((FrameworkElement)sender).DataContext).Prompt)); }

    private async void Remove(object sender, RoutedEventArgs e)
    {
        var line = (HealthLine)((FrameworkElement)sender).DataContext;
        if (!QuestionBox.Asks(Window.GetWindow(this), HealthModel.RemoveQuestion(line))) return;
        await Model.RemoveAsync(line);
        TellAnswer(line);
    }

    private async void Protect(object sender, RoutedEventArgs e)
    {
        var line = (HealthLine)((FrameworkElement)sender).DataContext;
        if (!QuestionBox.Asks(Window.GetWindow(this), HealthModel.CloseQuestion(line))) return;
        await Model.CloseAsync(line);
        TellAnswer(line);
    }

    private async void PutBack(object sender, RoutedEventArgs e)
    {
        var line = (RemovedKeyLine)((FrameworkElement)sender).DataContext;
        // The button is gone then.
        if (await Model.PutBackAsync(line)) { CheckButton.Focus(); MainWindow.Tell(CheckButton, Phrase.Of($"{line.Name} is back in your Windows variables.")); }
    }

    private void TellAnswer(HealthLine line)
    {
        if (line.Answer.Length == 0) return;
        UpdateLayout();
        if (AccountsPage.Parts(this).OfType<TextBlock>().FirstOrDefault(t => t.Name == "LineAnswer" && t.DataContext == line) is { } answer) MainWindow.Announce(answer);
    }
}
