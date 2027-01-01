using OmniGraft.Core;

namespace OmniGraft.App;

/// The person's other computers and phones.
internal sealed partial class MainModel
{
    public Task<PcPlaces> PcsAsync() => Task.Run(backend.LoadPcs);
    public Task<PcUsage> OwnUsageAsync() => Task.Run(backend.OwnUsage);
    public Task<IReadOnlyList<PcAnswer>> ReadPcsAsync() => backend.ReadPcsAsync(quitting.Token);
    public Task<string?> SavePcsAsync(PcPlaces its) => TryAsync(() => { backend.SavePcs(its); backend.ShareUsage(); }, Phrase.Of("Your other computers couldn’t be saved."));

    /// By itself, so nobody is told when a drive is away. The dialog says it.
    public async Task ShareUsageAsync()
    {
        foreach (var write in new[] { backend.ShareUsage, backend.WriteMetrics })
            try { await Task.Run(write); }
            catch (Exception e) when (e is not OutOfMemoryException) { Problem.Describe(e, ""); }
    }

    public bool PhonePage => Settings.PhonePage;
    /// What keeps the page from being shown, or "".
    public string PhoneProblem { get; private set; } = "";
    /// A device was added. On the thread of the window.
    public event Action? PhoneAdded;

    /// When OmniGraft starts.
    public Task StartPhonePageAsync() => Settings.PhonePage ? ServeAsync(true) : Task.CompletedTask;

    public async Task<string?> TurnPhonePageAsync(bool on)
    {
        if (await ServeAsync(on) is { } problem) return problem;
        if (Settings.PhonePage != on) Choose(() => Settings.PhonePage = on);
        return null;
    }

    private async Task<string?> ServeAsync(bool on)
    {
        var here = SynchronizationContext.Current;
        void Tell() { if (here is null) PhoneAdded?.Invoke(); else here.Post(_ => PhoneAdded?.Invoke(), null); }
        var problem = await TryAsync(() => backend.ServePhones(on, Tell), Phrase.Of("The page couldn’t be shown."));
        PhoneProblem = problem ?? "";
        return problem;
    }

    public Task<string?> InvitePhoneAsync() => Task.Run(backend.InvitePhone);
    public void EndInvitation() => backend.EndInvitation();
    public Task<IReadOnlyList<Phone>> PhonesAsync() => Task.Run(backend.LoadPhones);
    public Task<string?> RemovePhoneAsync(Phone its) => TryAsync(() => backend.RemovePhone(its.Id), Phrase.Of("The device couldn’t be removed."));
}
