using OmniGraft.Core;

/// <summary>The usage of this PC for the person's other computers, and theirs.</summary>
internal static class PcView
{
    public const string Usage = "omnigraft pc [--others|--json]";

    public static IEnumerable<string> Lines(PcUsage own, IReadOnlyList<PcAnswer>? others)
    {
        var all = (others ?? []).Where(o => o.Usage is not null).Select(o => o.Usage!).Prepend(own).ToList();
        foreach (var line in Table.Lines(["COMPUTER", "APP", "NAME", "LEFT", $"TOKENS, {PcUsage.Days} DAYS", "COST"], all.SelectMany(u => u.Accounts.Select(a => new[]
        {
            u.Pc, Providers.Label(Providers.Parse(a.App)), a.Name, a.Limits.Count > 0 ? string.Join(", ", a.Limits.Select(l => $"{l.Name} {Math.Floor(l.Left):0}%")) : "-", $"{a.Tokens:N0}", $"${a.Cost:N2}",
        })))) yield return line;
        if (others is not null) yield return $"Together: {all.Sum(u => u.Accounts.Sum(a => a.Tokens)):N0} tokens, ${all.Sum(u => u.Accounts.Sum(a => a.Cost)):N2}";
        foreach (var other in (others ?? []).Where(o => o.Usage is null)) yield return $"{other.Where}: {other.Problem}";
    }
}
