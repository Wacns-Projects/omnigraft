using System.Windows;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Asks for the Google Cloud project that an Antigravity account signs in with.</summary>
internal partial class ProjectDialog : Window
{
    private readonly MainModel model;
    private readonly AccountRow row;
    private bool busy;

    public ProjectDialog(Window? owner, MainModel model, AccountRow row)
    {
        (this.model, this.row) = (model, row);
        InitializeComponent();
        Languages.Dress(this);
        Owner = owner;
        LocationBox.ItemsSource = GoogleProject.Locations;
        LocationBox.SelectedIndex = 0;
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        OpenDialogs.Fit(this, 520);
        MaxHeight = SystemParameters.WorkArea.Height;
        SizeChanged += (_, _) => OnScreen.Keep(this);
        NamesChanged();
        model.NamesChanged += NamesChanged;
        Closed += (_, _) => model.NamesChanged -= NamesChanged;
        Loaded += async (_, _) => await LoadAsync();
    }

    private void NamesChanged()
    {
        Title = Phrase.Of($"Google Cloud project of {row.FullName}");
        Intro.Text = Phrase.Of($"With a company or team, {row.FullName} can sign in with a Google Cloud project instead of a plan. Leave the ID empty for none.");
    }

    internal async Task LoadAsync()
    {
        try { (ProjectBox.Text, LocationBox.SelectedItem) = await model.ProjectOfAsync(row); }
        catch (Exception e) when (e is not OutOfMemoryException) { Say(Problem.Describe(e, Phrase.Of("The project couldn’t be read."))); }
        ProjectBox.Focus();
        ProjectBox.SelectAll();
    }

    private async void SaveClick(object sender, RoutedEventArgs e) => await SaveAsync();
    internal async Task SaveAsync()
    {
        if (busy) return;
        (busy, Accept.IsEnabled) = (true, false);
        var answer = await model.SaveProjectAsync(row, ProjectBox.Text, (string)LocationBox.SelectedItem);
        (busy, Accept.IsEnabled) = (false, true);
        Say(answer);
    }

    private void Say(string text) { Status.Text = text; MainWindow.Announce(Status); }
}
