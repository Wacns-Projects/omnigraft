using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>An account of Claude, and whether its permissions can be answered here, or its sessions be written to.</summary>
internal sealed class AnswersLine(Account account, HookKind kind, MainModel model, Action<AnswersLine, bool> wished) : Observable
{
    private HookLook? look;
    private string answer = "";
    private bool busy;

    public Account Account => account;
    public HookKind Kind => kind;
    /// The name is over the first one only.
    public bool IsFirst => kind == HookKind.Ask;
    public Thickness Space => new(0, IsFirst ? 16 : 6, 0, 0);
    public string Label => IsFirst ? "Let me answer here" : "Let me write to its sessions here";
    public string Name => account.IsDefault ? "Default" : account.Name;
    public string Spoken => IsFirst ? $"Let me answer {Name} here" : $"Let me write to the sessions of {Name} here";
    public string RepairSpoken => $"Repair the entry of {Name}{(IsFirst ? "" : " for messages")}";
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
        { State: HookState.Elsewhere } => $"The entry was changed, or leads to a place where this OmniGraft isn’t, so nothing {(IsFirst ? "is asked here" : "can be sent")}.",
        { State: HookState.On } when IsFirst && model.Asks.IsBlocked => "On, but another program has taken the place where Claude Code would ask. Restart the PC.",
        { State: HookState.On, AllOff: true } => "On, but hooks are turned off in the settings of this account (disableAllHooks), so it does nothing.",
        { State: HookState.On } when !IsFirst => "On, for sessions that began after you turned it on.",
        { State: HookState.On } => model.Asks.LastOf(account) is var (at, problem)
            ? $"On. Last asked {Wording.At(at, model.Now)}.{(problem.Length > 0 ? $" It wasn’t shown: {problem}" : "")}" : "On. Nothing was asked since OmniGraft started.",
        _ => "",
    };

    public async Task LookAsync() { look = await model.HookOfAsync(account, kind); Changed(""); }
    public void Again() => Changed("");
    public override string ToString() => Spoken;

    public async Task SetAsync(bool on)
    {
        (busy, answer) = (true, "");
        Changed("");
        answer = await model.SetHookAsync(account, kind, on);
        look = await model.HookOfAsync(account, kind);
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
        List.ItemsSource = lines = model.AskAccounts.SelectMany(a => new[] { HookKind.Ask, HookKind.Say }.Select(k => new AnswersLine(a, k, model, (line, on) => Dispatcher.BeginInvoke(() => Switch(line, on))))).ToList();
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
        if (!line.CanSwitch || on == line.IsOn || on && !Confirm(Question(line.Account, line.Kind))) return;
        await line.SetAsync(on);
    }

    private async void Repair(object sender, RoutedEventArgs e) => await ((AnswersLine)((FrameworkElement)sender).DataContext).SetAsync(true);

    internal string Question(Account account, HookKind kind) => $"Add this entry to {HookFile.FileOf(account)}?\n\n{model.HookLines(account, kind).Trim()}\n\n"
        + "A copy of the file as it is now is kept in OmniGraft’s folder until you turn this off.\n\n"
        + (kind == HookKind.Ask ? "Commands you allow in the window run on this PC. Anybody who sees your screen can read what is asked."
            : "With every session of this account that opens in a terminal, a small program of OmniGraft then runs until the session ends (about 35 MB of memory). What you send, Claude may act on with the rights of that session.")
        + (account.IsDefault ? "\n\nThis is the usual profile of Claude Code, which OmniGraft otherwise never changes. Every session in it uses the entry, also those of the Claude apps of other accounts that share the folder." : "");

    private void StateChangedHere(object? sender, DataTransferEventArgs e)
    {
        // Not while the window opens, when every line says how it is.
        if (IsLoaded && sender is TextBlock { Text.Length: > 0, DataContext: AnswersLine { CanSwitch: true } } text) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => MainWindow.Announce(text));
    }
}
