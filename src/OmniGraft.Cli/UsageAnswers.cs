using System.Text.Json.Serialization;
using OmniGraft.Core;

/// <summary>What omnigraft usage lists, and one account of it as --json gives it.</summary>
internal sealed record UsageAnswer(string App, string Name, string? Plan, bool? Team, string? Source, int? SavedResets, Money? Credits, bool UnlimitedCredits, Money? ExtraUsageSpent, Money? ExtraUsageAllowed, string? Stopped,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? AsOf, IReadOnlyList<UsageAnswer.Line> Limits, string? Error)
{
    internal sealed record Line(string Name, double RemainingPercent, DateTimeOffset? Resets, DateTimeOffset? RunsOut, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DayShare? Today);
    /// Percent of the whole limit. UsedPercent counts from Since, or from midnight without it. Null for what doesn't fit the kind.
    internal sealed record DayShare(string Kind, double? SharePercent, double? UsedPercent, DateTimeOffset? Since, double? LeftPercent, double? LaterPercentPerDay);

    public static DayShare? Of(DailyShare? its)
    {
        if (its is null) return null;
        var isShare = its.Kind == ShareKind.Share;
        double? Only(bool fits, double amount) => fits ? Math.Floor(amount * 10) / 10 : null;
        return new(System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName($"{its.Kind}"), Only(isShare, its.Today), isShare ? Math.Ceiling(Math.Round(its.Used * 10, 6)) / 10 : null, its.Since, Only(isShare || its.Kind == ShareKind.All, its.Left),
            Only(isShare || its.Kind == ShareKind.DayOff, its.Later));
    }

    /// For the table, in plain letters. Rounded down, so that it never looks like more than there is.
    public static string Today(DailyShare? its, DateTimeOffset now) => its?.Kind switch
    {
        ShareKind.Share => $"{Percent(its.Left)} of {Percent(its.Today)}{(its.Since is { } since ? $" since {LimitText.When(since, now)}" : "")}",
        ShareKind.All => "all that is left",
        ShareKind.DayOff or ShareKind.NoWorkingDay => "day off",
        ShareKind.UsedUp => "used up",
        _ => "-",
    };

    private static string Percent(double amount) => amount is > 0 and < 1 ? "<1%" : $"{Math.Floor(amount):0}%";

    /// What the column means, below the table.
    public static IEnumerable<string> AboutToday(IReadOnlyCollection<DailyShare?> all, IReadOnlyList<DayOfWeek> daysOff)
    {
        if (all.All(s => s is null)) yield break;
        yield return "TODAY is what can still be used today, of the share for today, so that a weekly or monthly limit lasts until its reset.";
        if (all.Any(s => s?.Since is not null)) yield return "Where it says since when, nothing is known about what was used before that today.";
        if (daysOff.Count > 0) yield return $"Days off: {string.Join(", ", daysOff)}.";
    }

    public static UsageAnswer Of(Account account, UsageReport usage, string? error, DateTimeOffset now, Func<Limit, DailyShare?>? share = null) => new(Providers.Key(account.Provider), account.Name, usage.Plan, usage.IsTeam, usage.Source, usage.SavedResets?.Count,
        usage.Spending?.Balance, usage.Spending?.Unlimited == true, usage.Spending?.Spent, usage.Spending?.Allowed, usage.Stopped, usage.AsOf,
        [.. usage.Limits.Select(l => new Line(l.Name, l.Remaining, l.Resets, Forecast.RunsOut(l, usage.AsOf ?? now) is { } end && (usage.AsOf is null || end > now) ? end : null, Of(share?.Invoke(l))))], error);

    /// The accounts that are looked at when none is named. Without app, those of every app. Whoever doesn't have Grok isn't told of it.
    public static IReadOnlyList<Account> Listed(IEnumerable<Account> all, Provider? app) =>
        [.. all.Where(a => !a.Paused && AppParts.HasLimits(a.Provider) && (app is null || a.Provider == app)).Where(Apps.IsListed)];

    /// What is said when there are none.
    public static string WhyNone(IEnumerable<Account> all, Provider? app) => app is { } one && !all.Where(Apps.IsListed).Any(a => a.Provider == one)
        ? AppParts.HasDesktop(one) ? $"{Providers.Label(one)} isn't on this PC." : $"The command of {Apps.ProgramName(one)}, '{Apps.CliName(one)}', wasn't found on this PC, and there is no account of it." : "Usage checks are off for these accounts. Name one to check it anyway.";
}
