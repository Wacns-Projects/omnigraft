using OmniGraft.App;
using OmniGraft.Core;

namespace OmniGraft.AppTests;

internal sealed partial class FakeBackend
{
    public bool StartIsBlocked { get; set; }
    public List<string> Shown { get; } = [];
    public Exception? ShowProblem { get; set; }
    private void Note(string what) { if (ShowProblem is { } e) throw e; Shown.Add(what); }
    public void ShowStartupApps() => Note("startup apps");
    public bool CanTakeClaudeLinks { get; set; } = true;
    public bool TakesClaudeLinks { get; set { if (ShowProblem is { } e) throw e; field = value; } }
    public bool? HasClaudeLinks { get; set; } = false;
    public bool MayOfferClaudeLinks { get; set; }
    public void AskForClaudeLinks() => Note("question");
    public void ShowDefaultApps() => Note("default apps");
    public void OpenPage(string page) => Note(page);
    public bool FromSetup { get; set; } = true;
    public Func<Checkup> Checking { get; set; } = () => new([], "", false, null, 0, null);
    public Checkup CheckUp() => Checking();
    public List<OwnKind> OwnDeleted { get; } = [];
    public Func<CleanResult> OwnCleaning { get; set; } = () => new(0, 0, []);
    public CleanResult DeleteOwn(IReadOnlyCollection<OwnKind> kinds) { OwnDeleted.AddRange(kinds); return OwnCleaning(); }
    /// What the health check finds. Nothing of this PC is looked at.
    public Func<Action<int>, CancellationToken, Task<HealthResult>> CheckingHealth { get; set; } = (_, _) => Task.FromResult(new HealthResult([], 8, 8));
    public Task<HealthResult> CheckHealthAsync(Action<int> done, Action<Exception> failed, CancellationToken cancel) => CheckingHealth(done, cancel);
    public void ShowHealthPlace(HealthPlace place, string? file) => Note(file is null ? $"{place}" : $"{place} {file}");
    public Func<Task<HealthFinding>> Testing { get; set; } = () => Task.FromResult(new HealthFinding(HealthLevel.Fine, "The internet connection works", "a.example answered."));
    public Task<HealthFinding> TestConnectionAsync(CancellationToken cancel) => Testing();
    public List<LogEntry> Logged { get; } = [];
    public void Log(LogEntry entry) { lock (Logged) Logged.Add(entry); }
    public int LogRound { get; set; }
    public void EndLog() { }
    public void ShowLogFolder() => Note("log");
    public List<string> LogLines { get; } = [];
    public IReadOnlyList<string> LastOfLog(int lines) => LogLines.TakeLast(lines).ToList();
}
