using System.Diagnostics;
using OmniGraft.App;
using OmniGraft.Core;

namespace OmniGraft.AppTests;

internal sealed class FakeTerminal(Action<string> said) : ITerminalRun
{
    private readonly TaskCompletionSource<int> ended = new();
    public List<string> Typed { get; } = [];
    public List<(int, int)> Sizes { get; } = [];
    public int Acknowledged { get; private set; }
    public bool IsClosed { get; private set; }
    public HashSet<int> Programs { get; } = [];
    public void Say(string text) => said(text);
    public void End(int code) => ended.TrySetResult(code);
    public void Write(string typed) => Typed.Add(typed);
    public void Resize(int columns, int rows) => Sizes.Add((columns, rows));
    public void Acknowledge(int characters) => Acknowledged += characters;
    public Task<int> Ended => ended.Task;
    public bool HasMore => Programs.Count > 0;
    public bool Has(int process) => Programs.Contains(process);
    public Task CloseAsync() { IsClosed = true; ended.TrySetResult(-1); return ended.Task; }
}

internal sealed partial class FakeBackend
{
    public Exception? PlanProblem { get; set; }
    public ProcessStartInfo TerminalPlan(Account? account, string? folder) => PlanProblem is { } problem ? throw problem : new(account?.Name ?? "shell") { WorkingDirectory = folder ?? "" };
    public List<(string Program, FakeTerminal Its)> Started { get; } = [];
    /// Another one than the made-up one.
    public Func<int, int, Action<string>, ITerminalRun>? RealTerminal { get; set; }
    public ITerminalRun StartTerminal(ProcessStartInfo plan, int columns, int rows, Action<string> said)
    {
        if (RealTerminal is { } real) return real(columns, rows, said);
        var its = new FakeTerminal(said);
        its.Resize(columns, rows);
        lock (Started) Started.Add((plan.FileName, its));
        return its;
    }
    public IReadOnlyList<SavedCommand> SavedLines { get; set; } = [];
    public IReadOnlyList<SavedCommand> LoadCommands() => SavedLines;
    public void SaveCommands(IReadOnlyList<SavedCommand> list) => SavedLines = list;
    public string TerminalPageFolder { get; set; } = "";
}
