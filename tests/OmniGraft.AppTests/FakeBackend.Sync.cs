using OmniGraft.App;

namespace OmniGraft.AppTests;

internal sealed partial class FakeBackend
{
    /// Keeps nothing, unless a test gives another.
    public ISettingsSync Sync { get => field ??= new DemoBackend.DemoSync { IsMissing = true }; set; }
}
