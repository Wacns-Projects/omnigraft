using System.ComponentModel;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using OmniGraft.Core;
using Forms = System.Windows.Forms;

namespace OmniGraft.App;

/// <summary>One limit of an account at a time, with all that is known about it.</summary>
internal partial class LimitWindow : Window
{
    private readonly MainModel model;
    private readonly AccountRow row;
    /// The service's name for the limit, which stays the same when its figures are read again.
    private string? chosen;
    private string asked = "";
    private IReadOnlyList<LimitReading> history = [];
    /// The reading after which the history was last looked up, and how often it was. An answer that was overtaken is dropped.
    private DateTimeOffset? lookedUp;
    private int lookups;
    private string historyProblem = "";
    /// In days. Null until the person chooses one.
    private int? period;

    /// Replaced by tests, which can't answer a dialog.
    internal Func<string, bool> Confirm { get; set; }
    internal Func<string?> ChooseFile { get; set; }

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
        Confirm = text => MessageBox.Show(this, text, "Clear history", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) == MessageBoxResult.OK;
        ChooseFile = () =>
        {
            var dialog = new Microsoft.Win32.SaveFileDialog { FileName = $"omnigraft-limits-{DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)}.csv", Filter = "Spreadsheet file (*.csv)|*.csv", DefaultExt = ".csv" };
            return dialog.ShowDialog(this) == true ? dialog.FileName : null;
        };
        PeriodBox.ItemsSource = LimitPast.Periods;
        chosen = limit ?? row.Chosen.ElementAtOrDefault(row.Limits.ToList().IndexOf(row.Tightest!)).Limit?.Name ?? row.Chosen.FirstOrDefault().Limit?.Name;
        ShowLimit();
        LookUp();
        asked = row.Asked;
        ShowStatus();
        model.UsageShown += UsageShown;
        row.PropertyChanged += RowChanged;
        Closed += (_, _) => { model.UsageShown -= UsageShown; row.PropertyChanged -= RowChanged; lookups++; };
        Loaded += (_, _) => { LimitBox.Focus(); KeepOnScreen(); };
        SizeChanged += (_, _) => KeepOnScreen();
    }

    /// The window grows downwards when it has more to show, so it moves up before its end leaves the screen.
    private void KeepOnScreen()
    {
        if (PresentationSource.FromVisual(this) is not HwndSource { CompositionTarget: { } target } source) return;
        var area = Forms.Screen.FromHandle(source.Handle).WorkingArea;
        var (start, end) = (target.TransformFromDevice.Transform(new Point(area.Left, area.Top)), target.TransformFromDevice.Transform(new Point(area.Right, area.Bottom)));
        MaxHeight = Math.Min(MaxHeight, end.Y - start.Y);
        if (Top + ActualHeight > end.Y) Top = Math.Max(start.Y, end.Y - ActualHeight);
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
        // Somebody else can have signed in since it was read, and theirs is still to come.
        history = history.Where(r => r.Source == row.Source && r.Who == row.WhosePast).ToList();
        var isListed = model.AllRows.Contains(row);
        (LimitBox.IsEnabled, RefreshButton.IsEnabled) = (isListed, isListed);
        var choices = row.Chosen.Select(l => KeyValuePair.Create(l.Limit.Name, Wording.Capital(l.Label))).DistinctBy(l => l.Key).ToList();
        // Only when they differ, as this would close the open box.
        if (LimitBox.ItemsSource is not List<KeyValuePair<string, string>> before || !before.SequenceEqual(choices)) LimitBox.ItemsSource = choices;
        LimitBox.SelectedValue = chosen;
        var shown = row.Chosen.FirstOrDefault(l => l.Limit.Name == chosen);
        var isGone = !isListed || shown.Limit is null;
        History.Visibility = isGone ? Visibility.Collapsed : Visibility.Visible;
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
        ShowHistory(shown.Limit!);
    }

    private void UsageShown()
    {
        ShowLimit();
        if (lookedUp == row.LastSuccess) return;
        HistoryStatus.Text = "";
        LookUp();
    }

    private async void LookUp()
    {
        var turn = ++lookups;
        lookedUp = row.LastSuccess;
        IReadOnlyList<LimitReading> found = [];
        var problem = "";
        try { found = await model.HistoryAsync(row); }
        catch (Exception e) { problem = Problem.Describe(e, "The history couldn’t be read."); }
        if (turn != lookups) return;
        (history, historyProblem) = (found, problem);
        ShowLimit();
    }

    private void ShowHistory(Limit limit)
    {
        var days = period ?? LimitPast.UsualDays(limit);
        PeriodBox.SelectedValue = days;
        var past = LimitPast.Of(history, limit.Name, days, model.Settings, model.Now);
        Past.Visibility = past.Readings.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Chart.Show(past.Readings, past.Resets, past.From, model.Now, model.Settings.ShowUsed);
        System.Windows.Automation.AutomationProperties.SetName(Chart, "Chart of past limits. " + past.Summary);
        ChartStart.Text = Wording.Capital(Wording.At(past.From, model.Now));
        Summary.Text = historyProblem.Length > 0 ? historyProblem : past.Summary;
        Whose.Visibility = history.Count > 0 && row.WhosePast is null ? Visibility.Visible : Visibility.Collapsed;
        ExportButton.IsEnabled = history.Count > 0;
        if (Spans.ItemsSource is not List<string> old || !old.SequenceEqual(past.Lines)) Spans.ItemsSource = past.Lines;
    }

    private void ChoosePeriod(object sender, SelectionChangedEventArgs e)
    {
        // The usual one for this limit is shown without being chosen.
        if (PeriodBox.SelectedValue is not int days || row.Chosen.FirstOrDefault(l => l.Limit.Name == chosen).Limit is not { } limit || days == (period ?? LimitPast.UsualDays(limit))) return;
        period = days;
        ShowHistory(limit);
        MainWindow.Announce(Summary);
    }

    private async void Export(object sender, RoutedEventArgs e)
    {
        var shown = history;
        if (ChooseFile() is not { } file) return;
        try
        {
            // Excel reads letters outside English only with the mark at the start.
            await System.IO.File.WriteAllTextAsync(file, LimitHistory.Csv(row.Account, shown), new UTF8Encoding(true));
            SayHistory("Saved.");
        }
        catch (Exception problem) when (problem is System.IO.IOException or UnauthorizedAccessException) { SayHistory(Problem.Describe(problem, "The file couldn’t be saved.")); }
    }

    private async void Clear(object sender, RoutedEventArgs e)
    {
        if (!Confirm($"Clear the history of {row.FullName}?\n\nThis erases the past readings of all its limits, whoever was signed in. It can’t be undone.")) return;
        var problem = await model.ClearHistoryAsync(row);
        SayHistory(problem ?? "History cleared.");
        LookUp();
    }

    private void SayHistory(string text)
    {
        HistoryStatus.Text = text;
        MainWindow.Announce(HistoryStatus);
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, (Action)HistoryStatus.BringIntoView);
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
