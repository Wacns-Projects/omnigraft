using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Saved sets of tools, skills and commands: gives one to an account, saves a new one, or deletes one.</summary>
internal partial class ToolSetsDialog : Window
{
    private readonly ToolsModel model;
    private bool busy;
    /// Replaced by tests, which can't answer a dialog.
    internal Func<string, bool> Confirm { get; set; }

    public ToolSetsDialog(Window? owner, ToolsModel model)
    {
        this.model = model;
        InitializeComponent();
        Languages.Dress(this);
        Owner = owner;
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(600 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        SizeChanged += (_, _) => OnScreen.Keep(this);
        // What was typed and chosen stays under a cover.
        Closing += (_, e) => e.Cancel |= Covered.IsHiding(this) && (busy || NameBox.Text.Length > 0 || Listed.Any(c => c.IsChosen));
        Confirm = text => QuestionBox.Asks(this, text);
        NameBox.MaxLength = ToolSets.LongestName;
        ToBox.ItemsSource = model.Receivers(ToolKind.Skill);
        ToBox.SelectedIndex = 0;
        FromBox.ItemsSource = model.Keepers;
        FromBox.SelectedItem = model.Keepers.FirstOrDefault(r => Figures.KeyOf(r.Account) == model.Account) ?? model.Keepers.FirstOrDefault();
        Loaded += async (_, _) => await ReadAsync();
        Fit();
    }

    private ToolSet? Chosen => (SetsList.SelectedItem as ListLine<ToolSet>)?.Its;
    private IReadOnlyList<ToolChoice> Listed => Choices.ItemsSource as IReadOnlyList<ToolChoice> ?? [];

    internal async Task ReadAsync(string? choose = null, Provider? app = null)
    {
        var (sets, problem) = await model.Main.ToolSetsAsync();
        SetsList.ItemsSource = sets.Select(s => new ListLine<ToolSet>(s, HiddenNames.Own(s.Name), Providers.Label(s.App) + " · " + Phrase.Count(s.Parts.Count, $"1 thing", $"{Numbers.Count(s.Parts.Count):count} things"))).ToList();
        SetsList.SelectedIndex = sets.Count == 0 ? -1 : Math.Max(0, sets.ToList().FindIndex(s => (app is null || s.App == app) && s.Name.Equals(choose?.Trim(), StringComparison.OrdinalIgnoreCase)));
        if (problem.Length > 0) Status.Text = problem;
        Fit();
    }

    private void SetChosen(object sender, SelectionChangedEventArgs e)
    {
        PartsText.Text = Chosen is not { } its ? "" : string.Join("\n", its.Parts.GroupBy(p => p.Kind).OrderBy(g => g.Key).Select(g => $"{ToolRow.KindName(g.Key)}: {HiddenNames.Own(string.Join(Phrase.Comma, g.Select(p => p.Name)))}")
            .Concat(its.LeftOut.Count == 0 ? [] : [Phrase.Of($"Left out, as they may have a key in them: {HiddenNames.Own(string.Join(Phrase.Comma, its.LeftOut))}")]));
        Fit();
    }

    private void FromChanged(object sender, SelectionChangedEventArgs e)
    {
        if (FromBox.SelectedItem is AccountRow from) Choices.ItemsSource = model.Keepable(from).Select(t => new ToolChoice(t, false)).ToList();
        Fit();
    }

    private void Refresh(object sender, RoutedEventArgs e) => Fit();
    private void Fit()
    {
        (SetsPart.Visibility, NothingText.Visibility) = SetsList.Items.Count > 0 ? (Visibility.Visible, Visibility.Collapsed) : (Visibility.Collapsed, Visibility.Visible);
        GiveButton.IsEnabled = !busy && Chosen is not null && ToBox.SelectedItem is not null;
        DeleteButton.IsEnabled = !busy && Chosen is not null;
        SaveButton.IsEnabled = !busy && NameBox.Text.Trim().Length > 0 && Listed.Any(c => c.IsChosen);
        SetsList.IsEnabled = ToBox.IsEnabled = FromBox.IsEnabled = Choices.IsEnabled = NameBox.IsEnabled = !busy;
    }

    private async Task DoAsync(Func<Task<string>> work)
    {
        if (busy) return;
        busy = true;
        Fit();
        var answer = await work();
        busy = false;
        Status.Text = answer;
        Fit();
        MainWindow.Announce(Status);
    }

    private async void GiveClick(object sender, RoutedEventArgs e) => await GiveAsync();
    internal async Task GiveAsync() { if (Chosen is { } its && ToBox.SelectedItem is AccountRow to) await DoAsync(() => model.GiveAsync(its, to)); }

    private async void DeleteClick(object sender, RoutedEventArgs e) => await DeleteAsync();
    internal async Task DeleteAsync()
    {
        if (Chosen is not { } its || !Confirm(Phrase.Of($"Move the set “{HiddenNames.Own(its.Name)}” to the Recycle Bin? The accounts keep what they got from it."))) return;
        await DoAsync(async () =>
        {
            var problem = await model.Main.DropToolSetAsync(its);
            await ReadAsync();
            return problem ?? Phrase.Of("The set is in the Recycle Bin.");
        });
    }

    private async void SaveClick(object sender, RoutedEventArgs e) => await SaveAsync();
    internal async Task SaveAsync()
    {
        if (!SaveButton.IsEnabled || FromBox.SelectedItem is not AccountRow from) return;
        await DoAsync(async () =>
        {
            var (answer, worked) = await model.Main.KeepToolSetAsync(from, NameBox.Text, [.. Listed.Where(c => c.IsChosen).Select(c => c.Tool)]);
            if (!worked) return answer;
            await ReadAsync(NameBox.Text, from.Account.Provider);
            NameBox.Text = "";
            FromChanged(this, null!);
            return answer;
        });
    }
}
