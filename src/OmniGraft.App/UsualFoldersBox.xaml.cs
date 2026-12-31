using System.Windows;
using System.Windows.Controls;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Where the commands keep the settings and the sign-in of the apps' own accounts, in Settings.</summary>
internal partial class UsualFoldersBox : UserControl
{
    /// Replaced by tests, which can't answer a dialog.
    internal Func<Provider, string?> AskForFolder { get; set; }

    public UsualFoldersBox()
    {
        InitializeComponent();
        Languages.Dress(this);
        AskForFolder = app => new Microsoft.Win32.OpenFolderDialog { Title = Phrase.Of($"Choose the data folder of {Providers.Label(app)}"), ShowHiddenItems = true } is var ask && ask.ShowDialog(Window.GetWindow(this)) == true ? ask.FolderName : null;
        IsVisibleChanged += async (_, e) => { if (e.NewValue is true) await LookAsync(); };
    }

    private MainModel? Model => DataContext as MainModel;
    private (SettingLine Line, Button Choose, Button Usual) Of(Provider app) => app switch
    {
        Provider.Claude => (ClaudeLine, ClaudeButton, ClaudeUsual),
        Provider.ChatGpt => (ChatGptLine, ChatGptButton, ChatGptUsual),
        Provider.Kimi => (KimiLine, KimiButton, KimiUsual),
        _ => (GrokLine, GrokButton, GrokUsual),
    };

    internal async Task LookAsync() { foreach (var app in Enum.GetValues<Provider>().Where(p => AppParts.HomeVariable(p) is not null)) await ShowAsync(app, ""); }

    private async Task ShowAsync(Provider app, string problem)
    {
        if (Model is not { } model) return;
        var (line, _, usual) = Of(app);
        try
        {
            var (folder, isChosen) = await model.UsualHomeAsync(app);
            // A path has the name of the person in it.
            var where = HiddenNames.Folder(folder);
            line.Note = string.Join("\n", new[] { isChosen ? $"{Phrase.Of("You chose this one:")} {where}" : where, problem }.Where(t => t.Length > 0));
            usual.Visibility = isChosen ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { line.Note = Problem.Describe(e, Phrase.Of("OmniGraft couldn’t look for it.")); }
    }

    private static Provider Tagged(object sender) => Enum.Parse<Provider>((string)((FrameworkElement)sender).Tag);
    private async void Choose(object sender, RoutedEventArgs e)
    {
        if (AskForFolder(Tagged(sender)) is { } folder) await SetAsync(Tagged(sender), folder);
    }

    private async void UseUsual(object sender, RoutedEventArgs e)
    {
        await SetAsync(Tagged(sender), null);
        Of(Tagged(sender)).Choose.Focus();
    }

    internal async Task SetAsync(Provider app, string? folder)
    {
        if (Model is { } model) await ShowAsync(app, await model.ChooseUsualHomeAsync(app, folder));
    }
}
