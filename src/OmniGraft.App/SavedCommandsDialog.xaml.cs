using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>One saved command in the list.</summary>
internal sealed record SavedCommandRow(SavedCommand Its)
{
    public string Name => Its.Name;
    public string Text => Its.Text;
    private string Called => Its.Name.Length > 0 ? Its.Name : ChatModel.OneLine(Its.Text, 60);
    public string EditName => Phrase.Of($"Edit “{Called}”");
    public string RemoveName => Phrase.Of($"Remove “{Called}”");
    public string RemoveQuestion => Phrase.Of($"Remove the saved command “{Called}”?");
}

/// <summary>The lines that the person types often, to add, change and remove.</summary>
internal partial class SavedCommandsDialog : Window
{
    private readonly TerminalsModel model;
    private IReadOnlyList<SavedCommand> all = [];
    private SavedCommand? edited;
    private bool canSave;

    public SavedCommandsDialog(Window? owner, TerminalsModel model)
    {
        this.model = model;
        InitializeComponent();
        Languages.Dress(this);
        Owner = owner;
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(560 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        SizeChanged += (_, _) => OnScreen.Keep(this);
        Loaded += async (_, _) => await LoadAsync();
        // What was typed comes back with the names.
        Closing += (_, e) => e.Cancel |= Covered.IsHiding(this) && CommandBox.Text.Length + NameBox.Text.Length > 0;
        Edit(null);
    }

    internal async Task LoadAsync()
    {
        try { all = await model.CommandsAsync(); canSave = true; }
        catch (Exception e) when (e is not OutOfMemoryException) { ProblemText.Text = Problem.Describe(e, Phrase.Of("The saved commands couldn’t be read.")); }
        Show(all);
        CommandBox.Focus();
    }

    private void Show(IReadOnlyList<SavedCommand> list)
    {
        all = list;
        List.ItemsSource = list.Select(c => new SavedCommandRow(c)).ToList();
        EmptyText.Visibility = list.Count == 0 && canSave ? Visibility.Visible : Visibility.Collapsed;
        Typed(this, null);
    }

    private void Edit(SavedCommand? its)
    {
        edited = its;
        (CommandBox.Text, NameBox.Text) = (its?.Text ?? "", its?.Name ?? "");
        FormTitle.Text = its is null ? Phrase.Of("New command") : Phrase.Of("Change this command");
        SaveButton.Content = its is null ? Phrase.Of("Add", "a button") : Phrase.Of("Save", "a button");
        DropButton.Visibility = its is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Typed(object sender, TextChangedEventArgs? e) => SaveButton.IsEnabled = canSave && TerminalText.OneLine(CommandBox.Text).Length > 0;
    private void EditClick(object sender, RoutedEventArgs e) { Edit(((SavedCommandRow)((FrameworkElement)sender).DataContext).Its); CommandBox.Focus(); CommandBox.SelectAll(); }
    private void DropClick(object sender, RoutedEventArgs e) { Edit(null); CommandBox.Focus(); }

    private async void RemoveClick(object sender, RoutedEventArgs e)
    {
        var row = (SavedCommandRow)((FrameworkElement)sender).DataContext;
        if (!QuestionBox.Asks(this, row.RemoveQuestion, image: MessageBoxImage.Question)) return;
        if (await KeepAsync([.. all.Where(c => c.Id != row.Its.Id)]) && edited?.Id == row.Its.Id) Edit(null);
    }

    private async void SaveClick(object sender, RoutedEventArgs e) => await SaveAsync();
    internal async Task SaveAsync()
    {
        var made = new SavedCommand(edited?.Id ?? Guid.NewGuid(), TerminalText.OneLine(NameBox.Text), TerminalText.OneLine(CommandBox.Text));
        if (!await KeepAsync(edited is null ? [.. all, made] : [.. all.Select(c => c.Id == made.Id ? made : c)])) return;
        Edit(null);
        CommandBox.Focus();
    }

    private async Task<bool> KeepAsync(IReadOnlyList<SavedCommand> list)
    {
        SaveButton.IsEnabled = false;
        ProblemText.Text = await model.SaveCommandsAsync(list) ?? "";
        var isSaved = ProblemText.Text.Length == 0;
        Show(isSaved ? list : all);
        return isSaved;
    }
}
