using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>One thing that can be copied, with its box.</summary>
internal sealed class ToolChoice(Tool tool, bool isChosen)
{
    public Tool Tool => tool;
    public bool IsChosen { get; set; } = isChosen;
    public string Name { get; } = HiddenNames.Own(tool.Name);
    public string Detail { get; } = string.Join(" · ", new[]
    {
        tool.Kind switch { ToolKind.Skill => Phrase.Of("Skill"), ToolKind.Command => Phrase.Of("Command"), ToolKind.Agent => Phrase.Of("Helper agent"), ToolKind.Hook => Phrase.Of("Hook"), _ => "" } is { Length: > 0 } kind ? kind : tool.IsOfApp ? Phrase.Of("Connected tool of the Claude app") : Phrase.Of("Connected tool"),
        tool.Hands.Count > 0 ? Phrase.Of($"with {string.Join(Phrase.Comma, tool.Hands)}") : tool.MayHoldKeys ? Phrase.Of("may have a key in it") : "",
    }.Where(s => s.Length > 0));
    public string Spoken => $"{Name}{Phrase.Comma}{Detail}";
}

/// <summary>Gives an account the connected tools and skills of another one that it lacks. Those that may have a key in them are ticked only by the person.</summary>
internal partial class CopyToolsDialog : Window
{
    private readonly ToolsModel model;
    private readonly Tool? only;
    private bool busy;

    /// With one tool, only that one is ticked.
    public CopyToolsDialog(Window? owner, ToolsModel model, AccountRow from, Tool? only)
    {
        (this.model, this.only) = (model, only);
        InitializeComponent();
        Languages.Dress(this);
        Owner = owner;
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(540 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        SizeChanged += (_, _) => OnScreen.Keep(this);
        FromBox.ItemsSource = model.CopySources;
        FromBox.SelectedItem = from;
        Refresh();
    }

    private IReadOnlyList<ToolChoice> Listed => Choices.ItemsSource as IReadOnlyList<ToolChoice> ?? [];

    private void FromChanged(object sender, SelectionChangedEventArgs e)
    {
        if (FromBox.SelectedItem is not AccountRow from) return;
        var (targets, was) = (model.CopyTargets(from), ToBox.SelectedItem);
        ToBox.ItemsSource = targets;
        ToBox.SelectedItem = targets.FirstOrDefault(t => t == was) ?? targets.FirstOrDefault(t => only is null ? model.Missing(from, t).Count > 0 : model.Missing(from, t).Contains(only)) ?? targets.FirstOrDefault();
        List();
    }
    private void ToChanged(object sender, SelectionChangedEventArgs e) { Status.Text = ""; List(); }

    private void List()
    {
        Choices.ItemsSource = FromBox.SelectedItem is AccountRow from && ToBox.SelectedItem is AccountRow to
            ? model.Missing(from, to).Select(t => new ToolChoice(t, only is null ? !t.MayHoldKeys : t == only)).ToList() : [];
        Refresh();
    }

    private void Refresh(object sender, RoutedEventArgs e) => Refresh();
    private void Refresh()
    {
        NothingText.Visibility = Listed.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        KeysNote.Visibility = Listed.Any(c => c.Tool.MayHoldKeys) ? Visibility.Visible : Visibility.Collapsed;
        Accept.IsEnabled = !busy && Listed.Any(c => c.IsChosen);
        FromBox.IsEnabled = ToBox.IsEnabled = Choices.IsEnabled = !busy;
    }

    private async void CopyClick(object sender, RoutedEventArgs e) => await CopyAsync();
    internal async Task CopyAsync()
    {
        if (busy || FromBox.SelectedItem is not AccountRow from || ToBox.SelectedItem is not AccountRow to) return;
        busy = true;
        Refresh();
        var answer = await model.CopyAsync([.. Listed.Where(c => c.IsChosen).Select(c => c.Tool)], from, to);
        busy = false;
        List();
        Status.Text = answer;
        MainWindow.Announce(Status);
        CloseButton.Focus();
    }
}
