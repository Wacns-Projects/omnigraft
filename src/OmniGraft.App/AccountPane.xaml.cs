using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace OmniGraft.App;

/// <summary>All about one account, with everything that can be done with it in groups.</summary>
internal partial class AccountPane : UserControl
{
    private IReadOnlyList<AccountAction> actions = [];
    private AccountRow? row;
    private string shown = "";

    public AccountPane()
    {
        InitializeComponent();
        Languages.Dress(this);
    }

    public event Action? Leave;
    public event RoutedEventHandler? Opens;
    /// For an account that still runs an older version.
    public event Action<AccountRow>? Restarts;
    /// Whoever is signed in there now belongs there.
    public event Action<AccountRow>? Keeps;
    public event Action<AccountRow, string>? OpensPage;

    public void Show(AccountRow? row, IReadOnlyList<AccountAction> actions)
    {
        if (this.row is not null) this.row.PropertyChanged -= Changed;
        (DataContext, this.row, this.actions, shown) = (row, row, actions, "");
        if (row is null) return;
        row.PropertyChanged += Changed;
        PaneScroller.ScrollToTop();
        ShowActions();
    }

    private void Changed(object? sender, PropertyChangedEventArgs e) => ShowActions();

    private void ShowActions()
    {
        if (row is null) return;
        var groups = ActionGroup.Of(actions, row);
        // Made again only when it says something else, or the keyboard would lose its place every minute.
        var text = string.Join('\n', groups.SelectMany(g => g.Lines).Select(l => l.Spoken));
        if (text == shown) return;
        shown = text;
        var held = Window.GetWindow(this) is { } host && FocusManager.GetFocusedElement(host) is Button { DataContext: ActionLine line } button && IsAncestorOf(button) ? line.Action : null;
        LimitLines.ItemsSource = groups.FirstOrDefault(g => g.Key == SeveralWork.Limits)?.Lines;
        AccountLines.ItemsSource = groups.FirstOrDefault(g => g.Key == SeveralWork.Account)?.Lines;
        Others.ItemsSource = groups.Where(g => g.Key is not (SeveralWork.Limits or SeveralWork.Account)).ToList();
        if (held is null) return;
        // The button is made anew, or is gone, such as Quit after it was used.
        UpdateLayout();
        AppPage.GiveKeyboard(AccountsPage.Parts(this).OfType<Button>().FirstOrDefault(b => b.DataContext is ActionLine its && its.Action == held) ?? First);
    }

    private Button First => OpenButton is { IsVisible: true, IsEnabled: true } ? OpenButton : LeaveButton;
    public void TakeKeyboard() => AppPage.GiveKeyboard(First);

    /// Where this answer stands here.
    public TextBlock? Saying(string answer) => AccountsPage.Parts(this).OfType<TextBlock>().FirstOrDefault(t => t.IsVisible && t.Text == answer);

    private void Do(object sender, RoutedEventArgs e)
    {
        var line = (ActionLine)((FrameworkElement)sender).DataContext;
        line.Action.Do(line.Row);
    }

    private void Restart(object sender, RoutedEventArgs e) { if (row is not null) Restarts?.Invoke(row); }
    private void Keep(object sender, RoutedEventArgs e)
    {
        if (row is null) return;
        Keeps?.Invoke(row);
        // The button is gone with what it answers.
        TakeKeyboard();
    }
    private void OpenBlockPage(object sender, RoutedEventArgs e) { if (row?.Block is { } block) OpensPage?.Invoke(row, block.Page); }
    private void Open(object sender, RoutedEventArgs e) => Opens?.Invoke(this, e);
    private void Close(object sender, RoutedEventArgs e) => Leave?.Invoke();
}
