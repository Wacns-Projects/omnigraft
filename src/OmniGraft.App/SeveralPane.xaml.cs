using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Something to do with several accounts at once. It is done with those it fits, and its line says how many they are.</summary>
/// <param name="Key">Its group, by which SeveralWork keeps the answer.</param>
internal sealed record SeveralAction(string Key, string Icon, string Label, Func<AccountRow, bool> Fits, Action<IReadOnlyList<AccountRow>> Do)
{
    public bool IsLast { get; init; }
    /// Changes what is chosen, which can go on while something is done with those from before.
    public bool OnlyChooses { get; init; }
    /// Also offered for every open account while none is chosen.
    public bool IsForAllOpen { get; init; }
}

/// <summary>The same with the accounts it fits, ready to show.</summary>
internal sealed record SeveralLine(SeveralAction Action, IReadOnlyList<AccountRow> Rows, int Chosen, bool IsOn)
{
    private bool IsForSome => !Action.OnlyChooses && Chosen > 0 && Rows.Count != Chosen;
    public string Count => IsForSome ? Phrase.Of($"{Rows.Count} of {Chosen}") : Action.OnlyChooses || Chosen == 0 ? $"{Rows.Count}" : "";
    public string Spoken => Action.Label.TrimEnd('…') + Phrase.Comma + (IsForSome ? Phrase.Count(Rows.Count, $"1 account of {Chosen}", $"{Numbers.Count(Rows.Count):count} accounts of {Chosen}") : Phrase.Count(Rows.Count, $"1 account", $"{Numbers.Count(Rows.Count):count} accounts"));
}

internal sealed record SeveralGroup(string Name, IReadOnlyList<SeveralLine> Lines, string Answer)
{
    public override string ToString() => Name;
}

/// <summary>What can be done with the accounts that are chosen in the list, in the same groups as for one.</summary>
internal partial class SeveralPane : UserControl
{
    private string shown = "";
    private SeveralAction? held;

    public SeveralPane()
    {
        InitializeComponent();
        Languages.Dress(this);
    }

    public event Action? Leave;

    /// What the button that closes it does, which depends on the width of the page.
    public void SayLeave(string leave)
    {
        LeaveButton.ToolTip = $"{leave} (Esc)";
        AutomationProperties.SetName(LeaveButton, leave);
    }

    public void Show(string heading, string names, IReadOnlyList<SeveralGroup> groups)
    {
        (Heading.Text, Names.Text) = (heading, names);
        // Made again only when it says something else, or the keyboard would lose its place every minute.
        // The same words can also be about other accounts.
        var text = string.Join('\n', groups.SelectMany(g => g.Lines.Select(l => $"{l.Spoken}{l.IsOn}{string.Join(',', l.Rows.Select(RuntimeHelpers.GetHashCode))}").Prepend(g.Name).Append(g.Answer)));
        if (text == shown) return;
        shown = text;
        var host = Window.GetWindow(this);
        var at = host is null ? null : FocusManager.GetFocusedElement(host) as DependencyObject;
        if (at is Button { DataContext: SeveralLine line } button && IsAncestorOf(button)) held = line.Action;
        // The keyboard went elsewhere on its own while the buttons were off.
        else if (at is UIElement { IsVisible: true } && at is not Window && at != LeaveButton) held = null;
        Groups.ItemsSource = groups;
        if (held is null) return;
        UpdateLayout();
        // While it goes on, all are off, and the keyboard waits at the one that closes this.
        if (Buttons.FirstOrDefault(b => b.IsEnabled && ((SeveralLine)b.DataContext).Action == held) is { } same) { AppPage.GiveKeyboard(same); held = null; }
        else if (groups.Any(g => g.Lines.Any(l => !l.IsOn))) AppPage.GiveKeyboard(LeaveButton);
        else { TakeKeyboard(); held = null; }
    }

    internal IEnumerable<Button> Buttons => AccountsPage.Parts(this).OfType<Button>().Where(b => b.DataContext is SeveralLine);
    public void TakeKeyboard() => AppPage.GiveKeyboard(Buttons.FirstOrDefault(b => b.IsVisible && b.IsEnabled) ?? LeaveButton);

    /// Where this answer stands here.
    public TextBlock? Saying(string answer) => AccountsPage.Parts(this).OfType<TextBlock>().FirstOrDefault(t => t.IsVisible && t.Text == answer);

    /// The answer, on screen or not. There is one at a time.
    public TextBlock? Answer => AccountsPage.Parts(this).OfType<TextBlock>().FirstOrDefault(t => t.DataContext is SeveralGroup { Answer.Length: > 0 } && AutomationProperties.GetLiveSetting(t) != AutomationLiveSetting.Off);

    private void Do(object sender, RoutedEventArgs e)
    {
        var line = (SeveralLine)((FrameworkElement)sender).DataContext;
        line.Action.Do(line.Rows);
    }

    private void Close(object sender, RoutedEventArgs e) => Leave?.Invoke();
}
