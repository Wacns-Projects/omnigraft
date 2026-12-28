using OmniGraft.Core;

namespace OmniGraft.App;

internal partial class DemoBackend
{
    private List<PastNotice>? notices;
    /// Off for a picture of the empty list, which then stays empty.
    public bool HasNotices { get; set; } = true;
    /// For a picture of a list that leaves out all there is.
    public bool HasOnlyOldNotices { get; set; }

    public (IReadOnlyList<PastNotice> Notices, bool Whole, IReadOnlyList<Guid> LeftOut) LoadNotices(DateTimeOffset now)
    {
        lock (gate)
        {
            var all = notices ??= HasNotices ? Past(now) : [];
            bool IsOld(PastNotice notice) => now - notice.At >= TimeSpan.FromDays(PastNotices.KeptDays);
            return ([.. all.Where(n => !IsOld(n)).OrderByDescending(n => n.At)], true, [.. all.Where(IsOld).Select(n => n.Id)]);
        }
    }
    public void AddNotices(IReadOnlyList<PastNotice> added, DateTimeOffset now) { if (HasNotices && !HasOnlyOldNotices) lock (gate) (notices ??= Past(now)).AddRange(added); }
    public void RemoveNotices(IReadOnlySet<Guid> ids) { lock (gate) notices?.RemoveAll(n => ids.Contains(n.Id)); }

    private static string WeeklyLeft(int left) => Phrase.Of($"{Wording.LimitName("Weekly")} limit, {Wording.Within(left, false)}.");
    private static string Ready(string version) => Phrase.Of($"OmniGraft {version} is ready");
    private static string Spent() => Phrase.Of($"{Wording.Money(new(52.10m, "USD"))} of {Wording.Money(new(50, "USD"))}", "spent of a budget");

    private List<PastNotice> Past(DateTimeOffset now)
    {
        PastNotice Of(double hours, string kind, string title, string text, Provider? app = null, string? name = null, string? held = null, string? limit = null, double? resets = null) =>
            new(Guid.NewGuid(), now.AddHours(-hours), kind, title, text)
            {
                Held = held, App = app is { } its ? Providers.Key(its) : null, Limit = limit, Times = resets is { } left ? [new(nameof(HeldKind.Resets), now.AddHours(left))] : null,
                Account = name is null ? null : accounts.FirstOrDefault(a => a.Provider == app && (a.IsDefault ? "Default" : a.Name) == name) is { } account ? PastNotices.MarkOf(account) : "gone",
            };
        if (HasOnlyOldNotices) return [Of(24 * 31, NoticeKind.Update, Ready("0.7.0"), ""), Of(24 * 32, NoticeKind.Update, Ready("0.6.0"), "")];
        return
        [
            // The newest is the one that the demo itself tells at its start.
            Of(0.6, NoticeKind.Agent, Phrase.Of($"{Providers.Label(Provider.Claude)} waits for you"), "", Provider.Claude, "work"),
            Of(1.2, NoticeKind.Limit, Phrase.Of($"{Providers.Label(Provider.ChatGpt)} account can be used again"), WeeklyLeft(100), Provider.ChatGpt, "research", HeldBy.Muted, "Weekly"),
            Of(1.7, NoticeKind.Agent, Phrase.Of($"{Providers.Label(Provider.ChatGpt)} has finished"), "", Provider.ChatGpt, "work", HeldBy.Muted),
            Of(25, NoticeKind.Limit, Phrase.Of($"{Providers.Label(Provider.Claude)} limit may run out early"), WeeklyLeft(41), Provider.Claude, "Default", HeldBy.QuietHours, "Weekly", 60),
            Of(26, NoticeKind.Budget, Phrase.Of("Token budget reached"), Phrase.Of($"{Spent()} this month, estimated at API prices. This is not a bill.")),
            Of(27, NoticeKind.Limit, Phrase.Of($"{Providers.Label(Provider.Antigravity)} limit used up"), Phrase.Of($"{Wording.LimitName("5-hour")} limit."), Provider.Antigravity, "Default", HeldBy.InFront, "5-hour", -22),
            Of(74, NoticeKind.Limit, Phrase.Of($"{Providers.Label(Provider.Claude)} usage is low"), WeeklyLeft(9), Provider.Claude, "old-client", limit: "Weekly", resets: 40),
            Of(75, NoticeKind.Update, Ready("0.8.0"), Phrase.Of("Restart OmniGraft to install it. Your accounts stay open.")),
            Of(76, NoticeKind.Agent, Phrase.Count(3, $"1 agent waits for you or has finished", $"{Numbers.Count(3):count} agents wait for you or have finished"), "", Provider.Claude, held: HeldBy.QuietHours),
        ];
    }
}
