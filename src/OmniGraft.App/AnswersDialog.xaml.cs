using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>An account of Claude, and whether its permissions can be answered here.</summary>
internal sealed class AnswersLine(Account account, MainModel model, Action<AnswersLine, bool> wished) : Observable
{
    private HookLook? look;
    private string answer = "";
    private bool busy;

    public Account Account => account;
    public string Name => account.IsDefault ? "Default" : account.Name;
    public string Spoken => $"Let me answer {Name} here";
    public string RepairSpoken => $"Repair the entry of {Name}";
    /// As it is in the file. Handled here and not on a click, as a screen reader can switch it without one.
    public bool IsOn
    {
        get => look?.State is HookState.On or HookState.Elsewhere;
        set { if (value != IsOn) wished(this, value); Changed(); }
    }
    public bool CanSwitch => !busy && look is not null and not { State: HookState.Unreadable };
    public bool CanRepair => !busy && look?.State == HookState.Elsewhere;
    /// What came of the last click, or how things are, beside the switch.
    public string State => busy ? "One moment…" : answer.Length > 0 ? answer : look switch
    {
        null => "Looking…",
        { State: HookState.Unreadable, Problem: var why } => why ?? "",
        { State: HookState.Elsewhere } => "The entry was changed, or leads to a place where this OmniGraft isn’t, so nothing is asked here.",
        { State: HookState.On } when model.Asks.IsBlocked => "On, but another program has taken the place where Claude Code would ask. Restart the PC.",
        { State: HookState.On, AllOff: true } => "On, but hooks are turned off in the settings of this account (disableAllHooks), so nothing comes.",
        { State: HookState.On } => model.Asks.LastOf(account) is var (at, problem)
            ? $"On. Last asked {Wording.At(at, model.Now)}.{(problem.Length > 0 ? $" It wasn’t shown: {problem}" : "")}" : "On. Nothing was asked since OmniGraft started.",
        _ => "",
    };

    public async Task LookAsync() { look = await model.HookOfAsync(account); Changed(""); }
    public void Again() => Changed("");

    public async Task SetAsync(bool on)
    {
        (busy, answer) = (true, "");
        Changed("");
        answer = await model.SetHookAsync(account, on);
        look = await model.HookOfAsync(account);
        busy = false;
        Changed("");
    }
}

/// <summary>Turns answering outside Claude Code on and off for each account.</summary>
internal partial class AnswersDialog : Window
{
    private readonly MainModel model;
    private readonly List<AnswersLine> lines;

    /// Replaced by tests, which can't answer a dialog.
    internal Func<string, bool> Confirm { get; set; }

    public AnswersDialog(MainModel model)
    {
        this.model = model;
        InitializeComponent();
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(540 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        Confirm = text => MessageBox.Show(this, text, "Answer Claude Code here", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) == MessageBoxResult.OK;
        List.ItemsSource = lines = model.AskAccounts.Select(a => new AnswersLine(a, model, (line, on) => Dispatcher.BeginInvoke(() => Switch(line, on)))).ToList();
        if (lines.Count == 0) (Problem.Text, Problem.Visibility) = ("There is no account of Claude in the list.", Visibility.Visible);
        void Came() { foreach (var line in lines) line.Again(); }
        model.Asks.Came += Came;
        Closed += (_, _) => model.Asks.Came -= Came;
        Loaded += async (_, _) => { CloseButton.Focus(); await LookAsync(); };
    }

    internal async Task LookAsync()
    {
        await Task.WhenAll(lines.Select(l => l.LookAsync()));
        // Its settings may have been mended since OmniGraft started.
        await model.Asks.StartAsync();
        foreach (var line in lines) line.Again();
    }

    private async void Switch(AnswersLine line, bool on)
    {
        if (!line.CanSwitch || on == line.IsOn || on && !Confirm(Question(line.Account))) return;
        await line.SetAsync(on);
    }

    private async void Repair(object sender, RoutedEventArgs e) => await ((AnswersLine)((FrameworkElement)sender).DataContext).SetAsync(true);

    internal string Question(Account account) => $"Add this entry to {HookFile.FileOf(account)}?\n\n{model.HookLines(account).Trim()}\n\n"
        + "A copy of the file as it is now is kept in OmniGraft’s folder until you turn this off.\n\n"
        + "Commands you allow in the window run on this PC. Anybody who sees your screen can read what is asked."
        + (account.IsDefault ? "\n\nThis is the usual profile of Claude Code, which OmniGraft otherwise never changes. Every session in it uses the entry, also those of the Claude apps of other accounts that share the folder." : "");

    private void StateChangedHere(object? sender, DataTransferEventArgs e)
    {
        // Not while the window opens, when every line says how it is.
        if (IsLoaded && sender is TextBlock { Text.Length: > 0, DataContext: AnswersLine { CanSwitch: true } } text) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => MainWindow.Announce(text));
    }
}
