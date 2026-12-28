using OmniGraft.App;
using OmniGraft.Core;

namespace OmniGraft.AppTests;

internal sealed partial class FakeBackend
{
    public Func<MadeFile, IReadOnlySet<string>, MadeLook> LookingAtMade { get; set; } = (_, _) => new(MadeState.Same);
    public Exception? MadeProblem { get; set; }
    /// What was asked of Windows, in order.
    public List<string> MadeAsked { get; } = [];

    public MadeLook LookAtMade(MadeFile file, IReadOnlySet<string> allowed) => LookingAtMade(file, allowed);
    public void OpenMade(MadeFile file, IReadOnlySet<string> allowed) => Asked("open", file);
    public void ShowMade(MadeFile file, IReadOnlySet<string> allowed) => Asked("show", file);
    private void Asked(string what, MadeFile file) { if (MadeProblem is { } e) throw e; lock (MadeAsked) MadeAsked.Add($"{what} {file.Name}"); }
}
