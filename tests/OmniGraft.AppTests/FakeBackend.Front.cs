using OmniGraft.App;
using OmniGraft.Core;

namespace OmniGraft.AppTests;

internal sealed partial class FakeBackend
{
    /// The names of accounts by the windows of their apps.
    public Dictionary<nint, string> AppWindows { get; } = [];
    public int AskedInFront { get; private set; }
    public Exception? FrontProblem { get; set; }
    public Account? AccountOf(nint window, IReadOnlyList<Account> accounts)
    {
        AskedInFront++;
        if (FrontProblem is { } e) throw e;
        return AppWindows.TryGetValue(window, out var name) ? accounts.FirstOrDefault(a => a.Name == name) : null;
    }
}
