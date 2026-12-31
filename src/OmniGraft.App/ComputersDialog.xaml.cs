using System.Windows;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// One account on one of the person's computers.
internal sealed record PcAccountRow(string Name, string Used, string Limits);

/// One of the person's computers, or a place where none could be read.
internal sealed record PcRow(string Name, string Used, string State, IReadOnlyList<PcAccountRow> Accounts)
{
    public static PcRow Of(PcUsage its, DateTimeOffset now, bool isHere) => new(isHere ? Phrase.Of($"{its.Pc} (this PC)") : its.Pc, UsedText(its.Accounts),
        isHere ? Phrase.Of("As OmniGraft last read and counted") : Phrase.Of($"As of {PlannedText.At(its.At, now)}"),
        [.. its.Accounts.Select(a => new PcAccountRow(NameOf(a), UsedText([a]), string.Join(Phrase.Comma, a.Limits.Select(l => Phrase.Of($"{l.Name}: {Numbers.Count((long)Math.Floor(l.Left))} % left")))))]);

    private static string NameOf(PcAccount its) => Providers.Parse(its.App) is var app && its.Name == Account.DefaultName ? Providers.Label(app) : $"{Providers.Label(app)}, {HiddenNames.Name(app, its.Name, null)}";

    public static string UsedText(IReadOnlyList<PcAccount> all) => all.Sum(a => a.Tokens) is > 0 and var tokens ? Phrase.Of($"{Wording.Tokens(tokens)} tokens, {Wording.Cost(all.Sum(a => a.Cost), new())}") : "";
}

/// <summary>What the person's computers used together, and where the others are.</summary>
internal partial class ComputersDialog : Window
{
    private readonly MainModel model;
    private object begun = ("", "");
    private bool isBusy;

    public ComputersDialog(Window? owner, MainModel model)
    {
        this.model = model;
        InitializeComponent();
        Languages.Dress(this);
        Owner = owner;
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(600 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        SizeChanged += (_, _) => OnScreen.Keep(this);
        // What was typed stays under a cover.
        Closing += (_, e) => e.Cancel |= Covered.IsHiding(this) && (isBusy || !Equals(Boxes, begun));
        Loaded += async (_, _) => await BeginAsync();
    }

    private object Boxes => (FolderBox.Text, HostsBox.Text);

    private async Task BeginAsync()
    {
        try
        {
            var its = await model.PcsAsync();
            (FolderBox.Text, HostsBox.Text) = (its.Folder, string.Join(Environment.NewLine, its.Hosts));
            begun = Boxes;
            Places.IsEnabled = SaveButton.IsEnabled = true;
        }
        catch (Exception e) { Say(Problem.Describe(e, Phrase.Of("Your other computers couldn’t be read."))); return; }
        await LookAsync();
    }

    private async Task LookAsync()
    {
        SumText.Text = Phrase.Of("Looking…");
        try
        {
            var own = await model.OwnUsageAsync();
            var others = await model.ReadPcsAsync();
            var now = model.TimeNow;
            var all = others.Where(o => o.Usage is not null).Select(o => o.Usage!).Prepend(own).ToList();
            List.ItemsSource = others.Select(o => o.Usage is { } its ? PcRow.Of(its, now, isHere: false) : new PcRow(o.Where, "", o.Problem ?? "", [])).Prepend(PcRow.Of(own, now, isHere: true)).ToList();
            var used = PcRow.UsedText([.. all.SelectMany(a => a.Accounts)]);
            SumText.Text = used.Length == 0 ? Phrase.Of("No tokens were counted in the last 30 days.")
                : Phrase.Count(all.Count, $"In the last 30 days on this PC: {used}", $"In the last 30 days on {Numbers.Count(all.Count):count} computers: {used}");
        }
        catch (Exception e) { SumText.Text = ""; Say(Problem.Describe(e, Phrase.Of("Your computers couldn’t be read."))); }
    }

    private void Browse(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Phrase.Of("Choose the folder that your computers share") };
        if (dialog.ShowDialog(this) == true) FolderBox.Text = dialog.FolderName;
    }

    private async void SaveClick(object sender, RoutedEventArgs e) => await SaveAsync();

    internal async Task SaveAsync()
    {
        if (isBusy) return;
        (isBusy, SaveButton.IsEnabled, ProblemText.Text) = (true, false, "");
        try
        {
            var hosts = HostsBox.Text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (await model.SavePcsAsync(new(FolderBox.Text.Trim().Trim('"'), hosts)) is { } problem) { Say(problem); return; }
            begun = Boxes;
            await LookAsync();
        }
        finally { (isBusy, SaveButton.IsEnabled) = (false, true); }
    }

    private void Say(string problem)
    {
        ProblemText.Text = problem;
        MainWindow.Announce(ProblemText);
    }
}
