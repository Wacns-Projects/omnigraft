using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>An account, and whether its permissions can be answered here, or for Claude, its sessions be written to.</summary>
internal sealed class AnswersLine(Account account, HookKind kind, MainModel model, Action<AnswersLine, bool> wished) : Observable
{
    private HookLook? look;
    private string answer = "";
    private bool busy;
    private int looks;

    public Account Account => account;
    public bool IsCodex => account.Provider == Provider.ChatGpt;
    public HookKind Kind => kind;
    /// The name is over the first one only.
    public bool IsFirst => kind == HookKind.Ask;
    /// The lines of one account make one card.
    public bool IsLast => IsCodex || !IsFirst;
    public Thickness Outside => new(0, IsFirst ? 8 : 0, 0, 0);
    public Thickness Inside => new(16, IsFirst ? 12 : 0, 16, IsLast ? 12 : 4);
    public string Label => IsFirst ? "Let me answer here" : "Let me write to its sessions here";
    public string Name => HiddenNames.Name(account);
    public string Spoken => IsFirst ? $"Let me answer {Whose} here" : $"Let me write to the sessions of {Name} here";
    /// The same name can be in both lists.
    private string Whose => IsCodex ? $"{Name} of Codex" : Name;
    public string RepairSpoken => $"Repair the entry of {Whose}{(IsFirst ? "" : " for messages")}";
    /// As it is in the file. Handled here and not on a click, as a screen reader can switch it without one.
    public bool IsOn
    {
        get => look?.State is HookState.On or HookState.Elsewhere;
        set { if (value != IsOn) wished(this, value); Changed(); }
    }
    public bool IsBusy => busy;
    public bool CanSwitch => !busy && look is not null and not { State: HookState.Unreadable } and not { State: HookState.Off, Blocked: not null };
    public bool CanRepair => !busy && look?.State == HookState.Elsewhere;
    /// What came of the last click, or how things are, beside the switch.
    public string State => busy ? "One moment…" : answer.Length > 0 ? answer : look switch
    {
        null => "Looking…",
        { State: HookState.Unreadable, Problem: var why } => why ?? "",
        { State: HookState.Elsewhere } => $"The entry was changed, or leads to a place where this OmniGraft isn’t, so nothing {(IsFirst ? "is asked here" : "can be sent")}.{(IsCodex ? " Once it is repaired, Codex will ask you to review it again." : "")}",
        { State: HookState.Off, Blocked: { } why } => $"This can’t be turned on. {why}",
        { State: HookState.On } when IsFirst && model.Asks.IsBlocked => $"On, but another program has taken the place where {(IsCodex ? "Codex" : "Claude Code")} would ask. Restart the PC.",
        { State: HookState.On } when IsCodex => OfCodex(look),
        { State: HookState.On, AllOff: true } => "On, but hooks are turned off in the settings of this account (disableAllHooks), so it does nothing.",
        { State: HookState.On } when !IsFirst => "On, for sessions that began after you turned it on.",
        { State: HookState.On } => $"On. {(Last.Length > 0 ? Last : "Nothing was asked since OmniGraft started.")}",
        _ => "",
    };
    private string Last => model.Asks.LastOf(account) is var (at, problem) ? $"Last asked {Wording.At(at, model.Now)}.{(problem.Length > 0 ? $" It wasn’t shown: {problem}" : "")}" : "";

    /// It is on, and still a few things can keep Codex from asking here.
    private string OfCodex(HookLook its)
    {
        const string InCodex = $"enter /hooks, open PermissionRequest and press t on “{HookFile.NameInCodex}”.";
        if (its.Blocked is { } why) return $"Added, but there is a problem. {why}";
        if (!model.ShowConversations) return "Added, but nothing is asked here while “Show conversations” is turned off in Settings, because OmniGraft then doesn’t look which session asks.";
        var said = its.Trust switch
        {
            HookTrust.NeedsReview => $"Added, but Codex skips it until you trust it. In Codex {InCodex}",
            HookTrust.SwitchedOff => $"Added, but it is switched off in Codex. There, enter /hooks, open PermissionRequest and press Space on “{HookFile.NameInCodex}”.",
            HookTrust.TrustedInProfile => $"On, but only in sessions with a profile of Codex in which you trusted it. For the others, start Codex without a profile, {InCodex}",
            HookTrust.Trusted => $"On.{(Last.Length > 0 ? "" : " Nothing was asked since OmniGraft started.")}",
            _ => "Added. OmniGraft can’t tell whether Codex trusts it.",
        };
        return string.Join(" ", new[] { said, Last, its.NeverAsks ? "Codex is set to never ask in this account, so nothing comes unless a session is started with another setting." : "" }.Where(t => t.Length > 0));
    }

