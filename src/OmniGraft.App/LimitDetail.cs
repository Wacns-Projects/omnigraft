using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>One thing that is known about a limit.</summary>
internal sealed record DetailLine(string Name, string Value)
{
    /// What a screen reader calls the item in the list.
    public override string ToString() => $"{Name}: {Value}";
}

/// <summary>Everything to say about one limit of an account. What isn't known is left out, but for today's share, which says why.</summary>
internal static class LimitDetail
{
    /// <param name="past">The saved readings that belong to the row. Null while they are looked up, and until then nothing is said about today.</param>
    public static IEnumerable<DetailLine> Lines(AccountRow row, Limit limit, string label, Settings settings, DateTimeOffset now, IReadOnlyList<LimitReading>? past = null)
    {
        if (!label.Equals(limit.Name, StringComparison.CurrentCultureIgnoreCase)) yield return new(Phrase.Of("Renamed from"), Wording.LimitName(limit.Name));
        yield return new(Phrase.Of("Left and used"), $"{Wording.Left(limit.Remaining)}{Phrase.Comma}{Wording.Within(limit.Remaining, true)}");
        yield return new(Phrase.Of("Resets", "when a limit does"), limit.Resets is not { } resets ? Wording.NoReset(limit.Remaining)
            : resets <= now ? Phrase.Of("Now") : $"{Wording.Capital(Wording.When(resets, now))}{Phrase.Comma}{Wording.In(resets, now)}");
        if (Wording.Length(limit.Window) is { Length: > 0 } length) yield return new(Phrase.Of("Length", "of a limit"), Phrase.Of($"{length} from one reset to the next"));
        if (limit.Covers is { Length: > 0 } covers) yield return new(Phrase.Of("Covers", "what a limit is for"), limit.Extra ? Phrase.Of($"Only {covers}") : covers);
        // Figures saved by an older version have no name, whatever the service said.
        else if (!limit.Extra && row.IsCurrent) yield return new(Phrase.Of("Covers", "what a limit is for"), Phrase.Of("The service names no single model"));
        if (row.ReadAt is not { } read) yield break;
        if (settings.ShowPace && row.IsCurrent && !(limit.Resets <= now) && Pace(limit, settings, read, now) is { } pace) yield return new(Phrase.Of("Pace"), pace);
        if (past is not null && DailyShare.Of(limit, past, read, row.IsCurrent, settings.DaysOff, now) is { } share) yield return new(Phrase.Of("Today"), DailyText.Of(share, limit, settings, now));
        yield return new(Phrase.Of("Read", "when a limit was"), Wording.Capital(Wording.At(read, now)));
        if (LimitSource.ToName(row.Newest.Source, row.Newest.Account.ReadFrom) is not null)
            yield return new(Phrase.Of("Read with"), row.Newest.Source == LimitSource.App ? Phrase.Of("The Claude app’s sign-in") : Phrase.Of("Claude Code’s sign-in"));
    }

    /// Goes by the time of the reading, as what is left does.
    private static string? Pace(Limit limit, Settings settings, DateTimeOffset read, DateTimeOffset now)
    {
        if (Forecast.EvenPace(limit, read) is not { } even) return null;
        var text = MarkKey.EvenUse(even, settings.ShowUsed) + ".";
        text = Forecast.RunsOut(limit, read) is { } end ? end > now ? $"{text} {Phrase.Of($"At this pace it runs out about {Wording.When(end, now)}.")}" : text
            : Forecast.Lasts(limit, read) ? $"{text} {Phrase.Of("At this pace it lasts until the reset.")}" : text;
        // Today's share doesn't, so the two can differ.
        return settings.DaysOff.Count > 0 && limit.Window > TimeSpan.FromDays(1) ? $"{text} {Phrase.Of("This counts days off too.")}" : text;
    }
}
