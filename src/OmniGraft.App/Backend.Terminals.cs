using System.Diagnostics;
using OmniGraft.Core;

namespace OmniGraft.App;

/// The terminals that are shown in OmniGraft.
internal partial interface IBackend
{
    /// What would run, after the same checks as for a terminal outside. Without an account, PowerShell in the person's own folder. Starts nothing.
    ProcessStartInfo TerminalPlan(Account? account, string? folder);
    ITerminalRun StartTerminal(ProcessStartInfo plan, int columns, int rows, Action<string> said);
    IReadOnlyList<SavedCommand> LoadCommands();
    void SaveCommands(IReadOnlyList<SavedCommand> list);
    /// Where WebView2 may keep what it needs to show them.
    string TerminalPageFolder { get; }
}

internal sealed partial class LiveBackend
{
    private SavedCommands CommandList { get; } = new(AccountStore.DefaultRoot);
    public ProcessStartInfo TerminalPlan(Account? account, string? folder) => account is null ? Terminals.PowerShell(Terminals.Find(), Opener.Home) : Opener.Plan(account, folder);
    public ITerminalRun StartTerminal(ProcessStartInfo plan, int columns, int rows, Action<string> said) => PseudoTerminal.Start(plan, columns, rows, said);
    public IReadOnlyList<SavedCommand> LoadCommands() => CommandList.Load();
    public void SaveCommands(IReadOnlyList<SavedCommand> list) => CommandList.Save(list);
    public string TerminalPageFolder => Path.Combine(AccountStore.DefaultRoot, TerminalPage.FolderName);
}

/// Nothing is started.
internal partial class DemoBackend
{
    private IReadOnlyList<SavedCommand> commands =
    [
        new(new("5d0c6c0e-3f0e-4c39-9f0b-6a0f0b8f1a01"), "", "git status"), new(new("5d0c6c0e-3f0e-4c39-9f0b-6a0f0b8f1a02"), "Run the tests", "npm test -- --watch"),
        new(new("5d0c6c0e-3f0e-4c39-9f0b-6a0f0b8f1a03"), "Changes of this week", "git log --since=\"1 week\" --oneline"),
    ];
    public ProcessStartInfo TerminalPlan(Account? account, string? folder) => new(account is null ? "" : "account");
    public ITerminalRun StartTerminal(ProcessStartInfo plan, int columns, int rows, Action<string> said) => new DemoTerminal(plan.FileName.Length > 0, said);
    public IReadOnlyList<SavedCommand> LoadCommands() { lock (gate) return commands; }
    public void SaveCommands(IReadOnlyList<SavedCommand> list) { lock (gate) commands = list; }
    public string TerminalPageFolder { get; } = Path.Combine(Path.GetTempPath(), "omnigraft-demo-terminal");
}

/// <summary>Looks like a terminal and runs nothing.</summary>
internal sealed class DemoTerminal : ITerminalRun
{
    private const string Esc = "\u001b";
    private readonly Action<string> said;
    private readonly TaskCompletionSource<int> ended = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public DemoTerminal(bool isOfAccount, Action<string> said)
    {
        this.said = said;
        said(isOfAccount
            ? $"{Esc}]0;Fix the checkout page{Esc}\\{Esc}[1;36m╭──────────────────────────────────╮\r\n│ {Esc}[0;1mWelcome back!{Esc}[1;36m                    │\r\n│ {Esc}[0mC:\\Projects\\shop{Esc}[1;36m                 │\r\n╰──────────────────────────────────╯{Esc}[0m\r\n\r\n> Fix the checkout page\r\n\r\n{Esc}[32m●{Esc}[0m The total was rounded twice. I changed\r\n  {Esc}[34mcheckout.ts{Esc}[0m and its tests pass.\r\n\r\n{Esc}[33m●{Esc}[0m Shall I look at the other pages too?\r\n\r\n> "
            : $"{Esc}[33mPS{Esc}[0m C:\\Projects\\shop> git status\r\nOn branch {Esc}[1mmain{Esc}[0m\r\nChanges not staged for commit:\r\n  {Esc}[31mmodified:   src/checkout.ts{Esc}[0m\r\n  {Esc}[31mmodified:   test/checkout.test.ts{Esc}[0m\r\n\r\n{Esc}[33mPS{Esc}[0m C:\\Projects\\shop> ");
    }

    public void Write(string typed) { if (typed.Contains('\r')) said($"\r\n{Phrase.Of("The demo runs nothing.")}\r\n> "); else if (!typed.Any(char.IsControl)) said(typed); }
    public void Resize(int columns, int rows) { }
    public void Acknowledge(int characters) { }
    public Task<int> Ended => ended.Task;
    public bool HasMore => false;
    public bool Has(int process) => false;
    public Task CloseAsync() { ended.TrySetResult(0); return ended.Task; }
}
