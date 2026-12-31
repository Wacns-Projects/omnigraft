using System.Windows;
using System.Windows.Controls;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Which copies of the apps for Windows are opened, in Settings. The commands have a window of their own.</summary>
internal partial class ProgramsBox : UserControl
{
    /// Replaced by tests, which can't answer a dialog.
    internal Func<Provider, string?> AskForFile { get; set; }

    public ProgramsBox()
    {
        InitializeComponent();
        Languages.Dress(this);
        AskForFile = app => new Microsoft.Win32.OpenFileDialog { Title = Providers.Label(app), Filter = $"{ChosenPrograms.ExeOf(app)}|{ChosenPrograms.ExeOf(app)}" } is var file && file.ShowDialog(Window.GetWindow(this)) == true ? file.FileName : null;
        IsVisibleChanged += async (_, e) => { if (e.NewValue is true) await LookAsync(); };
    }

    private MainModel? Model => DataContext as MainModel;

    internal async Task LookAsync() { foreach (var app in ChosenPrograms.Apps) await ShowAsync(app, ""); }

    private async Task ShowAsync(Provider app, string problem)
    {
        if (Model is not { } model) return;
        var (line, usual) = app == Provider.Claude ? (ClaudeLine, ClaudeUsual) : (AntigravityLine, AntigravityUsual);
        try
        {
            var (chosen, place) = await model.ProgramAsync(app, true);
            // A path has the name of the person in it.
            var where = place is null ? Phrase.Of("Not found.") : HiddenNames.Hides ? Phrase.Of("Found.") : place;
            line.Note = string.Join("\n", new[] { chosen is null ? where : $"{Phrase.Of("You chose this one:")} {where}", problem }.Where(t => t.Length > 0));
            usual.Visibility = chosen is null ? Visibility.Collapsed : Visibility.Visible;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { line.Note = Problem.Describe(e, Phrase.Of("OmniGraft couldn’t look for it.")); }
    }

    private async void Choose(object sender, RoutedEventArgs e)
    {
        var app = Enum.Parse<Provider>((string)((FrameworkElement)sender).Tag);
        if (AskForFile(app) is { } file) await SetAsync(app, file);
    }

    private async void UseUsual(object sender, RoutedEventArgs e)
    {
        var app = Enum.Parse<Provider>((string)((FrameworkElement)sender).Tag);
        await SetAsync(app, null);
        (app == Provider.Claude ? ClaudeButton : AntigravityButton).Focus();
    }

    internal async Task SetAsync(Provider app, string? file)
    {
        if (Model is not { } model) return;
        var problem = await model.ChooseProgramAsync(app, true, file);
        await ShowAsync(app, problem);
    }
}
