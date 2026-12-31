using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>The settings and permission rules that Claude Code, Codex or Antigravity keeps for an account, as fields. Says where another file goes before them.</summary>
internal partial class CodeSettingsDialog : Window
{
    private readonly MainModel model;
    private readonly AccountRow row;
    private readonly List<(CodeSetting Setting, SettingLine Line, Control Box)> fields = [];
    private CodeSettingsRead? read;
    private string? project;
    private bool busy;
    /// The first reading.
    internal Task Ready { get; private set; } = Task.CompletedTask;

    /// Replaced by tests, which can't answer Windows' own dialog.
    internal Func<string?> AskFolder { get; set; } = () => new Microsoft.Win32.OpenFolderDialog { Title = Phrase.Of("Choose the folder of a project") } is var dialog && dialog.ShowDialog() == true ? dialog.FolderName : null;

    public CodeSettingsDialog(Window? owner, MainModel model, AccountRow row)
    {
        (this.model, this.row) = (model, row);
        InitializeComponent();
        Languages.Dress(this);
        Owner = owner;
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(600 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        SizeChanged += (_, _) => OnScreen.Keep(this);
        var app = Apps.ProgramName(row.Provider);
        Title = Phrase.Of($"{app} settings of {row.FullName}");
        Scope.Text = row.Provider == Provider.Antigravity ? Phrase.Of("What Antigravity reads from its own file for this account in the terminal. It counts from the next session. Its window has a switch of its own.")
            : Phrase.Of($"What {app} reads from its own file for this account, in the terminal and in the app. It counts from the next session.");
        foreach (var setting in CodeSettings.All(row.Provider)) AddField(setting);
        foreach (var card in new[] { AnswersCard, WorkCard, LookCard }) if (card.Items.Count == 0) card.Visibility = Visibility.Collapsed;
        // Nothing goes before the file of Antigravity that OmniGraft knows of.
        if (row.Provider == Provider.Antigravity) ProjectCard.Visibility = Visibility.Collapsed;
        ProjectCard.Note = row.Provider == Provider.Claude ? Phrase.Of("What your organisation sets for this PC goes before everything else. Then come the project’s settings.local.json, its settings.json, and last the settings here. Rules of all of them are added up.")
            : Phrase.Of("A project that you trust can have settings of its own, which go before those here.");
        RulesCard.Visibility = row.Provider == Provider.Claude ? Visibility.Visible : Visibility.Collapsed;
        PresetBox.ItemsSource = CodeSettings.Presets(row.Provider);
        // What was typed stays under a cover.
        Closing += (_, e) => e.Cancel |= Covered.IsHiding(this) && HasChanges;
        AllowBox.TextChanged += (_, _) => ShowCaution();
        Loaded += (_, _) => Ready = LoadAsync();
    }

    private void AddField(CodeSetting setting)
    {
        Control box = setting.Choices.Count > 0 ? new ComboBox { Style = (Style)FindResource("Choice"), DisplayMemberPath = "Value", SelectedValuePath = "Key" } : new TextBox { Width = 220, MaxLength = setting.IsNumber ? 6 : 200 };
        var line = new SettingLine { Text = setting.Words.Replace("_", "__"), Content = box };
        if (box is ComboBox choice && setting.Key is ("permissions.defaultMode" or CodeSettings.PaidCredits)) choice.SelectionChanged += (_, _) => ShowCaution();
        // Large text in a narrow window leaves less.
        if (box is TextBox) box.SetBinding(MaxWidthProperty, new System.Windows.Data.Binding(nameof(SettingLine.Room)) { Source = line });
        fields.Add((setting, line, box));
        (setting.Group switch { SettingGroup.Answers => AnswersCard, SettingGroup.Work => WorkCard, _ => LookCard }).Items.Add(line);
    }

    internal async Task LoadAsync()
    {
        try
        {
            Fill(await model.ReadCodeSettingsAsync(row, project));
            await ShowSetsAsync();
        }
        catch (Exception e) when (e is not OutOfMemoryException) { Say(Status, Problem.Describe(e, Phrase.Of("The settings couldn’t be read."))); }
    }

    private void Fill(CodeSettingsRead its)
    {
        read = its;
        Put(its.Values, its.Rules);
        ShowAbove();
        WhyNotText.Text = its.WhyNot ?? "";
        MistakesText.Text = string.Join("\n", its.Mistakes);
        MistakesText.Visibility = its.Mistakes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        var can = its.WhyNot is null;
        (Parts.IsEnabled, Accept.IsEnabled) = (true, can);
        // What can only be read is words to read and no pale boxes.
        foreach (var (_, line, box) in fields) line.Content = can ? box : Written(line, box);
        foreach (var rules in new[] { DenyBox, AskBox, AllowBox }) rules.IsReadOnly = !can;
        PresetLine.Visibility = can ? Visibility.Visible : Visibility.Collapsed;
        Accept.Visibility = its.WhyNot is null ? Visibility.Visible : Visibility.Collapsed;
        SetsCard.Visibility = Accept.Visibility;
    }

    private static TextBlock Written(SettingLine line, Control box)
    {
        var text = new TextBlock { Text = box is ComboBox { SelectedItem: Choice<string> its } ? its.Value : ValueOf(box), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        text.SetBinding(MaxWidthProperty, new System.Windows.Data.Binding(nameof(SettingLine.Room)) { Source = line });
        return text;
    }

    /// <param name="isSet">From a saved set, which never brings along or takes away what the window doesn't offer.</param>
    private void Put(IReadOnlyDictionary<string, string> values, PermissionRules rules, bool isSet = false)
    {
        foreach (var (setting, _, box) in fields)
        {
            var value = values.GetValueOrDefault(setting.Key, "");
            if (isSet && (!setting.Offers(value) || value.Length == 0 && !setting.Offers(ValueOf(box)))) continue;
            if (box is TextBox text) { text.Text = value; continue; }
            var choices = setting.Choices.Select(c => new Choice<string>(c.Key, c.Value)).Prepend(new("", Phrase.Of($"Not set: {setting.Usual}"))).ToList();
            // Something this window doesn't offer, which it must not lose either.
            if (choices.All(c => c.Key != value)) choices.Add(new(value, value));
            ((ComboBox)box).ItemsSource = choices;
            ((ComboBox)box).SelectedValue = value;
        }
        (DenyBox.Text, AskBox.Text, AllowBox.Text) = (Lines(rules.Deny), Lines(rules.Ask), Lines(rules.Allow));
        static string Lines(IReadOnlyList<string> rules) => string.Join(Environment.NewLine, rules);
    }

    private void ShowAbove()
    {
        foreach (var (setting, line, _) in fields)
            line.Note = read?.Above.GetValueOrDefault(setting.Key) is { } above ? Phrase.Of($"“{setting.Choices.FirstOrDefault(c => c.Key == above.Value).Value ?? above.Value}” counts instead, from {above.Where}") : setting.Choices.Count == 0 ? Phrase.Of($"Left empty: {setting.Usual}") : "";
    }

    /// Said before it is saved, and only where it lets the assistant do more than before.
    private void ShowCaution()
    {
        var (mode, more) = (read is { WhyNot: null } && Changed.GetValueOrDefault("permissions.defaultMode") == "acceptEdits", read is { WhyNot: null } && Rules.Allow.Except(read.Rules.Allow).Any());
        LooserText.Text = read is { WhyNot: null } && Changed.GetValueOrDefault(CodeSettings.PaidCredits) == "true" ? Phrase.Of("Once saved, it goes on after the limit of your plan and spends AI credits that you pay for. It doesn’t ask each time. Google doesn’t offer this for business accounts.")
            : mode && more ? Phrase.Of("Once saved, it changes files and does what the list “Without asking” says without asking you.") : mode ? Phrase.Of("Once saved, it changes files without asking you.")
            : more ? Phrase.Of("Once saved, it does what the list “Without asking” says without asking you.") : "";
        LooserText.Visibility = LooserText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static string ValueOf(Control box) => box is TextBox text ? text.Text.Trim() : ((ComboBox)box).SelectedValue as string ?? "";
    private static IReadOnlyList<string> RulesIn(TextBox box) => [.. box.Text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Distinct()];
    private PermissionRules Rules => new(RulesIn(AllowBox), RulesIn(AskBox), RulesIn(DenyBox));
    /// Only what is different from the file, so that nothing else in it is touched.
    private Dictionary<string, string> Changed => fields.Where(f => ValueOf(f.Box) != read!.Values.GetValueOrDefault(f.Setting.Key, "")).ToDictionary(f => f.Setting.Key, f => ValueOf(f.Box));
    private bool HasNewRules => read is not null && Rules is var now && !(now.Allow.SequenceEqual(read.Rules.Allow) && now.Ask.SequenceEqual(read.Rules.Ask) && now.Deny.SequenceEqual(read.Rules.Deny));
    private bool HasChanges => read is { WhyNot: null } && (Changed.Count > 0 || HasNewRules || SetNameBox.Text.Length > 0);

    private static void Say(TextBlock where, string text) { where.Text = text; MainWindow.Announce(where); }

    private void PresetChosen(object sender, SelectionChangedEventArgs e)
    {
        if (PresetBox.SelectedItem is not RulePreset its) return;
        var rules = CodeSettings.With(Rules, its.Rules);
        (DenyBox.Text, AskBox.Text, AllowBox.Text) = (string.Join(Environment.NewLine, rules.Deny), string.Join(Environment.NewLine, rules.Ask), string.Join(Environment.NewLine, rules.Allow));
    }

    private async void SaveClick(object sender, RoutedEventArgs e) => await SaveAsync();
    internal async Task SaveAsync()
    {
        if (busy || read is not { WhyNot: null }) return;
        var (changed, rules) = (Changed, HasNewRules ? Rules : null);
        if (changed.Count == 0 && rules is null) { Say(Status, Phrase.Of("Nothing was changed.")); return; }
        busy = true;
        Accept.IsEnabled = false;
        var problem = await model.SaveCodeSettingsAsync(row, changed, rules);
        if (problem is null) await LoadAsync();
        busy = false;
        Accept.IsEnabled = read is { WhyNot: null };
        Say(Status, problem ?? Phrase.Of("Saved. It counts from the next session."));
        if (problem is null) CloseButton.Focus();
    }

    private async void OpenFile(object sender, RoutedEventArgs e)
    {
        if (read is null) return;
        Say(FileText, await model.OpenCodeSettingsAsync(read.File) ?? "");
    }

    private async void ChooseProject(object sender, RoutedEventArgs e) { if (AskFolder() is { } its) await LookIntoAsync(its); }
    /// Only says what counts. What is typed stays.
    internal async Task LookIntoAsync(string folder)
    {
        try
        {
            read = await model.ReadCodeSettingsAsync(row, folder) is var its && read is { } before ? before with { Above = its.Above, Mistakes = its.Mistakes } : its;
            project = folder;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { Say(Status, Problem.Describe(e, Phrase.Of("The settings couldn’t be read."))); return; }
        ShowAbove();
        MistakesText.Text = string.Join("\n", read.Mistakes);
        MistakesText.Visibility = read.Mistakes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        var count = read.Above.Count;
        ProjectLine.NoteIsMessage = true;
        ProjectLine.Note = count == 0 ? Phrase.Of($"In {folder}, the settings here count.") : Phrase.Count(count, $"In {folder}, 1 setting comes from elsewhere. It says so beside it.", $"In {folder}, {Numbers.Count(count):count} settings come from elsewhere. It says so beside them.");
    }

    private async Task ShowSetsAsync(string? chosen = null)
    {
        var its = await model.SettingSetsAsync(row.Provider);
        filling = true;
        SetBox.ItemsSource = its;
        SetBox.SelectedItem = its.FirstOrDefault(s => s.Name == chosen);
        filling = false;
        SetLine.Visibility = its.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        DropButton.IsEnabled = SetBox.SelectedItem is not null;
    }

    private bool filling;
    private void SetChosen(object sender, SelectionChangedEventArgs e)
    {
        DropButton.IsEnabled = SetBox.SelectedItem is not null;
        if (filling || SetBox.SelectedItem is not SettingSet its) return;
        Put(its.Values, its.Rules, isSet: true);
        Say(SetText, Phrase.Of($"“{its.Name}” is filled in. It counts once you save."));
    }

    private void SetNamed(object sender, TextChangedEventArgs e) => KeepButton.IsEnabled = SetNameBox.Text.Trim().Length > 0;
    private async void KeepSet(object sender, RoutedEventArgs e) => await KeepSetAsync();
    internal async Task KeepSetAsync()
    {
        var name = SetNameBox.Text.Trim();
        if (name.Length == 0) return;
        var now = fields.Select(f => (f.Setting, Value: ValueOf(f.Box))).Where(f => f.Value.Length > 0).ToList();
        var its = new SettingSet(name, Providers.Key(row.Provider), now.Where(f => f.Setting.Offers(f.Value)).ToDictionary(f => f.Setting.Key, f => f.Value), Rules);
        var left = now.Where(f => !f.Setting.Offers(f.Value)).Select(f => f.Setting.Words).ToList();
        if (await model.KeepSettingSetAsync(its) is { } problem) { Say(SetText, problem); return; }
        SetNameBox.Text = "";
        await ShowSetsAsync(name);
        Say(SetText, left.Count == 0 ? Phrase.Of($"“{name}” is kept. Other accounts of this app can use it too.") : Phrase.Of($"“{name}” is kept without “{string.Join(Phrase.Comma, left)}”, whose value OmniGraft doesn’t set."));
    }

    private async void DropSet(object sender, RoutedEventArgs e) => await DropSetAsync();
    internal async Task DropSetAsync()
    {
        if (SetBox.SelectedItem is not SettingSet its) return;
        if (await model.DropSettingSetAsync(its) is { } problem) { Say(SetText, problem); return; }
        await ShowSetsAsync();
        // Its name stays there, so that a slip is mended with one click.
        SetNameBox.Text = its.Name;
        Say(SetText, Phrase.Of($"The set “{its.Name}” was deleted. The settings below stay as they are."));
    }
}
