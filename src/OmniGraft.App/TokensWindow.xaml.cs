using System.Text;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Media;

namespace OmniGraft.App;

/// <summary>Tokens and their estimated price, from the records on this PC.</summary>
internal partial class TokensWindow : Window
{
    public static readonly DependencyProperty IsNarrowProperty =
        DependencyProperty.Register(nameof(IsNarrow), typeof(bool), typeof(TokensWindow));

    private readonly TokensModel model;

    public TokensWindow(TokensModel model)
    {
        DataContext = this.model = model;
        InitializeComponent();
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        // Narrower than this, the figures would be cut off.
        MinWidth = Math.Min(Math.Max(460, 290 * TextSize.Scale), SystemParameters.WorkArea.Width);
        Width = Math.Min(720 * TextSize.Scale, SystemParameters.WorkArea.Width);
        Height = Math.Min(760 * TextSize.Scale, SystemParameters.WorkArea.Height);
        Loaded += async (_, _) => await model.CountAsync();
        Activated += async (_, _) => await model.LookAgainAsync();
        SizeChanged += (_, _) => IsNarrow = ActualWidth / TextSize.Scale < 520;
        // Windows tells a screen reader only when asked to.
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(TokensModel.Problem) && model.Problem.Length > 0)
                (UIElementAutomationPeer.FromElement(ProblemText) ?? UIElementAutomationPeer.CreatePeerForElement(ProblemText))
                    .RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        };
        Closed += (_, _) => model.Close();
    }

    /// The figures of a line go under its name when there isn't room beside it.
    public bool IsNarrow { get => (bool)GetValue(IsNarrowProperty); set => SetValue(IsNarrowProperty, value); }

    private async void Count(object sender, RoutedEventArgs e) => await model.CountAsync();
    private void CloseWindow(object sender, RoutedEventArgs e) => Close();

    private async void CountAgain(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "Forget the counts and make them again from the chats still on this PC?\n\n"
            + "Claude Code deletes old chats after a while. Chats that are gone can’t be counted again, so older totals may drop.",
            "Start over", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) == MessageBoxResult.OK) await model.CountAsync(again: true);
    }

    private async void Export(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog { FileName = $"omnigraft-tokens-{DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)}.csv", Filter = "Spreadsheet file (*.csv)|*.csv", DefaultExt = ".csv" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var text = await model.ExportAsync();
            // Excel reads letters outside English only with the mark at the start.
            await System.IO.File.WriteAllTextAsync(dialog.FileName, text, new UTF8Encoding(true));
        }
        catch (Exception problem) when (problem is System.IO.IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, Problem.Describe(problem, "The file couldn’t be saved."), "OmniGraft", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
