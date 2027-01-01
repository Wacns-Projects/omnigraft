using System.Windows;
using System.Windows.Controls;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A task for the board: what to do, who does it and where. Saved for later, or started at once.</summary>
internal partial class BoardCardDialog : Window
{
    private sealed record Who(string Name, AccountRow Home, OwnAgent? Agent);
    private readonly MainModel model;
    private BoardCard? before;
    private readonly object begun;

    public BoardCardDialog(Window? owner, MainModel model, BoardCard? before, OwnAgent? agent = null)
    {
        (this.model, this.before) = (model, before);
        InitializeComponent();
        Languages.Dress(this);
        Owner = owner;
        Title = before is null ? Phrase.Of("New task") : Phrase.Of("Edit task");
        Root.LayoutTransform = new System.Windows.Media.ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(540 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        SizeChanged += (_, _) => OnScreen.Keep(this);
        var homes = model.AllRows.Where(r => !r.Account.LimitsOnly).ToList();
        var all = model.Crew.AllAgents.Select(a => homes.FirstOrDefault(r => MainModel.LinkTo(r) == a.Account) is { } home ? new Who(Phrase.Of($"Your agent {HiddenNames.Own(a.Name)}"), home, a) : null).OfType<Who>().Concat(homes.Select(r => new Who(r.FullName, r, null))).ToList();
        MinutesChoice.ItemsSource = PlannedWorkDialog.MinutesWith(before?.Minutes);
        (PromptBox.Text, NameBox.Text, FolderBox.Text) = (before?.Text ?? "", before?.Title ?? "", before?.Folder ?? "");
        (MinutesChoice.SelectedValue, ChangeSwitch.IsChecked, CopySwitch.IsChecked) = (before?.Minutes ?? 30, before?.MayChange ?? false, before?.WantsCopy ?? false);
        // Its copy is there already.
        CopySwitch.IsEnabled = before?.Copy is null;
        WhoChoice.ItemsSource = all;
        var wanted = before?.Agent ?? agent?.Id;
        WhoChoice.SelectedItem = wanted is not null ? all.FirstOrDefault(w => w.Agent?.Id == wanted) : before is null ? all.FirstOrDefault(w => w.Agent is null) : all.FirstOrDefault(w => w.Agent is null && MainModel.LinkTo(w.Home) == before.Account);
        begun = Boxes;
        Closing += (_, e) => e.Cancel |= Covered.IsHiding(this) && (!Accept.IsEnabled || !Equals(Boxes, begun));
        Loaded += (_, _) => PromptBox.Focus();
    }

    private object Boxes => (PromptBox.Text, NameBox.Text, FolderBox.Text, WhoChoice.SelectedItem, MinutesChoice.SelectedValue, ChangeSwitch.IsChecked, CopySwitch.IsChecked);

    /// An own agent brings its folder, its freedom and its time along.
    private void WhoChosen(object sender, SelectionChangedEventArgs e)
    {
        var who = WhoChoice.SelectedItem as Who;
        foreach (var line in new UIElement[] { FolderLine, ChangeLine, MinutesLine }) line.Visibility = who?.Agent is null ? Visibility.Visible : Visibility.Collapsed;
        ChangeLine.Note = PlannedWorkDialog.ChangeNote(who?.Home.Account.Provider);
    }

    private void ChooseFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Phrase.Of("Folder for the agent") };
        if (dialog.ShowDialog(this) == true) FolderBox.Text = dialog.FolderName;
    }

    /// What was typed, or null after saying what is wrong with it.
    private BoardCard? Read()
    {
        if (WhoChoice.SelectedItem is not Who who) return Refuse(Phrase.Of("Choose who does it."), WhoChoice);
        var (text, folder, change) = (PromptBox.Text.Trim(), who.Agent?.Folder ?? FolderBox.Text.Trim(), who.Agent?.MayChange ?? ChangeSwitch.IsChecked == true);
        if (AgentRun.WhyNot(who.Home.Account, text, change) is { } why) return Refuse(why, PromptBox);
        if (folder.Length == 0) return Refuse(Phrase.Of("Choose the folder that the agent works in."), FolderBox);
        if (StartFolder.Problem(folder) is { } wrong) return Refuse(wrong, FolderBox);
        if (before is not null && CrewModel.WrongFolder(before, folder) is { } other) return Refuse(other, who.Agent is null ? FolderBox : WhoChoice);
        return (before ?? new(Guid.NewGuid(), "", text, MainModel.LinkTo(who.Home), folder)) with
        {
            Title = NameBox.Text.Trim(), Text = text, Account = MainModel.LinkTo(who.Home), Folder = folder, Agent = who.Agent?.Id, MayChange = change,
            Minutes = who.Agent?.Minutes ?? (int)MinutesChoice.SelectedValue, WantsCopy = CopySwitch.IsChecked == true,
        };
    }

    private BoardCard? Refuse(string why, UIElement where)
    {
        ProblemText.Text = why;
        MainWindow.Announce(ProblemText);
        where.Focus();
        return null;
    }

    private async void SaveClick(object sender, RoutedEventArgs e) => await SaveAsync(false);
    private async void StartClick(object sender, RoutedEventArgs e) => await SaveAsync(true);
    internal async Task SaveAsync(bool starts)
    {
        if (!Accept.IsEnabled || Read() is not { } its || starts && !RiskDialog.Accepts(this, model, Risk.Unattended)) return;
        Accept.IsEnabled = StartButton.IsEnabled = false;
        var problem = await model.Crew.SaveCardAsync(its);
        Accept.IsEnabled = StartButton.IsEnabled = true;
        if (problem is not null) { Refuse(problem, PromptBox); return; }
        // When it can't start, the next try is the same task.
        before = its;
        if (starts)
        {
            var run = model.Crew.StartAsync(its);
            // What is refused at once is said here. Everything else stands on the card.
            if (run.IsCompleted && await run is { } refused) { Refuse(refused, StartButton); return; }
        }
        if (IsVisible) DialogResult = true;
    }
}
