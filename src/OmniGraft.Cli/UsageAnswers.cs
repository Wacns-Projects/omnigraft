using System.Text.Json.Serialization;
using OmniGraft.Core;

/// <summary>What omnigraft usage lists, and one account of it as --json gives it.</summary>
internal sealed record UsageAnswer(string App, string Name, string? Plan, bool? Team, string? Source, int? SavedResets, Money? Credits, bool UnlimitedCredits, Money? ExtraUsageSpent, Money? ExtraUsageAllowed, string? Stopped,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? AsOf, IReadOnlyList<UsageAnswer.Line> Limits, string? Error)
{
    internal sealed record Line(string Name, double RemainingPercent, DateTimeOffset? Resets, DateTimeOffset? RunsOut);

    public static UsageAnswer Of(Account account, UsageReport usage, string? error, DateTimeOffset now) => new(Providers.Key(account.Provider), account.Name, usage.Plan, usage.IsTeam, usage.Source, usage.SavedResets?.Count,
        usage.Spending?.Balance, usage.Spending?.Unlimited == true, usage.Spending?.Spent, usage.Spending?.Allowed, usage.Stopped, usage.AsOf,
        [.. usage.Limits.Select(l => new Line(l.Name, l.Remaining, l.Resets, Forecast.RunsOut(l, usage.AsOf ?? now) is { } end && (usage.AsOf is null || end > now) ? end : null))], error);

    /// The accounts that are looked at when none is named. Without app, those of every app. Whoever doesn't have Grok isn't told of it.
    public static IReadOnlyList<Account> Listed(IEnumerable<Account> all, Provider? app) =>
        [.. all.Where(a => !a.Paused && AppParts.HasLimits(a.Provider) && (app is null || a.Provider == app)).Where(Apps.IsListed)];

    /// What is said when there are none.
    public static string WhyNone(IEnumerable<Account> all, Provider? app) => app is { } one && !all.Where(Apps.IsListed).Any(a => a.Provider == one)
        ? $"{Providers.Label(one)} isn't on this PC." : "Usage checks are off for these accounts. Name one to check it anyway.";
}
