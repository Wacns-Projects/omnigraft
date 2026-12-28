using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>What changed in each version, newest first.</summary>
internal partial class NewsWindow : Window
{
    public NewsWindow(MainModel model)
    {
        InitializeComponent();
        Languages.Dress(this);
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        OpenDialogs.Fit(this, 560, 560, leastWidth: 320, leastHeight: 240);
        foreach (var version in News.All()) Add(version);
        Loaded += (_, _) =>
        {
            Scroller.Focus(); // So that the arrow keys scroll at once.
            model.SawNews();
        };
    }

    private void Add(NewsVersion version)
    {
        var current = version.Version == MainModel.VersionNumber;
        var title = new TextBlock
        {
            Text = current ? Phrase.Of($"{version.Version}, this version") : version.Version,
            FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new(0, 24, 0, 4),
        };
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level1);
        Versions.Children.Add(title);
        foreach (var line in version.Lines)
        {
            var text = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new(line.Bullet ? 18 : 0, 0, 0, 0) };
            foreach (var part in line.Texts)
            {
                var run = new Run(part.Text);
                if (part.Bold) run.FontWeight = FontWeights.SemiBold;
                if (part.Code) run.FontFamily = new("Cascadia Mono, Consolas");
                text.Inlines.Add(run);
            }
            var row = new Grid { Margin = new(0, 4, 0, 4) };
            if (line.Bullet) row.Children.Add(new TextBlock { Text = "•", Margin = new(4, 0, 0, 0) });
            row.Children.Add(text);
            Versions.Children.Add(row);
        }
    }

    private async void ShowReleases(object sender, RoutedEventArgs e)
    {
        Trouble.Text = "";
        try { await Task.Run(() => News.OpenPage(News.Releases)); }
        catch (Exception ex)
        {
            Trouble.Text = Problem.Describe(ex, Phrase.Of("The page couldn’t be opened."));
            MainWindow.Announce(Trouble);
        }
    }
}
