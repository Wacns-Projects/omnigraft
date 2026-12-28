using OmniGraft.App;
using OmniGraft.Core;

namespace OmniGraft.AppTests;

internal sealed partial class FakeBackend
{
    public List<LeftProgram> StillRunning { get; } = [];
    public Exception? LeftProblem { get; set; }
    public Func<LeftProgram, LeftResult> StoppingLeft { get; set; } = _ => new(LeftEnd.Stopped);
    public List<LeftProgram> LeftStopped { get; } = [];
    public IReadOnlyList<LeftProgram> LeftPrograms(IReadOnlyList<Account> accounts) => LeftProblem is { } e ? throw e : [.. StillRunning];
    public LeftResult StopLeft(LeftProgram chosen, IReadOnlyList<Account> accounts)
    {
        LeftStopped.Add(chosen);
        var said = StoppingLeft(chosen);
        if (said.End is LeftEnd.Stopped or LeftEnd.Gone) StillRunning.RemoveAll(p => p.Id == chosen.Id);
        return said;
    }
}
