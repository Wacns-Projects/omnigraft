using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>What a picture can be about. Without a first day it is all time.</summary>
internal sealed record RecapPeriod(string Name, string Title, DateOnly? First, DateOnly Last, bool IsYear = false)
{
    public override string ToString() => Name;
}

internal sealed record RecapFigure(string Label, string Value, string Note = "")
{
    public override string ToString() => $"{Label}: {Value}{(Note.Length > 0 ? $" ({Note})" : "")}";
}

/// <summary>The words and drawings of a picture, with only what the person ticked.</summary>
internal sealed record RecapCard(string Title, string Dates, string Note, IReadOnlyList<RecapFigure> Figures, string ChartName,
    IReadOnlyList<TokenBar> Bars, string From, string To, IReadOnlyList<ActivityDay> Days, string Models, IReadOnlyList<string> Badges)
{
    public bool HasBars => Bars.Count > 0;
    public bool HasDays => Days.Count > 0;
    public bool HasBadges => Badges.Count > 0;
    /// Rows without a gap at the end, as far as that goes.
    public int Columns => Figures.Count % 3 == 0 ? 3 : 4;
    public string Text => string.Join('\n', new[] { Title, Dates }.Concat(Figures.Select(f => f.ToString()))
        .Append(Models).Append(HasBadges ? Phrase.Of($"Badges: {string.Join(Phrase.Comma, Badges)}") : "").Append(Note).Where(t => t.Length > 0));
}

