using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace OmniGraft.App;

/// <summary>Every choice the person can make. Each one is saved as it is made.</summary>
internal partial class SettingsWindow : Window
{
    private readonly MainModel model;

    public SettingsWindow(MainModel model)
    {
        this.model = model;
        DataContext = model;
        InitializeComponent();
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(540 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
    }

    private void ChooseLimits(object sender, RoutedEventArgs e) => new LimitsDialog(model) { Owner = this }.ShowDialog();

    /// Accounts of an app that is hidden can't be chosen for the icon.
    private void AppsChanged(object sender, RoutedEventArgs e)
    {
        TrayChoice.ItemsSource = model.TrayChoices;
        TrayChoice.GetBindingExpression(Selector.SelectedValueProperty)?.UpdateTarget();
    }

    private async void ShowLog(object sender, RoutedEventArgs e)
    {
        LogProblem.Text = await model.ShowUsageLogAsync();
        if (LogProblem.Text.Length > 0) MainWindow.Announce(LogProblem);
    }
}
