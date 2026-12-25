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
    public void OpenPage(string page) => Note(page);
    public bool FromSetup { get; set; } = true;
    public Func<Checkup> Checking { get; set; } = () => new([], "", false, null, 0, null);
    public Checkup CheckUp() => Checking();
    public List<OwnKind> OwnDeleted { get; } = [];
    public Func<CleanResult> OwnCleaning { get; set; } = () => new(0, 0, []);
    public CleanResult DeleteOwn(IReadOnlyCollection<OwnKind> kinds) { OwnDeleted.AddRange(kinds); return OwnCleaning(); }
}
