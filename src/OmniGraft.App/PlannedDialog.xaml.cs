using System.Windows;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>The prompts that go to an account by themselves, with what came of the last one.</summary>
internal partial class PlannedDialog : Window
{
    private readonly MainModel model;
    private PlannedModel Planned => model.Planned;

    public PlannedDialog(Window? owner, MainModel model)
    {
        this.model = model;
        InitializeComponent();
        Languages.Dress(this);
        Owner = owner;
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(600 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        SizeChanged += (_, _) => OnScreen.Keep(this);
        List.ItemsSource = Planned.Rows;
        Planned.PropertyChanged += Changed;
        Closed += (_, _) => Planned.PropertyChanged -= Changed;
        Loaded += async (_, _) => { await Planned.LoadAsync(); Fit(); };
    }

    private void Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs e) { if (e.PropertyName == nameof(PlannedModel.HasRows)) Fit(); }
    private void Fit()
    {
        EmptyText.Visibility = Planned.HasRows || Planned.Problem.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
        if (Planned.Problem.Length > 0) ProblemText.Text = Planned.Problem;
        AddButton.IsEnabled = Planned.Problem.Length == 0;
    }

    private static PlannedRow RowOf(object sender) => (PlannedRow)((FrameworkElement)sender).DataContext;
    private void AddClick(object sender, RoutedEventArgs e) => new PlannedWorkDialog(this, model, null).ShowDialog();
    private void EditClick(object sender, RoutedEventArgs e) => new PlannedWorkDialog(this, model, RowOf(sender).Its).ShowDialog();

    private async void RunClick(object sender, RoutedEventArgs e)
    {
        var row = RowOf(sender);
        if (row.IsRunning) { Planned.Stop(row.Its); return; }
        if (RiskDialog.Accepts(this, model, Risk.Unattended)) Say(await Planned.RunAsync(row.Its));
    }

    private async void SwitchClick(object sender, RoutedEventArgs e)
    {
        var its = RowOf(sender).Its;
        if (its.IsOn || RiskDialog.Accepts(this, model, Risk.Unattended)) Say(await Planned.SwitchAsync(its));
    }

    private async void RemoveClick(object sender, RoutedEventArgs e)
    {
        var row = RowOf(sender);
        if (QuestionBox.Asks(this, Phrase.Of($"Remove the task “{row.Name}”? Its conversations stay in the app."))) Say(await Planned.RemoveAsync(row.Its));
    }

    private void Say(string? problem)
    {
        ProblemText.Text = problem ?? "";
        if (problem is not null) MainWindow.Announce(ProblemText);
    }
}
