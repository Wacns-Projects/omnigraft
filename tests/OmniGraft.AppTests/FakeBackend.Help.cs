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
    public bool CanTakeLinks { get; set; } = true;
    public HashSet<LinkApp> LinksTaken { get; } = [];
    public HashSet<LinkApp> LinksChosen { get; } = [];
    public HashSet<LinkApp> MayOffer { get; } = [];
    public bool TakesLinks(LinkApp app) => LinksTaken.Contains(app);
    public void TakeLinks(LinkApp app, bool on) { if (ShowProblem is { } e) throw e; if (on) LinksTaken.Add(app); else LinksTaken.Remove(app); }
    public bool? HasLinks(LinkApp app) => LinksChosen.Contains(app);
    public bool MayOfferLinks(LinkApp app) => MayOffer.Contains(app);
    public void AskForLinks(LinkApp app) => Note(app == LinkApp.Claude ? "question" : "question about " + app);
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
    public void CloseLogins(IReadOnlyList<Account> accounts) { if (KeysProblem is { } e) throw e; Note($"closed {accounts.Count}"); }
    public List<RemovedKey> KeysOut { get; } = [];
    public Exception? KeysProblem { get; set; }
    public IReadOnlyList<RemovedKey> RemovedKeys() => [.. KeysOut];
    public void RemoveKeys(IReadOnlyList<string> names) { if (KeysProblem is { } e) throw e; KeysOut.AddRange(names.Select(n => new RemovedKey(n, AppTests.Now))); }
    public void PutKeyBack(string name, DateTimeOffset at) { if (KeysProblem is { } e) throw e; KeysOut.RemoveAll(k => k.Name == name && k.At == at); }
    public void ShowHealthPlace(HealthPlace place, string? file) => Note(file is null ? $"{place}" : $"{place} {file}");
    public Func<Task<HealthFinding>> Testing { get; set; } = () => Task.FromResult(new HealthFinding(HealthLevel.Fine, "The internet connection works", "a.example answered."));
    public Task<PublicAddress> LookUpAddressAsync(CancellationToken cancel) => Task.FromResult(new PublicAddress("203.0.113.7", "Germany", 94.4));
    public Task<HealthFinding> TestConnectionAsync(CancellationToken cancel) => Testing();
    public List<LogEntry> Logged { get; } = [];
    public void Log(LogEntry entry) { lock (Logged) Logged.Add(entry); }
    public int LogRound { get; set; }
    public void EndLog() { }
    public void ShowLogFolder() => Note("log");
    public List<string> LogLines { get; } = [];
    public IReadOnlyList<string> LastOfLog(int lines) => LogLines.TakeLast(lines).ToList();
}
