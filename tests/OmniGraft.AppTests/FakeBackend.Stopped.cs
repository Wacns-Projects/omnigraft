using OmniGraft.Core;

namespace OmniGraft.AppTests;

internal sealed partial class FakeBackend
{
    public List<StoppedSession> CutOff { get; } = [];
    public Exception? StoppedProblem { get; set; }
    public int StoppedLooks { get; private set; }
    /// Why one isn't opened, or "".
    public Func<StoppedSession, string> Continuing { get; set; } = _ => "";
    public List<StoppedSession> Continued { get; } = [];
    public List<StoppedSession> NoLongerListed { get; } = [];
    public IReadOnlyList<StoppedSession> StoppedSessions(IReadOnlyList<Account> accounts, CancellationToken cancel) { StoppedLooks++; return StoppedProblem is { } e ? throw e : [.. CutOff]; }
    public IReadOnlyList<string> ContinueStopped(IReadOnlyList<StoppedSession> chosen, IReadOnlyList<Account> accounts) => [.. chosen.Select(s => { var why = Continuing(s); if (why.Length == 0) Continued.Add(s); return why; })];
    public void HideStopped(StoppedSession its) { NoLongerListed.Add(its); CutOff.RemoveAll(s => s.Mark == its.Mark); }
}
