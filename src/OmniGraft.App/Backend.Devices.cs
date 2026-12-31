using OmniGraft.Core;

namespace OmniGraft.App;

/// The person's other computers and phones.
internal partial interface IBackend
{
    PcPlaces LoadPcs();
    void SavePcs(PcPlaces its);
    /// Writes the file of this PC into the shared folder, if there is one.
    void ShareUsage();
    PcUsage OwnUsage();
    Task<IReadOnlyList<PcAnswer>> ReadPcsAsync(CancellationToken cancel);
    IReadOnlyList<Phone> LoadPhones();
    void RemovePhone(Guid id);
    /// Added is told on another thread.
    void ServePhones(bool on, Action added);
    /// A link that adds one device, or null when this PC is in no private network.
    string? InvitePhone();
    void EndInvitation();
}

internal sealed partial class LiveBackend
{
    private OtherPcs Pcs { get; } = new(AccountStore.DefaultRoot);
    public PcPlaces LoadPcs() => Pcs.Load();
    public void SavePcs(PcPlaces its) => Pcs.Save(its);
    public void ShareUsage() => Pcs.Share();
    public PcUsage OwnUsage() => PcUsage.Of(AccountStore.DefaultRoot, DateTimeOffset.Now);
    public Task<IReadOnlyList<PcAnswer>> ReadPcsAsync(CancellationToken cancel) => Task.Run(() => Pcs.ReadAsync(cancel), cancel);

    private Phones PhoneList { get; } = new(AccountStore.DefaultRoot);
    private PhonePage? page;
    public IReadOnlyList<Phone> LoadPhones() => PhoneList.Load();
    public void RemovePhone(Guid id) => PhoneList.Change(all => [.. all.Where(p => p.Id != id)]);
    public void ServePhones(bool on, Action added)
    {
        page?.Dispose();
        page = null;
        if (!on) return;
        var its = new PhonePage(AccountStore.DefaultRoot, OwnUsage);
        its.Added += added;
        try { its.Listen(); } catch (GraftException) { its.Dispose(); throw; }
        page = its;
    }
    public string? InvitePhone() => page is not null && PhonePage.Addresses() is [var first, ..] ? page.Invite(first) : null;
    public void EndInvitation() => page?.EndInvitation();
}

/// Made up, and nothing is served.
internal partial class DemoBackend
{
    private PcPlaces pcs = new(@"D:\Cloud\OmniGraft", ["laptop", "server"]);
    private IReadOnlyList<Phone> phones = [new(Guid.NewGuid(), "iPhone", "", DateTimeOffset.Now.AddDays(-12), DateTimeOffset.Now.AddMinutes(-40))];
    public PcPlaces LoadPcs() => pcs;
    public void SavePcs(PcPlaces its) => pcs = its;
    public void ShareUsage() { }
    public PcUsage OwnUsage() => new("DESKTOP", DateTimeOffset.Now, [new("claude", "work", "Max", DateTimeOffset.Now, [new("5-hour", 62, DateTimeOffset.Now.AddHours(2))], 41_300_000, 38.4), new("chatgpt", "default", "Plus", DateTimeOffset.Now, [new("Weekly", 18, DateTimeOffset.Now.AddDays(2))], 9_200_000, 11.05)]);
    public Task<IReadOnlyList<PcAnswer>> ReadPcsAsync(CancellationToken cancel) => Task.FromResult<IReadOnlyList<PcAnswer>>(
    [
        new("laptop", new("LAPTOP", DateTimeOffset.Now.AddMinutes(-8), [new("claude", "work", "Max", DateTimeOffset.Now.AddMinutes(-9), [new("5-hour", 64, DateTimeOffset.Now.AddHours(2)), new("Weekly", 41, DateTimeOffset.Now.AddDays(3))], 12_800_000, 14.2)]), null),
        new("server", null, "ssh couldn’t connect. It has to work in a terminal without a password, with a key."),
    ]);
    public IReadOnlyList<Phone> LoadPhones() => phones;
    public void RemovePhone(Guid id) => phones = [.. phones.Where(p => p.Id != id)];
    public void ServePhones(bool on, Action added) { }
    public string? InvitePhone() => "http://192.168.1.20:41830/pair/MADEUPMADEUPMADEUPMADEUP";
    public void EndInvitation() { }
}
