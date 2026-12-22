using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace OmniGraft.App;

/// <summary>What changed in each version, newest first.</summary>
internal partial class NewsWindow : Window
{
    public NewsWindow(MainModel model)
    {
        InitializeComponent();
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(560 * TextSize.Scale, SystemParameters.WorkArea.Width);
        Height = Math.Min(560 * TextSize.Scale, SystemParameters.WorkArea.Height);
        (MinWidth, MinHeight) = (Math.Min(320 * TextSize.Scale, Width), Math.Min(240 * TextSize.Scale, Height));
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
            Text = current ? $"{version.Version}, this version" : version.Version,
            FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new(0, 20, 0, 4),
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
            Trouble.Text = Problem.Describe(ex, "The page couldn’t be opened.");
            MainWindow.Announce(Trouble);
        }
    }
}
