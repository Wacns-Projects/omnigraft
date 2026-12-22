using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace OmniGraft.App;

/// <summary>One limit of an account at a time, with all that is known about it.</summary>
internal partial class LimitWindow : Window
{
    private readonly MainModel model;
    private readonly AccountRow row;
    /// The service's name for the limit, which stays the same when its figures are read again.
    private string? chosen;
    private string asked = "";

    /// Starts with the limit named, or else with the one the account shows where it takes one line.
    public LimitWindow(Window? owner, MainModel model, AccountRow row, string? limit = null)
    {
        (this.model, this.row) = (model, row);
        InitializeComponent();
        Owner = owner;
        Title = "Limits of " + row.FullName;
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(460 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        chosen = limit ?? row.Chosen.ElementAtOrDefault(row.Limits.ToList().IndexOf(row.Tightest!)).Limit?.Name;
        ShowLimit();
        asked = row.Asked;
        ShowStatus();
        model.UsageShown += ShowLimit;
        row.PropertyChanged += RowChanged;
        Closed += (_, _) => { model.UsageShown -= ShowLimit; row.PropertyChanged -= RowChanged; };
        Loaded += (_, _) => LimitBox.Focus();
    }

    private void Choose(object sender, SelectionChangedEventArgs e)
    {
        // Nothing is selected for a moment while the choices change.
        if (LimitBox.SelectedValue is not string name || name == chosen) return;
        chosen = name;
        ShowLimit();
    }

    private void ShowLimit()
    {
        var isListed = model.AllRows.Contains(row);
        (LimitBox.IsEnabled, RefreshButton.IsEnabled) = (isListed, isListed);
        var choices = row.Chosen.Select(l => KeyValuePair.Create(l.Limit.Name, Wording.Capital(l.Label))).DistinctBy(l => l.Key).ToList();
        // Only when they differ, as this would close the open box.
        if (LimitBox.ItemsSource is not List<KeyValuePair<string, string>> before || !before.SequenceEqual(choices)) LimitBox.ItemsSource = choices;
        LimitBox.SelectedValue = chosen;
        var shown = row.Chosen.FirstOrDefault(l => l.Limit.Name == chosen);
        var isGone = !isListed || shown.Limit is null;
        (Known.Visibility, Gone.Visibility) = isGone ? (Visibility.Collapsed, Visibility.Visible) : (Visibility.Visible, Visibility.Collapsed);
        if (isGone)
        {
            var text = !isListed ? "This account is no longer in the list." : choices.Count > 0 ? "There are no figures for this limit now. Choose another one above." : "There are no figures for this account now.";
            if (Gone.Text == text) return;
            Gone.Text = text;
            MainWindow.Announce(Gone);
            return;
        }
        Gone.Text = "";
        // The reset has a line of its own below.
        Figure.Content = LimitRow.From(shown.Limit!, model.Settings, model.Now, row.LastSuccess, shown.Label) with { Resets = "" };
        var lines = LimitDetail.Lines(row, shown.Limit!, shown.Label, model.Settings, model.Now).ToList();
        // A screen reader would lose its place in lines that are made again.
        if (Lines.ItemsSource is not List<DetailLine> old || !old.SequenceEqual(lines)) Lines.ItemsSource = lines;
    }

    private void RowChanged(object? sender, PropertyChangedEventArgs e) => ShowStatus();

    /// How a refresh goes, or why there are no new figures.
    private void ShowStatus()
    {
        var text = row.Asked.Length > 0 ? row.Asked : row.UsageNote;
        // Only what the person waits for is read out, and not a reason that was there before.
        var answers = row.Asked.Length > 0 || asked == "Refreshing…";
        asked = row.Asked;
        if (Status.Text == text) return;
        Status.Text = text;
        if (!answers || text.Length == 0) return;
        MainWindow.Announce(Status);
        // A long reason takes more lines than there may be room for.
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, (Action)Status.BringIntoView);
    }

    private async void Refresh(object sender, RoutedEventArgs e) => await model.RefreshOneAsync(row);
}
