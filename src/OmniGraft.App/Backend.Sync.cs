namespace OmniGraft.App;

internal partial interface IBackend { ISettingsSync Sync { get; } }

internal sealed partial class LiveBackend
{
    public ISettingsSync Sync => field ??= new WebSync(new(store), new(store.Root), new(store.Root, isNew: true));
}