    public async Task LookAsync()
    {
        if (busy) return;
        var mine = ++looks;
        var its = await model.HookOfAsync(account, kind);
        // Switched meanwhile, or nothing is new, which a screen reader needn't say again.
        if (mine != looks || its == look) return;
        (look, answer) = (its, "");
        Changed("");
    }
    public void Again() => Changed("");
    public override string ToString() => Spoken;

    public async Task SetAsync(bool on)
    {
        var before = look;
        (busy, answer, looks) = (true, "", looks + 1);
        Changed("");
        answer = await model.SetHookAsync(account, kind, on);
        look = await model.HookOfAsync(account, kind);
        if (IsCodex && look.State == HookState.Off && before?.State != HookState.Off && answer.Length == 0)
            answer = $"Off. Sessions that are open still call OmniGraft until a new conversation begins, and get no answer.{(before?.Trust == HookTrust.Trusted ? " Codex remembers that you trusted this entry." : "")}{(before?.IsFollowed == true ? " An entry of your own was behind it in the same group, and Codex will ask you to review that one again." : "")}";
        busy = false;
        Changed("");
    }
}

/// <summary>Turns answering outside Claude Code and Codex on and off for each account.</summary>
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
        Confirm = text => QuestionBox.Asks(this, text, Title);
        lines = model.AskAccounts.SelectMany(a => (a.Provider == Provider.ChatGpt ? new[] { HookKind.Ask } : [HookKind.Ask, HookKind.Say]).Select(k => new AnswersLine(a, k, model, (line, on) => Dispatcher.BeginInvoke(() => Switch(line, on))))).ToList();
        foreach (var (list, none, isCodex) in new[] { (List, NoClaude, false), (CodexList, NoCodex, true) })
            if (lines.Where(l => l.IsCodex == isCodex).ToList() is { Count: > 0 } its) list.ItemsSource = its; else none.Visibility = Visibility.Visible;
        // What asked here is trusted by now, and with Codex beside this window, nothing else would say so.
        void Came() { foreach (var line in lines) { line.Again(); if (line.IsCodex) _ = line.LookAsync(); } }
        model.Asks.Came += Came;
        Closed += (_, _) => model.Asks.Came -= Came;
        // What goes wrong would be said to nobody.
        Closing += (_, e) => e.Cancel |= Covered.IsHiding(this) && lines.Any(l => l.IsBusy);
        Loaded += async (_, _) => { CloseButton.Focus(); await LookAsync(); };
        // The person can have trusted an entry in Codex meanwhile.
        Activated += async (_, _) => { if (IsLoaded) await Task.WhenAll(lines.Where(l => l.IsCodex).Select(l => l.LookAsync())); };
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

    internal string Question(Account account, HookKind kind) => $"Add this entry to {HiddenNames.Folder(HookFile.FileOf(account))}?\n\n{model.HookLines(account, kind).Trim()}\n\n"
        + "A copy of the file as it is now is kept in OmniGraft’s folder until you turn this off.\n\n"
        + (IsCodex(account) ? $"Codex runs it only after you trust it: open Codex and choose Review hooks, or enter /hooks there, open PermissionRequest and press t on “{HookFile.NameInCodex}”. “Trust all” would also trust what other programs added.\n\n" : "")
        + (kind == HookKind.Ask ? "Commands you allow in the window run on this PC. Anybody who sees your screen can read what is asked."
            : "With every session of this account that opens in a terminal, a small program of OmniGraft then runs until the session ends (about 35 MB of memory). What you send, Claude may act on with the rights of that session.")
        + (!account.IsDefault ? "" : IsCodex(account) ? "\n\nThis is the usual folder of Codex, which the ChatGPT app shares. OmniGraft otherwise doesn’t change this file."
            : "\n\nThis is the usual profile of Claude Code, which OmniGraft otherwise never changes. Every session in it uses the entry, also those of the Claude apps of other accounts that share the folder.");
    private static bool IsCodex(Account account) => account.Provider == Provider.ChatGpt;

    private void StateChangedHere(object? sender, DataTransferEventArgs e)
    {
        // Not while the window opens, when every line says how it is.
        if (IsLoaded && sender is TextBlock { Text.Length: > 0, DataContext: AnswersLine { CanSwitch: true } } text) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => MainWindow.Announce(text));
    }
}
