using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>The past of one limit over some days, for the chart and in words.</summary>
internal sealed record LimitPast(DateTimeOffset From, IReadOnlyList<LimitReading> Readings, IReadOnlyList<DateTimeOffset> Resets, string Summary, List<string> Lines)
{
    private const int MostLines = 30;

    public static IReadOnlyList<KeyValuePair<int, string>> Periods { get; } = [new(1, "Last 24 hours"), new(7, "Last 7 days"), new(30, "Last 30 days"), new(LimitHistory.KeptDays, $"Last {LimitHistory.KeptDays} days")];

    public static int UsualDays(Limit limit) => limit.Window > TimeSpan.FromDays(1) ? 30 : 1;

    public static LimitPast Of(IReadOnlyList<LimitReading> history, string limit, int days, Settings settings, DateTimeOffset now)
    {
        var from = now.AddDays(-days);
        var all = history.Where(r => r.Name == limit && r.At <= now).ToList();
        // Split before they are cut, or a reset at the edge would be missed.
        var resets = LimitHistory.Spans(all).Where(s => s.Reset >= from).Select(s => s.Reset!.Value).ToList();
        var shown = all.Where(r => r.At >= from).ToList();
        if (shown.Count == 0)
            return new(from, shown, resets, history.Count > 0 ? "Nothing was read in this time."
                : settings.KeepHistory ? "No history yet. OmniGraft adds to it each time it reads the limits." : "No history is kept. You can turn it on in Settings.", []);
        string Amount(double left) => settings.ShowUsed ? Wording.Used(left) : Wording.Left(left);
        string Small(string text) => char.ToLowerInvariant(text[0]) + text[1..];
        var word = settings.ShowUsed ? "most" : "least";
        var least = shown.MinBy(r => r.Left)!;
        var spans = LimitHistory.Spans(shown).Reverse().ToList();
        var lines = spans.Take(MostLines).Select(s =>
        {
            // Up to the reset, unless the last reading was long before it.
            var end = s.Reset is { } reset && reset - s.To <= LimitChart.Gap ? reset : s.To;
            var (start, stop) = (Wording.Here(s.From, now), Wording.Here(end, now));
            var until = s == spans[0] && s.Reset is null && now - s.To <= LimitChart.Gap ? "now" : stop.Date == start.Date ? ClockTime.Text(stop) : Wording.At(end, now);
            return $"{Wording.Capital(Wording.At(s.From, now))} to {until}: {word} {Small(Amount(s.Least))}";
        }).ToList();
        if (spans.Count > MostLines) lines.Add($"The latest {MostLines} of {Numbers.Count(spans.Count)} are shown. Export has every reading.");
        var count = resets.Count switch { 0 => "No resets", 1 => "1 reset", var n => $"{Numbers.Count(n)} resets" };
        return new(from, shown, resets, $"{Wording.Capital(word)}: {Small(Amount(least.Left))}, {Wording.At(least.At, now)}. {count}.", lines);
    }
}
