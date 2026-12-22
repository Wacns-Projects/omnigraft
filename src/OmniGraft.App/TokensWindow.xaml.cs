using System.Text;
using System.Windows;
using System.Windows.Media;

namespace OmniGraft.App;

/// <summary>Tokens and their estimated price, from the records on this PC.</summary>
internal partial class TokensWindow : Window
{
    private readonly TokensModel model;

    public TokensWindow(TokensModel model)
    {
        DataContext = this.model = model;
        InitializeComponent();
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(720 * TextSize.Scale, SystemParameters.WorkArea.Width);
        Height = Math.Min(760 * TextSize.Scale, SystemParameters.WorkArea.Height);
        Loaded += async (_, _) => await model.CountAsync();
        Closed += (_, _) => model.Close();
    }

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
        var dialog = new Microsoft.Win32.SaveFileDialog { FileName = $"omnigraft-tokens-{DateTime.Now:yyyy-MM-dd}.csv", Filter = "Spreadsheet file (*.csv)|*.csv", DefaultExt = ".csv" };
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
