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
        MinutesChoice.ItemsSource = MinutesWith(before?.Minutes);
        StartChoice.ItemsSource = new Choice<string>[] { new("", Phrase.Of("At a time")), new($"{WorkEvent.SessionDone}", Phrase.Of("After a session is finished")), new($"{WorkEvent.LimitFull}", Phrase.Of("When the limit is full again")), new($"{WorkEvent.FileChanged}", Phrase.Of("After a file changed")) };
        MostChoice.ItemsSource = new[] { 1, 3, 5, 10, 20 }.Append(before?.After?.MostPerDay ?? 5).Distinct().Order().Select(m => new Choice<int>(m, Phrase.Count(m, $"1 time", $"{Numbers.Count(m):count} times"))).ToList();
        (WhatBox.Text, MostChoice.SelectedValue) = (before?.After?.What ?? "", before?.After?.MostPerDay ?? 5);
        StartChoice.SelectedValue = before?.After is { } after ? $"{after.Event}" : "";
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

    private object Boxes => (PromptBox.Text, NameBox.Text, FolderBox.Text, TimeBox.Text, AccountChoice.SelectedItem, (RepeatChoice.SelectedValue, MinutesChoice.SelectedValue, DayPicker.SelectedDate, ChangeSwitch.IsChecked), (StartChoice.SelectedValue, WhatBox.Text, MostChoice.SelectedValue));

    private void AccountChosen(object sender, SelectionChangedEventArgs e) =>
        ChangeLine.Note = ChangeNote((AccountChoice.SelectedItem as AccountRow)?.Account.Provider);

    internal static IReadOnlyList<Choice<int>> MinutesWith(int? own) => [.. new[] { 10, 30, 60, 120, PlannedWork.MostMinutes }.Append(own ?? 30).Distinct().Order().Select(m => new Choice<int>(m, Phrase.Of($"{Numbers.Count(m)} minutes")))];

    internal static string ChangeNote(Provider? app) =>
        app switch
        {
            Provider.Kimi => Phrase.Of("Kimi needs this without a window, and then also runs commands without asking"),
            Provider.ChatGpt => Phrase.Of("Also runs commands, inside the sandbox of Codex. Otherwise it only reads"),
            _ => Phrase.Of("Otherwise it only reads. What your own rules in the app allow stays allowed"),
        };

    private WorkEvent? Event => Enum.TryParse<WorkEvent>(StartChoice.SelectedValue as string, out var its) ? its : null;

    private void StartChosen(object sender, SelectionChangedEventArgs e)
    {
        static Visibility When(bool its) => its ? Visibility.Visible : Visibility.Collapsed;
        var its = Event;
        foreach (var line in new UIElement[] { RepeatLine, DayLine, TimeLine }) line.Visibility = When(its is null);
        (WhatLine.Visibility, MostLine.Visibility) = (When(its is WorkEvent.SessionDone or WorkEvent.FileChanged), When(its is not null));
        WhatLine.Note = its == WorkEvent.FileChanged ? Phrase.Of("A file, or a folder whose own files count. Not one that the agent writes itself") : Phrase.Of("The folder of the session. Empty for any. Sessions that OmniGraft began don’t count");
    }

    private void ChooseWhat(object sender, RoutedEventArgs e)
    {
        if (Event == WorkEvent.SessionDone)
        {
            var folder = new Microsoft.Win32.OpenFolderDialog { Title = Phrase.Of("Folder of the session") };
            if (folder.ShowDialog(this) == true) WhatBox.Text = folder.FolderName;
            return;
        }
        var file = new Microsoft.Win32.OpenFileDialog { Title = Phrase.Of("File to watch") };
        if (file.ShowDialog(this) == true) WhatBox.Text = file.FileName;
    }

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
        if (Event is { } its)
        {
            var what = its == WorkEvent.LimitFull ? "" : WhatBox.Text.Trim();
            if (its == WorkEvent.FileChanged && what.Length == 0) return Refuse(Phrase.Of("Choose the file to watch."), WhatBox);
            if (what.Length > 0 && StartFolder.Problem(System.IO.File.Exists(what) ? System.IO.Path.GetDirectoryName(what)! : what) is { } lost) return Refuse(lost, WhatBox);
            // It would set itself off again and again.
            if (its == WorkEvent.FileChanged && ChangeSwitch.IsChecked == true && PlannedModel.Within(what, folder)) return Refuse(Phrase.Of("The agent could change what it waits for, and would begin again each time. Choose something outside its folder, or don’t let it change files."), WhatBox);
            return (before ?? new(Guid.NewGuid(), "", MainModel.LinkTo(row), folder, prompt, model.TimeNow.ToLocalTime().DateTime, Repeats.Once)) with
            {
                Name = NameBox.Text.Trim(), Account = MainModel.LinkTo(row), Folder = folder, Prompt = prompt, Minutes = (int)MinutesChoice.SelectedValue, MayChange = ChangeSwitch.IsChecked == true, Next = null,
                After = (before?.After ?? new(its, what)) with { Event = its, What = what, MostPerDay = (int)MostChoice.SelectedValue },
            };
        }
        if (DayPicker.SelectedDate is not { } day) return Refuse(Phrase.Of("Choose a day."), DayPicker);
        if (!TimeOnly.TryParse(TimeBox.Text, CultureInfo.CurrentCulture, out var time) && !TimeOnly.TryParse(TimeBox.Text, CultureInfo.InvariantCulture, out time))
            return Refuse(Phrase.Of($"Type a time such as {ClockTime.Text(new TimeOnly(9, 30))}."), TimeBox);
        return (before ?? new(Guid.NewGuid(), "", MainModel.LinkTo(row), folder, prompt, day, Repeats.Once)) with
        {
            Name = NameBox.Text.Trim(), Account = MainModel.LinkTo(row), Folder = folder, Prompt = prompt, At = day.Date + time.ToTimeSpan(),
            Repeats = (Repeats)RepeatChoice.SelectedValue, Minutes = (int)MinutesChoice.SelectedValue, MayChange = ChangeSwitch.IsChecked == true, After = null,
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
