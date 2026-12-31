using System.Globalization;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>One reset or renewal that is known to come. Words say all of it, for the mouse and for a screen reader.</summary>
internal sealed record ResetMark(ComingReset What, DateTimeOffset Moment, DateOnly Day, string Title, string Words, bool IsOld)
{
    /// Beside its time in the list: what is left, or nothing for a plan.
    public string Left { get; init; } = "";
    /// How it goes on after the name of its account.
    public string Brief { get; init; } = "";
    /// By which a calendar knows it again.
    public required IReadOnlyList<string> Id { get; init; }
    public override string ToString() => Words;
}

/// <summary>An account, or a plan that is for none in the list, with what is to come of it, the soonest first.</summary>
internal sealed record ResetRow(string Key, string Name, IReadOnlyList<ResetMark> All)
{
    public Provider? App { get; init; }
    /// For the colour of its square.
    public Provider Provider => App ?? default;
    public bool HasApp => App is not null;
    public string Letter { get; init; } = "";
    public string? Colour { get; init; }
    public string? Picture { get; init; }
    /// Those in the time that is shown.
    public IReadOnlyList<ResetMark> Marks { get; init; } = [];
    public string Next => All.Count == 0 ? "" : All[0].Brief;
    /// Whether nobody could see or hear a difference. A list in a record is only equal to itself.
    public bool LooksLike(ResetRow other) => Shown.SequenceEqual(other.Shown);
    private IEnumerable<object?> Shown => [Key, Name, App, Letter, Colour, Picture, Marks.Count, .. All.SelectMany(m => new object[] { m.What.Kind, m.IsOld, m.Words, m.Brief })];
    /// What a screen reader calls the item in the list.
    public override string ToString() => $"{Name}: {string.Join(" ", All.Select(m => m.Words))}";
}

/// <summary>The time that is shown.</summary>
internal sealed record ResetSpan(DateTimeOffset From, DateTimeOffset To);

/// <summary>A line of the list by days.</summary>
internal sealed record ResetLine(ResetRow Whose, ResetMark What, string Time)
{
    public override string ToString() => $"{Time}: {Whose.Name}{Phrase.Comma}{What.Title}{(What.Left.Length > 0 ? Phrase.Comma + What.Left : "")}";
}

internal sealed record ResetDay(string Name, IReadOnlyList<ResetLine> Lines)
{
    public bool LooksLike(ResetDay other) => Name == other.Name && Lines.Count == other.Lines.Count && Lines.Zip(other.Lines).All(l => $"{l.First}" == $"{l.Second}" && l.First.Whose.LooksLike(l.Second.Whose));
}

/// <summary>What the time line, the list and the calendar file have in common.</summary>
internal static class ResetCalendar
{
    public static IReadOnlyList<(string Name, int Days)> Periods => [(Phrase.Of("Next 24 hours"), 1), (Phrase.Of("7 days"), 7), (Phrase.Of("30 days"), 30)];

    /// When a day begins on the clock here, which may be on the other side of a daylight saving change.
    public static DateTimeOffset Begins(DateTime clock, DateTimeOffset now, TimeZoneInfo? zone = null) =>
        new(clock, now.Offset + (zone ?? TimeZoneInfo.Local).GetUtcOffset(clock) - (zone ?? TimeZoneInfo.Local).GetUtcOffset(now));

    /// Only what falls in the time from now on. A row stays when nothing of it does, as its next date is written under its name.
    public static IReadOnlyList<ResetRow> In(IReadOnlyList<ResetRow> rows, DateTimeOffset now, int days)
    {
        var to = now.AddDays(days);
        return [.. rows.Select(r => r with { Marks = [.. r.All.Where(m => m.Moment < to)] })];
    }

    public static IReadOnlyList<ResetDay> Days(IReadOnlyList<ResetRow> rows, DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(now.DateTime);
        // Those of the whole day first, as they have no time.
        return [.. rows.SelectMany(r => r.Marks.Select(m => (Row: r, Mark: m))).OrderBy(m => m.Mark.Moment).GroupBy(m => m.Mark.Day)
            .Select(d => new ResetDay(NameOf(d.Key), [.. d.Select(m => new ResetLine(m.Row, m.Mark, m.Mark.What.At is { } at ? ClockTime.Text(Wording.Here(at, now)) : Phrase.Of("All day")))]))];

        string NameOf(DateOnly day) => (day.DayNumber - today.DayNumber) switch
        {
            0 => Phrase.Of("Today"), 1 => Phrase.Of("Tomorrow"), _ => $"{Wording.Capital(day.ToDateTime(default).ToString("dddd", Wording.Dates))}, {Wording.Day(day, today, Wording.Dates)}",
        };
    }

    /// Where the time line has a line, and what stands there: every 6 hours, every day, or the first day of every week.
    public static IEnumerable<(DateTimeOffset At, string Name)> Ticks(DateTimeOffset from, DateTimeOffset to, TimeZoneInfo? zone = null)
    {
        var days = (to - from).TotalDays;
        for (var clock = from.Date; ; clock = clock.AddHours(days < 2 ? 6 : 24))
        {
            var at = Begins(clock, from, zone);
            if (at >= to) yield break;
            if (at <= from || days > 10 && clock.DayOfWeek != CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek) continue;
            yield return (at, days < 2 ? ClockTime.Text(at) : clock.ToString(days > 10 ? "M" : "ddd", Wording.Dates));
        }
    }

    /// What the signs mean, for those that are there.
    public static IReadOnlyList<ResetSignKey> Key(IEnumerable<ResetMark> marks)
    {
        var its = marks.ToList();
        return [.. new (ResetKind Kind, bool IsOld, string Text, bool IsThere)[]
        {
            (ResetKind.Short, false, Phrase.Of("Limit of a few hours"), its.Any(m => m.What.Kind == ResetKind.Short)),
            (ResetKind.Long, false, Phrase.Of("Weekly or other long limit"), its.Any(m => m.What.Kind == ResetKind.Long)),
            (ResetKind.Renewal, false, Phrase.Of("Plan renews or ends"), its.Any(m => !m.What.IsLimit)),
            (ResetKind.Short, true, Phrase.Of("Empty inside: from an older reading"), its.Any(m => m.IsOld)),
        }.Where(k => k.IsThere).Select(k => new ResetSignKey(k.Kind, k.IsOld, k.Text))];
    }
}

internal sealed record ResetSignKey(ResetKind Kind, bool IsOld, string Text)
{
    public override string ToString() => IsOld ? Text : Kind switch
    {
        ResetKind.Short => Phrase.Of($"Circle: {Text}"), ResetKind.Long => Phrase.Of($"Diamond: {Text}"), _ => Phrase.Of($"Square: {Text}"),
    };
}
