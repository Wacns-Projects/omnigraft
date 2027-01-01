using System.Windows;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Where the file for monitoring systems goes.</summary>
internal partial class MetricsDialog : Window
{
    private readonly MainModel model;
    private string begun = "";
    private bool isBusy;

    public MetricsDialog(Window? owner, MainModel model)
    {
        this.model = model;
        InitializeComponent();
        Languages.Dress(this);
        Owner = owner;
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(560 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        SizeChanged += (_, _) => OnScreen.Keep(this);
        // What was typed stays under a cover.
        Closing += (_, e) => e.Cancel |= Covered.IsHiding(this) && (isBusy || FolderBox.Text != begun);
        Loaded += async (_, _) => await BeginAsync();
    }

    internal async Task BeginAsync()
    {
        try
        {
            FolderBox.Text = begun = await model.MetricsFolderAsync();
            Card.IsEnabled = SaveButton.IsEnabled = true;
            StateText.Text = Phrase.Of(begun.Length > 0 ? "The file is being written." : "No file is written.");
        }
        catch (Exception e) { Say(Problem.Describe(e, Phrase.Of("The folder for monitoring systems couldn’t be read."))); }
    }

    private void Browse(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Phrase.Of("Choose the folder for the monitoring system") };
        if (dialog.ShowDialog(this) == true) FolderBox.Text = dialog.FolderName;
    }

    private async void SaveClick(object sender, RoutedEventArgs e) => await SaveAsync();

    internal async Task SaveAsync()
    {
        if (isBusy) return;
        (isBusy, SaveButton.IsEnabled, ProblemText.Text) = (true, false, "");
        try
        {
            var folder = FolderBox.Text.Trim().Trim('"');
            if (await model.SaveMetricsFolderAsync(folder) is { } problem) { Say(problem); return; }
            FolderBox.Text = begun = folder;
            StateText.Text = Phrase.Of(folder.Length > 0 ? "Saved. The file is written." : "Saved. No file is written any more.");
        }
        finally { (isBusy, SaveButton.IsEnabled) = (false, true); }
    }

    private void Say(string problem)
    {
        ProblemText.Text = problem;
        MainWindow.Announce(ProblemText);
    }
}