/// <summary>A period in a few figures, to share. It has no place for an account, email, project, folder or chat.
/// Only models of the price list are named: any other name is free text, which can hold an account number or a path.</summary>
internal sealed record Recap(RecapPeriod Period, DateOnly First, TokenSum Sum, TokenChoices Choices, ActivityYear Activity, ActivityDay Busiest,
    IReadOnlyList<(string Name, double Share)> TopModels, int ModelCount, IReadOnlyList<TokenBar> Bars, string From, string To, string About)
{
    private const int MostModels = 3;

    /// Null when nothing was used. About says which part of the use this is and whether some may be missing, or nothing.
    public static Recap? Of(IEnumerable<TokenUse> uses, RecapPeriod period, DateTimeOffset whole, PriceTable prices, DayOfWeek weekStart, string about = "", TimeZoneInfo? zone = null)
    {
        zone ??= TimeZoneInfo.Local;
        var chosen = uses.Select(u => (Use: u, At: TimeZoneInfo.ConvertTime(u.At, zone).DateTime))
            .Where(u => DateOnly.FromDateTime(u.At) is var day && (period.First is not { } begin || day >= begin) && day <= period.Last).ToList();
        if (chosen.Count == 0) return null;
        var oldest = DateOnly.FromDateTime(TokensModel.Oldest);
        var first = period.First ?? DateOnly.FromDateTime(chosen.Min(u => u.At));
        if (first < oldest) first = oldest;
        // All time began before the first reply that is left.
        var activity = ActivityYear.Of(chosen.Select(u => u.Use), whole, period.Last, byPrice: false, weekStart, zone, prices, first)
            with { CountedFrom = ActivityYear.FullFrom(whole, period.First ?? oldest, zone) };
        var sum = TokenSum.Of(chosen.Select(u => u.Use), prices);

        var known = Prices.Names.ToHashSet();
        var models = chosen.Where(u => u.Use.Model.Length > 0).GroupBy(u => Prices.Name(u.Use.Model)).Select(g => (Name: g.Key, Tokens: g.Sum(u => u.Use.Total))).ToList();
        var top = models.Where(m => m.Tokens > 0 && known.Contains(m.Name)).OrderByDescending(m => m.Tokens).ThenBy(m => m.Name, StringComparer.Ordinal).Take(MostModels).ToList();
        var rest = sum.Total - top.Sum(m => m.Tokens);
        if (top.Count > 0 && rest > 0) top.Add((Phrase.Of("others", "models"), rest));

        var columns = period.IsYear ? [] : TokensModel.Columns(first.ToDateTime(default), period.Last.ToDateTime(TimeOnly.MaxValue), hours: first == period.Last);
        var bars = TokensModel.Fill(columns, chosen, prices).Select(s => s.Total).ToList();
        var highest = bars.DefaultIfEmpty().Max();
        return new(period, first, sum, prices.Choices, activity, activity.Days.MaxBy(d => d.Sum.Total)!, top.Select(m => (m.Name, (double)m.Tokens / sum.Total)).ToList(), models.Count,
            columns.Select((c, i) => new TokenBar($"{c.Name}: {Phrase.Of($"{Wording.Tokens(bars[i])} tokens")}", highest > 0 ? (double)bars[i] / highest : 0)).ToList(),
            columns.Count > 0 ? columns[0].Name : "", columns.Count > 1 ? columns[^1].Name : "", about);
    }

    /// From the counts themselves, because the text of a figure is rounded up.
    public IReadOnlyList<string> Badges
    {
        get
        {
            static string Highest(long count, params (long Level, string Badge)[] levels) => levels.LastOrDefault(l => count >= l.Level).Badge ?? "";
            return new[]
            {
                Highest(Sum.Total, (1_000_000, Phrase.Of("1 million tokens")), (10_000_000, Phrase.Of("10 million tokens")), (100_000_000, Phrase.Of("100 million tokens")), (1_000_000_000, Phrase.Of("1 billion tokens"))),
                Highest(Activity.Longest, (7, Phrase.Of("7 days in a row")), (30, Phrase.Of("30 days in a row")), (100, Phrase.Of("100 days in a row"))),
                Highest(Activity.ActiveDays, (100, Phrase.Of("100 active days"))),
                Sum.Reused >= 0.9 ? Phrase.Of("90% reused from cache") : "",
                ModelCount >= 5 ? Phrase.Of("5 or more models") : "",
            }.Where(b => b.Length > 0).ToList();
        }
    }

    public RecapCard Card(bool price, bool models, bool badges)
    {
        static string Days(int count) => Phrase.Count(count, $"1 day", $"{Numbers.Count(count):count} days");
        List<RecapFigure> figures = [new(Phrase.Of("Tokens"), TokensModel.TokensOf(Sum))];
        if (price) figures.Add(new(Phrase.Of("Estimated API price"), TokensModel.PriceOf(Sum, Choices) is { Length: > 0 } known ? known : Phrase.Of("Unknown")));
        figures.Add(new(Phrase.Of("Replies"), $"{Numbers.Count(Sum.Replies)}"));
        figures.Add(new(Phrase.Of("Reused from cache"), Sum.Reused is { } reused ? $"{Math.Floor(reused * 100):0}%" : "-"));
        if (First < Period.Last)
        {
            figures.Add(new(Phrase.Of("Active days"), $"{Numbers.Count(Activity.ActiveDays)}", Phrase.Of($"of {Numbers.Count(Period.Last.DayNumber - First.DayNumber + 1)}", "days")));
            figures.Add(new(Phrase.Of("Longest streak"), Days(Activity.Longest)));
            figures.Add(new(Phrase.Of("Busiest day"), Busiest.Date.ToDateTime(default).ToString("d MMM yyyy", Wording.Dates), Phrase.Of($"{TokensModel.TokensOf(Busiest.Sum)} tokens")));
        }
        var notes = new[]
        {
            About, Activity.Note, Sum.IsLow ? $"{TokensModel.TooLow}." : "",
            price ? Phrase.Of("The price is an estimate for the API, not what the plan costs.") : "",
            price && Sum.Unpriced > 0 ? Phrase.Of($"It leaves out {Wording.Tokens(Sum.Unpriced)} tokens whose model has no known price.") : "",
        };
        return new(Period.Title, First == Period.Last ? TokensModel.Date(First) : Phrase.Of($"{TokensModel.Date(First)} to {TokensModel.Date(Period.Last)}"),
            string.Join(' ', notes.Where(n => n.Length > 0)), figures, Period.IsYear ? Phrase.Of("Tokens by day") : Phrase.Of("Tokens over time"), Bars, From, To, Period.IsYear ? Activity.Days : [],
            models && TopModels.Count > 0 ? Phrase.Of($"Models: {string.Join(Phrase.Comma, TopModels.Select(m => $"{m.Name} {(m.Share < 0.01 ? "<1" : $"{Math.Floor(m.Share * 100):0}")}%"))}") : "",
            badges ? Badges : []);
    }
}
