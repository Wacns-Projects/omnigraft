using System.Windows;
using System.Windows.Controls;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Makes an agent of the person's own, or changes one: who it is, then how it works.</summary>
internal partial class OwnAgentDialog : Window
{
    private readonly MainModel model;
    private readonly OwnAgent? before;
    private readonly object begun;

    public OwnAgentDialog(Window? owner, MainModel model, OwnAgent? before)
    {
        (this.model, this.before) = (model, before);
        InitializeComponent();
        Languages.Dress(this);
        Owner = owner;
        Title = before is null ? Phrase.Of("New agent") : Phrase.Of("Edit agent");
        Root.LayoutTransform = new System.Windows.Media.ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(540 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        SizeChanged += (_, _) => OnScreen.Keep(this);
        var homes = model.AllRows.Where(r => !r.Account.LimitsOnly).ToList();
        ThinkingChoice.ItemsSource = new Choice<string>[] { new("", Phrase.Of("The app’s own choice")), new("low", Phrase.Of("Little")), new("medium", Phrase.Of("Medium")), new("high", Phrase.Of("Much")) };
        MinutesChoice.ItemsSource = PlannedWorkDialog.MinutesWith(before?.Minutes);
        (NameBox.Text, RoleBox.Text, FolderBox.Text, ModelBox.Text) = (before?.Name ?? "", before?.Instructions ?? "", before?.Folder ?? "", before?.Model ?? "");
        (ThinkingChoice.SelectedValue, MinutesChoice.SelectedValue, ChangeSwitch.IsChecked, AssistantSwitch.IsChecked) = (before?.Thinking ?? "", before?.Minutes ?? 30, before?.MayChange ?? false, before?.IsAssistant ?? false);
        AccountChoice.ItemsSource = homes;
        AccountChoice.SelectedItem = before is null ? homes.FirstOrDefault() : homes.FirstOrDefault(r => MainModel.LinkTo(r) == before.Account);
        begun = Boxes;
        Closing += (_, e) => e.Cancel |= Covered.IsHiding(this) && (!Accept.IsEnabled || !Equals(Boxes, begun));
        Loaded += (_, _) => NameBox.Focus();
    }

    private object Boxes => (NameBox.Text, RoleBox.Text, FolderBox.Text, ModelBox.Text, AccountChoice.SelectedItem, (ThinkingChoice.SelectedValue, MinutesChoice.SelectedValue, ChangeSwitch.IsChecked, AssistantSwitch.IsChecked));

    private void AccountChosen(object sender, SelectionChangedEventArgs e)
    {
        var app = (AccountChoice.SelectedItem as AccountRow)?.Account.Provider;
        static Visibility When(bool its) => its ? Visibility.Visible : Visibility.Collapsed;
        (ModelLine.Visibility, ThinkingLine.Visibility) = (When(app is { } a && AgentRun.HasModel(a)), When(app is { } b && AgentRun.HasThinking(b)));
        ChangeLine.Note = PlannedWorkDialog.ChangeNote(app);
    }

    private void ChooseFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Phrase.Of("Folder for the agent") };
        if (dialog.ShowDialog(this) == true) FolderBox.Text = dialog.FolderName;
    }

    private OwnAgent? Read()
    {
        var (name, folder) = (NameBox.Text.Trim(), FolderBox.Text.Trim());
        if (name.Length == 0) return Refuse(Phrase.Of("Give it a name."), NameBox);
        if (model.Crew.AllAgents.Any(a => a.Id != before?.Id && a.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase))) return Refuse(Phrase.Of("Another agent of yours has this name."), NameBox);
        if (AccountChoice.SelectedItem is not AccountRow row) return Refuse(Phrase.Of("Choose an account."), AccountChoice);
        // Any text will do, as only the account and the permission count here.
        if (AgentRun.WhyNot(row.Account, "x", ChangeSwitch.IsChecked == true) is { } why) return Refuse(why, ChangeSwitch);
        if (folder.Length == 0) return Refuse(Phrase.Of("Choose the folder that the agent works in."), FolderBox);
        if (StartFolder.Problem(folder) is { } wrong) return Refuse(wrong, FolderBox);
        return (before ?? new(Guid.NewGuid(), name, MainModel.LinkTo(row), folder, "")) with
        {
            Name = name, Account = MainModel.LinkTo(row), Folder = folder, Instructions = RoleBox.Text.Trim(), MayChange = ChangeSwitch.IsChecked == true, Minutes = (int)MinutesChoice.SelectedValue, IsAssistant = AssistantSwitch.IsChecked == true,
            Model = AgentRun.HasModel(row.Account.Provider) ? ModelBox.Text.Trim() : "", Thinking = AgentRun.HasThinking(row.Account.Provider) ? (string)ThinkingChoice.SelectedValue : "",
        };
    }

    private OwnAgent? Refuse(string why, UIElement where)
    {
        ProblemText.Text = why;
        MainWindow.Announce(ProblemText);
        where.Focus();
        return null;
    }

    private async void SaveClick(object sender, RoutedEventArgs e) => await SaveAsync();
    internal async Task SaveAsync()
    {
        if (!Accept.IsEnabled || Read() is not { } its) return;
        Accept.IsEnabled = false;
        var problem = await model.Crew.SaveAgentAsync(its);
        Accept.IsEnabled = true;
        if (problem is null) Close(); else Refuse(problem, NameBox);
    }
}
