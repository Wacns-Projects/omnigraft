using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>One app, to show or hide and to move.</summary>
internal sealed class AppLine(MainModel model, Provider app) : Observable
{
    public Provider App => app;
    /// With the letter that Alt goes with.
    public string Label => app switch { Provider.Claude => "_Claude", Provider.ChatGpt => "C_hatGPT", _ => "Antigra_vity" };
    public bool Shown { get => model.Shows(app); set => model.Show(app, value); }
    public bool CanGoUp => model.Settings.AppOrder[0] != app;
    public bool CanGoDown => model.Settings.AppOrder[^1] != app;
    public string ShowSpoken => $"Show {Providers.Label(app)}";
    public string UpSpoken => $"Move {Providers.Label(app)} up";
    public string DownSpoken => $"Move {Providers.Label(app)} down";
    public void Moved() => Changed("");
}

/// <summary>Every choice the person can make. Each one is saved as it is made.</summary>
internal partial class SettingsWindow : Window
{
    private readonly MainModel model;
    private readonly ObservableCollection<AppLine> apps;

    public SettingsWindow(MainModel model)
    {
        this.model = model;
        DataContext = model;
        InitializeComponent();
        AppList.ItemsSource = apps = new(model.Settings.AppOrder.Select(a => new AppLine(model, a)));
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(540 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
    }

    /// The box in use hands over its text only when the keyboard leaves it.
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        (FocusManager.GetFocusedElement(this) as System.Windows.Controls.TextBox)?.GetBindingExpression(System.Windows.Controls.TextBox.TextProperty)?.UpdateSource();
        base.OnClosing(e);
    }

    private void ChooseLimits(object sender, RoutedEventArgs e) => new LimitsDialog(model) { Owner = this }.ShowDialog();

    private void ShowAnswers(object sender, RoutedEventArgs e) => new AnswersDialog(model) { Owner = this }.ShowDialog();

    private void ShowSignIns(object sender, RoutedEventArgs e) => new SignInsDialog(model) { Owner = this }.ShowDialog();

    private void ShowCommands(object sender, RoutedEventArgs e) => new CommandsDialog(model) { Owner = this }.ShowDialog();

    private void ExportAccounts(object sender, RoutedEventArgs e) => new ExportAccountsDialog(model) { Owner = this }.ShowDialog();
    private void ImportAccounts(object sender, RoutedEventArgs e) => new ImportAccountsDialog(model) { Owner = this }.ShowDialog();

    private void Up(object sender, RoutedEventArgs e) => Move(sender, up: true);
    private void Down(object sender, RoutedEventArgs e) => Move(sender, up: false);

    private void Move(object sender, bool up)
    {
        var line = (AppLine)((FrameworkElement)sender).DataContext;
        var from = apps.IndexOf(line);
        model.MoveApp(line.App, up);
        var at = model.Settings.AppOrder.IndexOf(line.App);
        apps.Move(from, at);
        foreach (var app in apps) app.Moved();
        MovedLine.FocusArrow(AppList, at, up);
    }

    /// Accounts of an app that is hidden can't be chosen for the icon, and the others are listed in the order of the apps.
    private void AppsChanged(object sender, RoutedEventArgs e)
    {
        TrayChoice.ItemsSource = model.TrayChoices;
        TrayChoice.GetBindingExpression(Selector.SelectedValueProperty)?.UpdateTarget();
    }

    /// For a picture of its lower part.
    public static SettingsWindow AtAgents(MainModel model)
    {
        var window = new SettingsWindow(model);
        window.Loaded += (_, _) => { window.UpdateLayout(); window.AgentsHeading.BringIntoView(new(0, 0, 10, 100_000)); };
        return window;
    }

    private void ChooseSound(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Sound (*.wav)|*.wav", InitialDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media") };
        if (dialog.ShowDialog(this) == true) model.AgentSound = dialog.FileName;
    }

    private async void ShowLog(object sender, RoutedEventArgs e)
    {
        LogProblem.Text = await model.ShowUsageLogAsync();
        if (LogProblem.Text.Length > 0) MainWindow.Announce(LogProblem);
    }
}
