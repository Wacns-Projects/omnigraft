using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>One thing that is known about a limit.</summary>
internal sealed record DetailLine(string Name, string Value)
{
    /// What a screen reader calls the item in the list.
    public override string ToString() => $"{Name}: {Value}";
}

/// <summary>Everything to say about one limit of an account. What isn't known is left out.</summary>
internal static class LimitDetail
{
    public static IEnumerable<DetailLine> Lines(AccountRow row, Limit limit, string label, Settings settings, DateTimeOffset now)
    {
        if (!label.Equals(limit.Name, StringComparison.CurrentCultureIgnoreCase)) yield return new("Renamed from", Wording.Capital(limit.Name));
        var used = Wording.Used(limit.Remaining);
        yield return new("Left and used", $"{Wording.Left(limit.Remaining)}, {char.ToLowerInvariant(used[0])}{used[1..]}");
        yield return new("Resets", limit.Resets is not { } resets ? Wording.NoReset(limit.Remaining)
            : resets <= now ? "Now" : $"{Wording.Capital(Wording.When(resets, now))}, {Wording.ResetsIn(resets, now)["Resets ".Length..]}");
        if (Wording.Length(limit.Window) is { Length: > 0 } length) yield return new("Length", $"{length} from one reset to the next");
        if (limit.Covers is { Length: > 0 } covers) yield return new("Covers", limit.Extra ? $"Only {covers}" : covers);
        // Figures saved by an older version have no name, whatever the service said.
        else if (!limit.Extra && row.IsCurrent) yield return new("Covers", "The service names no single model");
        if (row.LastSuccess is not { } read) yield break;
        if (settings.ShowPace && row.IsCurrent && !(limit.Resets <= now) && Pace(limit, settings, read, now) is { } pace) yield return new("Pace", pace);
        yield return new("Read", Wording.Capital(Wording.At(read, now)));
        if (LimitSource.ToName(row.Source, row.Account.ReadFrom) is { } name) yield return new("Read with", $"{Wording.Capital(name)}’s sign-in");
    }

    /// Goes by the time of the reading, as what is left does.
    private static string? Pace(Limit limit, Settings settings, DateTimeOffset read, DateTimeOffset now)
    {
        if (Forecast.EvenPace(limit, read) is not { } even) return null;
        var text = $"Even use would be at {(settings.ShowUsed ? Wording.Used(even) : Wording.Left(even))}.";
        return Forecast.RunsOut(limit, read) is { } end ? end > now ? $"{text} At this pace it runs out about {Wording.When(end, now)}." : text
            : Forecast.Lasts(limit, read) ? $"{text} At this pace it lasts until the reset." : text;
    }
}
