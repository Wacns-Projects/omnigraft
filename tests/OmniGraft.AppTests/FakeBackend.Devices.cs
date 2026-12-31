using OmniGraft.App;
using OmniGraft.Core;

namespace OmniGraft.AppTests;

internal sealed partial class FakeBackend
{
    public PcPlaces Pcs { get; set; } = new("", []);
    public IReadOnlyList<PcAnswer> PcAnswers { get; set; } = [];
    public PcUsage Own { get; set; } = new("DESKTOP", default, []);
    public Exception? PcProblem { get; set; }
    public int UsageShared { get; private set; }
    public PcPlaces LoadPcs() => PcProblem is { } e ? throw e : Pcs;
    public void SavePcs(PcPlaces its) { if (PcProblem is { } e) throw e; Pcs = its; }
    public void ShareUsage() => UsageShared++;
    public PcUsage OwnUsage() => Own;
    public Task<IReadOnlyList<PcAnswer>> ReadPcsAsync(CancellationToken cancel) => Task.FromResult(PcAnswers);

    public IReadOnlyList<Phone> PhoneList { get; set; } = [];
    public bool ServesPhones { get; private set; }
    public Action? PhoneAdded { get; private set; }
    public Exception? PhoneProblem { get; set; }
    public string? Invitation { get; set; } = "http://192.168.1.20:41830/pair/MADEUP";
    public IReadOnlyList<Phone> LoadPhones() => PhoneList;
    public void RemovePhone(Guid id) => PhoneList = [.. PhoneList.Where(p => p.Id != id)];
    public void ServePhones(bool on, Action added) { if (on && PhoneProblem is { } e) throw e; (ServesPhones, PhoneAdded) = (on, added); }
    public string? InvitePhone() => Invitation;
    public void EndInvitation() { }
}
