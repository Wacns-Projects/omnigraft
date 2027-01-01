using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A line of a list: its name, and below it what there is to know.</summary>
internal sealed record ListLine<T>(T Its, string Name, string Detail) { public override string ToString() => Detail.Length == 0 ? Name : $"{Name}{Phrase.Comma}{Detail}"; }

/// <summary>Finds skills in public repositories on GitHub and adds one, once all of its files were there to read.</summary>
internal partial class SkillFinderDialog : Window
{
    private const int LongestShown = 200_000;
    /// More would hold the window up.
    internal static string Beginning(string text) => text.Length <= LongestShown ? text : text[..LongestShown] + "\n\n" + Phrase.Of("The file goes on. Only its beginning is shown.");
    private readonly ToolsModel model;
    private readonly CancellationTokenSource closed = new();
    private FoundSkill? opened;
    private IReadOnlyList<SkillContent> files = [];
    private bool busy;

    public SkillFinderDialog(Window? owner, ToolsModel model)
    {
        this.model = model;
        InitializeComponent();
        Languages.Dress(this);
        Owner = owner;
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(600 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        SizeChanged += (_, _) => OnScreen.Keep(this);
        // What was typed and found stays under a cover.
        Closing += (_, e) => e.Cancel |= Covered.IsHiding(this) && (busy || WordsBox.Text.Length > 0);
        ToBox.ItemsSource = model.Receivers(ToolKind.Skill);
        ToBox.SelectedItem = ToBox.Items.Cast<AccountRow>().FirstOrDefault(r => Figures.KeyOf(r.Account) == model.Account) ?? ToBox.Items.Cast<AccountRow>().FirstOrDefault();
        Closed += (_, _) => closed.Cancel();
        Fit();
    }

    private void Fit()
    {
        static Visibility If(bool yes) => yes ? Visibility.Visible : Visibility.Collapsed;
        (PlacesPart.Visibility, SkillsPart.Visibility, FilesPart.Visibility, Caution.Visibility) = (If(PlacesList.Items.Count > 0), If(SkillsList.Items.Count > 0), If(opened is not null), If(opened is not null));
        WordsBox.IsEnabled = PlacesList.IsEnabled = SkillsList.IsEnabled = ToBox.IsEnabled = !busy;
        LookButton.IsEnabled = !busy && WordsBox.Text.Trim().Length > 0;
        OpenButton.IsEnabled = !busy && PlacesList.SelectedItem is not null;
        InsideButton.IsEnabled = !busy && SkillsList.SelectedItem is ListLine<FoundSkill> { Its.WhyNot: null };
        Accept.IsEnabled = !busy && opened is not null && ToBox.SelectedItem is not null;
        // Enter does what is next.
        (LookButton.IsDefault, Accept.IsDefault) = (opened is null, opened is not null);
    }
    private void WordsChanged(object sender, TextChangedEventArgs e) => Fit();
    private void PlaceChosen(object sender, SelectionChangedEventArgs e) => Fit();
    private void SkillChosen(object sender, SelectionChangedEventArgs e) { if (!ReferenceEquals((SkillsList.SelectedItem as ListLine<FoundSkill>)?.Its, opened)) CloseFiles(); Fit(); }
    /// What can be added is always what is shown.
    private void CloseFiles() => (opened, files, FilesList.ItemsSource, FileText.Text) = (null, [], null, "");

    private async Task DoAsync(string waiting, Func<Task<string>> work)
    {
        if (busy) return;
        (busy, Status.Text) = (true, waiting);
        Fit();
        var answer = await work();
        busy = false;
        if (closed.IsCancellationRequested) return;
        Status.Text = answer;
        Fit();
        if (answer.Length > 0) MainWindow.Announce(Status);
    }

    private async void LookClick(object sender, RoutedEventArgs e) => await LookAsync();
    internal async Task LookAsync()
    {
        var typed = WordsBox.Text.Trim();
        if (typed.Length == 0 || busy) return;
        PlacesList.ItemsSource = null;
        if (SkillSource.IsAddress(typed)) { await ListAsync(typed); return; }
        SkillsList.ItemsSource = null;
        CloseFiles();
        await DoAsync(Phrase.Of("Asking GitHub…"), async () =>
        {
            var (its, problem) = await model.Main.FindSkillsAsync(typed, closed.Token);
            if (its is null) return problem;
            PlacesList.ItemsSource = its.Select(p => new ListLine<SkillPlace>(p, p.Name, string.Join(" · ", new[] { p.About, Phrase.Count(p.Stars, $"1 star", $"{Numbers.Count(p.Stars):count} stars") }.Where(s => s.Length > 0)))).ToList();
            PlacesList.SelectedIndex = its.Count > 0 ? 0 : -1;
            return its.Count > 0 ? "" : Phrase.Of("GitHub found nothing for these words.");
        });
    }

    private async void OpenClick(object sender, RoutedEventArgs e) { if (PlacesList.SelectedItem is ListLine<SkillPlace> its) await ListAsync(its.Its.Name); }
    internal async Task ListAsync(string address)
    {
        SkillsList.ItemsSource = null;
        CloseFiles();
        await DoAsync(Phrase.Of("Asking GitHub…"), async () =>
        {
            var (its, problem) = await model.Main.ListSkillsAsync(address, closed.Token);
            if (its is null) return problem;
            SkillsHeading.Text = Phrase.Of($"Skills in {its.From.Label}");
            SkillsList.ItemsSource = its.Skills.Select(s => new ListLine<FoundSkill>(s, s.Name, s.WhyNot ?? About(s))).ToList();
            SkillsList.SelectedIndex = its.Skills.Count > 0 ? 0 : -1;
            return its.Skills.Count > 0 ? "" : Phrase.Of($"{its.From.Label} has no skills in it: there is no SKILL.md.");
        });
        static string About(FoundSkill s) => string.Join(" · ", new[] { s.Folder, Phrase.Count(s.Files.Count, $"1 file", $"{Numbers.Count(s.Files.Count):count} files"), StorageModel.Size(s.Size) }.Where(t => t.Length > 0));
    }

    private async void InsideClick(object sender, RoutedEventArgs e) => await ShowInsideAsync();
    internal async Task ShowInsideAsync()
    {
        if (SkillsList.SelectedItem is not ListLine<FoundSkill> { Its: { WhyNot: null } chosen }) return;
        await DoAsync(Phrase.Of("Downloading it to show you what is in it. Nothing is added yet."), async () =>
        {
            var (its, problem) = await model.Main.DownloadSkillAsync(chosen, closed.Token);
            if (its is null) return problem;
            (opened, files) = (chosen, its);
            FilesHeading.Text = Phrase.Of($"What is in {chosen.Name}");
            FilesList.ItemsSource = its.Select(f => new ListLine<SkillContent>(f, f.File.Name, f.MayRun ? StorageModel.Size(f.File.Size) + " · " + Phrase.Of("can run as a program") : StorageModel.Size(f.File.Size))).ToList();
            FilesList.SelectedIndex = 0;
            var programs = its.Count(f => f.MayRun);
            var trust = Phrase.Of("A skill tells the assistant what to do with your rights on this PC. Read it first, and add only what you trust.");
            Caution.Text = programs == 0 ? trust : Phrase.Count(programs, $"1 of its files can run as a program.", $"{Numbers.Count(programs):count} of its files can run as programs.") + " " + trust;
            return "";
        });
        if (opened is not null && IsActive) FilesList.Focus();
    }

    private void FileChosen(object sender, SelectionChangedEventArgs e)
    {
        if (FilesList.SelectedItem is not ListLine<SkillContent> { Its: var its }) return;
        var text = its.Text;
        FileText.Text = text is null ? Phrase.Of("This file isn’t a text, so it can’t be shown here.") : Beginning(text);
        FileText.ScrollToHome();
    }

    private async void AddClick(object sender, RoutedEventArgs e) => await AddAsync();
    internal async Task AddAsync()
    {
        if (opened is not { } its || ToBox.SelectedItem is not AccountRow to) return;
        var worked = false;
        await DoAsync("", async () => { (var answer, worked) = await model.AddSkillAsync(to, its, files); return answer; });
        if (!worked) return;
        CloseFiles();
        Fit();
        CloseButton.Focus();
    }
}
