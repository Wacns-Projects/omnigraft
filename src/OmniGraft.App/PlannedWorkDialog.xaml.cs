using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Plans a prompt for an account, or changes one.</summary>
internal partial class PlannedWorkDialog : Window
{
    private readonly MainModel model;
    private readonly PlannedWork? before;
    private readonly object begun;

    public PlannedWorkDialog(Window? owner, MainModel model, PlannedWork? before)
    {
        (this.model, this.before) = (model, before);
        InitializeComponent();
        Languages.Dress(this);
        Owner = owner;
        Title = before is null ? Phrase.Of("New planned task") : Phrase.Of("Edit planned task");
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(540 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        SizeChanged += (_, _) => OnScreen.Keep(this);
        var accounts = model.AllRows.Where(r => !r.Account.LimitsOnly).ToList();
        AccountChoice.ItemsSource = accounts;
        AccountChoice.SelectedItem = before is null ? accounts.FirstOrDefault() : accounts.FirstOrDefault(r => MainModel.LinkTo(r) == before.Account);
        RepeatChoice.ItemsSource = new Choice<Repeats>[] { new(Repeats.Once, Phrase.Of("Only once")), new(Repeats.Daily, Phrase.Of("Every day")), new(Repeats.Workdays, Phrase.Of("Monday to Friday")), new(Repeats.Weekly, Phrase.Of("Every week")) };
        MinutesChoice.ItemsSource = new[] { 10, 30, 60, 120, PlannedWork.MostMinutes }.Append(before?.Minutes ?? 30).Distinct().Order().Select(m => new Choice<int>(m, Phrase.Of($"{Numbers.Count(m)} minutes"))).ToList();
        var soon = model.TimeNow.ToLocalTime().DateTime.AddHours(1);
        var at = before?.At ?? soon.Date.AddHours(soon.Hour);
        (PromptBox.Text, NameBox.Text, FolderBox.Text) = (before?.Prompt ?? "", before?.Name ?? "", before?.Folder ?? "");
        (RepeatChoice.SelectedValue, MinutesChoice.SelectedValue, DayPicker.SelectedDate, TimeBox.Text) = (before?.Repeats ?? Repeats.Once, before?.Minutes ?? 30, at.Date, ClockTime.Text(TimeOnly.FromDateTime(at)));
        ChangeSwitch.IsChecked = before?.MayChange ?? false;
        begun = Boxes;
        // What was typed stays under a cover.
        Closing += (_, e) => e.Cancel |= Covered.IsHiding(this) && (!Accept.IsEnabled || !Equals(Boxes, begun));
        Loaded += (_, _) => PromptBox.Focus();
    }

    private object Boxes => (PromptBox.Text, NameBox.Text, FolderBox.Text, TimeBox.Text, AccountChoice.SelectedItem, (RepeatChoice.SelectedValue, MinutesChoice.SelectedValue, DayPicker.SelectedDate, ChangeSwitch.IsChecked));

    private void AccountChosen(object sender, SelectionChangedEventArgs e) =>
        ChangeLine.Note = (AccountChoice.SelectedItem as AccountRow)?.Account.Provider switch
        {
            Provider.Kimi => Phrase.Of("Kimi needs this without a window, and then also runs commands without asking"),
            Provider.ChatGpt => Phrase.Of("Also runs commands, inside the sandbox of Codex. Otherwise it only reads"),
            _ => Phrase.Of("Otherwise it only reads. What your own rules in the app allow stays allowed"),
        };

    private void ChooseFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Phrase.Of("Folder for the agent") };
        if (dialog.ShowDialog(this) == true) FolderBox.Text = dialog.FolderName;
    }

    /// What was typed, or null after saying what is wrong with it.
    private PlannedWork? Read()
    {
        if (AccountChoice.SelectedItem is not AccountRow row) return Refuse(Phrase.Of("Choose an account."), AccountChoice);
        var (prompt, folder) = (PromptBox.Text.Trim(), FolderBox.Text.Trim());
        if (AgentRun.WhyNot(row.Account, prompt, ChangeSwitch.IsChecked == true) is { } why) return Refuse(why, prompt.Length == 0 ? PromptBox : ChangeSwitch);
        if (folder.Length == 0) return Refuse(Phrase.Of("Choose the folder that the agent works in."), FolderBox);
        if (StartFolder.Problem(folder) is { } wrong) return Refuse(wrong, FolderBox);
        if (DayPicker.SelectedDate is not { } day) return Refuse(Phrase.Of("Choose a day."), DayPicker);
        if (!TimeOnly.TryParse(TimeBox.Text, CultureInfo.CurrentCulture, out var time) && !TimeOnly.TryParse(TimeBox.Text, CultureInfo.InvariantCulture, out time))
            return Refuse(Phrase.Of($"Type a time such as {ClockTime.Text(new TimeOnly(9, 30))}."), TimeBox);
        return (before ?? new(Guid.NewGuid(), "", MainModel.LinkTo(row), folder, prompt, day, Repeats.Once)) with
        {
            Name = NameBox.Text.Trim(), Account = MainModel.LinkTo(row), Folder = folder, Prompt = prompt, At = day.Date + time.ToTimeSpan(),
            Repeats = (Repeats)RepeatChoice.SelectedValue, Minutes = (int)MinutesChoice.SelectedValue, MayChange = ChangeSwitch.IsChecked == true,
        };
    }

    private PlannedWork? Refuse(string why, UIElement where)
    {
        ProblemText.Text = why;
        MainWindow.Announce(ProblemText);
        where.Focus();
        return null;
    }

    private async void SaveClick(object sender, RoutedEventArgs e) => await SaveAsync();
    internal async Task SaveAsync()
    {
        if (!Accept.IsEnabled || Read() is not { } its || !RiskDialog.Accepts(this, model, Risk.Unattended)) return;
        Accept.IsEnabled = false;
        var problem = await model.Planned.SaveAsync(its);
        Accept.IsEnabled = true;
        if (problem is null) Close(); else Refuse(problem, TimeBox);
    }
}
