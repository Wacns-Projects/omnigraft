using OmniGraft.Core;

namespace OmniGraft.App;

/// Prompts at a time the person chose.
internal sealed partial class MainModel
{
    public PlannedModel Planned => field ??= Watched(new PlannedModel(backend, now, () => AllRows, quitting.Token) { IsOurs = id => Crew.IsOurs(id) || Live.Tabs.Any(t => t.Session == id), Busy = () => Crew.Busy }, p => p.IsAtWork);

    /// Whether to show now that a planned task is over. Its text can say what the agent answered, so it isn't saved.
    public bool MayTellOfWork(string title, string text, Account home)
    {
        var muted = Mutes(home.Provider);
        var held = !muted && HoldsBack(title, text, keep: false, Place.Agents, home.Provider);
        Remember(new PastNotice(Guid.NewGuid(), now(), NoticeKind.Agent, title, "") { Held = muted ? HeldBy.Muted : held ? HeldBy.QuietHours : null, App = Providers.Key(home.Provider), Account = PastNotices.MarkOf(home) });
        if (!muted && !held) SendAgentToService(title, home);
        return !muted && !held;
    }

    /// Each call of an assistant looks it up in the file, so it counts at once.
    public bool ControlByPrograms { get => Settings.ControlByPrograms; set { if (Settings.ControlByPrograms != value) Choose(() => Settings.ControlByPrograms = value); } }
    public bool ChangesByPrograms { get => Settings.ChangesByPrograms; set { if (Settings.ChangesByPrograms != value) Choose(() => Settings.ChangesByPrograms = value); } }
    public bool MemoryForPrograms { get => Settings.MemoryForPrograms; set { if (Settings.MemoryForPrograms != value) Choose(() => Settings.MemoryForPrograms = value); } }

    public bool HasAccepted(Risk risk) => Settings.AcceptedRisks.Contains($"{risk}");
    public void Accept(Risk risk) { if (!HasAccepted(risk)) { Settings.AcceptedRisks = [.. Settings.AcceptedRisks, $"{risk}"]; SaveSettings(); } }
}
