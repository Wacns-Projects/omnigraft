namespace OmniGraft.Core;

public enum Quota { Enough, TooLow, Unknown }

/// <summary>Tells a script whether an account has as much left as it asks for. Whatever can't be told for certain is Unknown, never Enough.</summary>
public sealed record QuotaCheck(Quota Result, string Why)
{
    /// <param name="least">The percentage that has to be left of every limit.</param>
    /// <param name="only">The name of the one limit to look at. Otherwise it is all of them but those for one model or kind of work, without which the account is still of use.</param>
    /// <param name="problem">Why there is no newer reading, or null for one made just now.</param>
    public static QuotaCheck Of(LastReading? reading, int least, string? only, TimeSpan longest, string? problem, DateTimeOffset now)
    {
        QuotaCheck Unknown(string why) => new(Quota.Unknown, problem is null ? why : $"{why} {problem}".Trim());
        if (reading is null) return Unknown("");
        var asOf = problem is null && now - reading.Read < TimeSpan.FromMinutes(1) ? "" : $" Read at {LimitText.When(reading.Read, now)}.";
        if (reading.Read > now || now - reading.Read > longest) return Unknown($"The last figures are from {LimitText.When(reading.Read, now)}, which is too old.");
        if (reading.Stopped is { } stopped) return new(Quota.TooLow, stopped + asOf);

        var limits = reading.Limits.Where(l => only is null ? !(l.Extra && l.Covers is not null) : l.Name.Equals(only, StringComparison.OrdinalIgnoreCase)).ToList();
        var unread = reading.Unread.Where(name => only is null || name.Equals(only, StringComparison.OrdinalIgnoreCase)).ToList();
        if (limits.Count == 0 && unread.Count == 0)
            return Unknown(only is null ? "The service reported none of its general limits." : $"No limit called '{only}' was reported. There are: {string.Join(", ", reading.Limits.Select(l => l.Name))}.");
        var known = limits.Where(l => Figures.StillHolds(l, reading.Read, now)).ToList();
        if (known.Where(l => l.Remaining < least).ToList() is { Count: > 0 } low)
            return new(Quota.TooLow, string.Join(", ", low.Select(l => $"{l.Name} {LimitText.Left(l)} left{(l.Resets is { } resets ? $" until {LimitText.When(resets, now)}" : "")}")) + "." + asOf);
        if (limits.Except(known).FirstOrDefault() is { } gone) return Unknown($"{gone.Name} has reset since it was read at {LimitText.When(reading.Read, now)}.");
        if (unread.Count > 0) return Unknown($"No figure that can be read was given for {string.Join(", ", unread)}.");
        return new(Quota.Enough, string.Join(", ", known.Select(l => $"{l.Name} {LimitText.Left(l)} left")) + "." + asOf);
    }
}
