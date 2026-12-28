using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Shows the whole report about a problem before anything is done with it. The person copies it, saves it or takes it to GitHub.
/// The report has no names, so it stays open when they are hidden. Only what is said about a file is written anew.</summary>
internal partial class ReportDialog : Window, IWritesNames
{
    private readonly MainModel model;
    private ProblemReport? report;
    private Func<string> status = () => "", issue = () => "";

    /// Replaced by tests, which must leave the clipboard alone and can't answer a dialog.
    internal Action<string> Copy { get; set; } = Clipboard.SetText;
    internal Func<string?> AskForFile { get; set; }
    /// Until the report is there.
    internal Task Looked { get; }

    public ReportDialog(MainModel model)
    {
        this.model = model;
        InitializeComponent();
        Languages.Dress(this);
        ReportText.Text = Phrase.Of("Looking at this PC…");
        AskForFile = () => new Microsoft.Win32.SaveFileDialog { Title = Phrase.Of("Save the report"), Filter = Phrase.Of("Text file (*.txt)") + "|*.txt", DefaultExt = ".txt", FileName = $"omnigraft-report-{DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.txt" } is var dialog && dialog.ShowDialog(this) == true ? dialog.FileName : null;
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        OpenDialogs.Fit(this, 520);
        MaxHeight = SystemParameters.WorkArea.Height;
        Loaded += (_, _) => CloseButton.Focus();
        SizeChanged += (_, _) => OnScreen.Keep(this);
        model.NamesChanged += NamesChanged;
        Closed += (_, _) => model.NamesChanged -= NamesChanged;
        Looked = LookAsync();
    }

    private async Task LookAsync()
    {
        try { report = await model.ReportAsync(); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            ReportText.Text = "";
            Say(() => Problem.Describe(e, Phrase.Of("The report couldn’t be made.")));
            return;
        }
        ReportText.Text = report.Text;
        LogBox.IsEnabled = CopyButton.IsEnabled = SaveButton.IsEnabled = IssueButton.IsEnabled = true;
    }

    /// With what the person added. It is all in the box, so nothing is shared unseen.
    private string Whole => ReportText.Text.ReplaceLineEndings("\n");

    private async void LogChosen(object sender, RoutedEventArgs e)
    {
        Say(() => "");
        if (LogBox.IsChecked != true) { ReportText.Text = report!.Text; return; }
        IReadOnlyList<string> lines;
        try { lines = await model.LastOfLogAsync(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { LogBox.IsChecked = false; Say(() => Problem.Describe(ex, Phrase.Of("The log couldn’t be read."))); return; }
        // Taken back meanwhile.
        if (LogBox.IsChecked != true) return;
        if (lines.Count == 0) { LogBox.IsChecked = false; Say(() => Phrase.Of("The log is empty.")); return; }
        ReportText.Text = report!.WithLog(lines);
        Say(() => Phrase.Count(lines.Count, $"Added 1 line at the end of the report.", $"Added {Numbers.Count(lines.Count):count} lines at the end of the report."));
    }

    private void NamesChanged() => (Status.Text, IssueStatus.Text) = (status(), issue());

    private void Say(Func<string> text)
    {
        (status, issue) = (text, () => "");
        NamesChanged();
        if (Status.Text.Length == 0) return;
        // It can stand below its button where there is no room beside it, out of sight.
        UpdateLayout();
        Status.BringIntoView();
        MainWindow.Announce(Status);
    }

    /// Beside the button at the bottom, which is always in sight.
    private void SayIssue(Func<string> text)
    {
        (status, issue) = (() => "", text);
        NamesChanged();
        if (IssueStatus.Text.Length == 0) return;
        UpdateLayout();
        MainWindow.Announce(IssueStatus);
    }

    private void CopyReport(object sender, RoutedEventArgs e)
    {
        try { Copy(Whole); Say(() => Phrase.Of("Copied.")); }
        catch (ExternalException) { Say(() => Phrase.Of("Another program is using the clipboard. Try again.")); }
    }

    private void SaveReport(object sender, RoutedEventArgs e)
    {
        Say(() => "");
        if (AskForFile() is not { } file) return;
        try { File.WriteAllText(file, Whole.ReplaceLineEndings()); Say(() => Phrase.Of($"Saved as “{HiddenNames.Folder(Path.GetFileName(file))}”.")); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { Say(() => Problem.Describe(ex, Phrase.Of("The report couldn’t be saved."))); }
    }

    private async void OpenIssue(object sender, RoutedEventArgs e)
    {
        SayIssue(() => "");
        var (address, isWhole) = report!.IssueAddress(Updates.Project, Whole);
        var problem = await model.OpenPageAsync(address);
        SayIssue(() => problem.Length > 0 ? $"{HiddenNames.Said(problem, Phrase.Of("The page couldn’t be opened."))} {Phrase.Of($"Copy the report instead, and paste it into a new issue at {HelpBox.ProjectName}.")}"
            : Phrase.Of(isWhole ? "GitHub opens in your browser." : "GitHub opens in your browser. The report is too long to be filled in there, so copy it here and paste it into the form."));
    }
}
