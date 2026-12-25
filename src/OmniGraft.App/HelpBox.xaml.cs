using System.Windows;
using System.Windows.Controls;

namespace OmniGraft.App;

/// <summary>What is inside the category Help and about of the settings.</summary>
internal partial class HelpBox : UserControl
{
    public static string ProjectName => Updates.Project["https://".Length..];

    /// Replaced by tests, which can't close a dialog.
    internal Action<Window> Show { get; set; }

    public HelpBox()
    {
        InitializeComponent();
        Show = window => { window.Owner = Window.GetWindow(this); window.ShowDialog(); };
        IsVisibleChanged += (_, _) => { if (!IsVisible) ProjectText.Text = ""; };
    }

    private MainModel Model => (MainModel)DataContext;

    private void ShowReport(object sender, RoutedEventArgs e) => Show(new ReportDialog(Model));
    private void ShowNews(object sender, RoutedEventArgs e) => Show(new NewsWindow(Model));
    private void ShowLicence(object sender, RoutedEventArgs e) => Show(LegalWindow.Licence());
    private void ShowCredits(object sender, RoutedEventArgs e) => Show(LegalWindow.Credits());

    private async void OpenProject(object sender, RoutedEventArgs e)
    {
        ProjectText.Text = "";
        ProjectText.Text = await Model.OpenPageAsync(Updates.Project);
        if (ProjectText.Text.Length > 0) MainWindow.Announce(ProjectText);
    }
}
