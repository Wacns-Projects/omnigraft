using OmniGraft.App;
using OmniGraft.Core;

namespace OmniGraft.AppTests;

internal sealed partial class FakeBackend
{
    /// The real ones, in a folder that nobody made, unless a test gives another.
    public IBackups Backups { get => field ??= new Backups(new AccountStore(Path.Combine(Path.GetTempPath(), "omnigraft-no-such-folder"))); set; }
}
