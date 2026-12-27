using System.Windows;
using System.Windows.Controls;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>The health check in Help and about: its button, and below it what was found, what needs the person first.</summary>
internal partial class HealthBox : UserControl
{
    public static string Asks => HealthModel.Curly(HealthCheck.Asks);

    /// For a step that leads to another place in the settings.
    internal event Action<HealthPlace>? Leads;

    public HealthBox()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is HealthModel old) old.Ended -= Say;
            if (e.NewValue is HealthModel its) its.Ended += Say;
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
        if (line.Its.Step!.Place is HealthPlace.Commands or HealthPlace.Storage) { Leads?.Invoke(line.Its.Step.Place); return; }
        await Model.GoAsync(line);
        if (line.Answer.Length == 0) return;
        UpdateLayout();
        if (AccountsPage.Parts(this).OfType<TextBlock>().FirstOrDefault(t => t.Name == "LineAnswer" && t.DataContext == line) is { } answer) MainWindow.Announce(answer);
    }
}
