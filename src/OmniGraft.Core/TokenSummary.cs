using System.Globalization;
using System.Text;

namespace OmniGraft.Core;

/// <summary>Several replies added up. Cost covers only the models with a known price; Unpriced is the tokens of the others.</summary>
public sealed record TokenSum(long Input, long CacheRead, long CacheWrite, long Output, double Cost, double Saved, long Unpriced, int Replies)
{
    public long Total => Input + CacheRead + CacheWrite + Output;

    /// Whether an app marked one of these counts as too low itself, so that the sum is at least this.
    public bool IsLow { get; init; }

    /// The part of what was sent that came from the cache, from 0 to 1. Null when nothing was sent.
    public double? Reused => Input + CacheRead + CacheWrite is > 0 and var sent ? (double)CacheRead / sent : null;

    public static TokenSum operator +(TokenSum a, TokenSum b) => new(a.Input + b.Input, a.CacheRead + b.CacheRead, a.CacheWrite + b.CacheWrite, a.Output + b.Output,
        a.Cost + b.Cost, a.Saved + b.Saved, a.Unpriced + b.Unpriced, a.Replies + b.Replies) { IsLow = a.IsLow || b.IsLow };

    public static TokenSum Of(IEnumerable<TokenUse> uses, PriceTable? own = null)
    {
        long input = 0, read = 0, write = 0, output = 0, unpriced = 0;
        double cost = 0, saved = 0;
        var (replies, isLow) = (0, false);
        foreach (var use in uses)
        {
            (input, read, write, output, replies) = (input + use.Input, read + use.CacheRead, write + use.CacheWrite + use.CacheWriteLong, output + use.Output, replies + 1);
            isLow |= use.IsLow;
            if (Prices.Cost(use, own) is { } price) (cost, saved) = (cost + price, saved + Prices.Saved(use, own)!.Value);
            else unpriced += use.Total;
        }
        return new(input, read, write, output, cost, saved, unpriced, replies) { IsLow = isLow };
    }
}

public static class TokenExport
{
    /// One line for each reply, for a spreadsheet. The times are the PC's own. A new column goes last, as some read them by their place.
    public static string Csv(IEnumerable<(Account Account, TokenUse Use)> uses, PriceTable? own = null)
    {
        var text = new StringBuilder("time,app,account,model,project,chat,input,cache_read,cache_write,output,cost_usd,is_at_least,helper,branch,pull_request,tools,seconds\r\n");
        foreach (var (account, u) in uses.OrderBy(u => u.Use.At))
            text.AppendJoin(',', u.At.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), Providers.Label(account.Provider),
                Cell(account.Name), Cell(u.Model), Cell(u.Project), Cell(u.Session), u.Input, u.CacheRead, u.CacheWrite + u.CacheWriteLong, u.Output,
                Prices.Cost(u, own)?.ToString("0.######", CultureInfo.InvariantCulture), u.IsLow ? "yes" : "no",
                // Empty where the record doesn't say it.
                Cell(u.Details?.Helper ?? ""), Cell(u.Details?.Branch ?? ""), Cell(u.Pull ?? ""), Cell(u.Details?.Tools?.Replace('\n', ' ') ?? ""),
                (u.Details?.Took / 1000.0)?.ToString("0.#", CultureInfo.InvariantCulture)).Append("\r\n");
        return text.ToString();
    }

    internal static string Cell(string value)
    {
        // A spreadsheet would run a folder name that begins like this.
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t') value = "'" + value;
        return value.IndexOfAny([',', '"', '\r', '\n']) < 0 ? value : $"\"{value.Replace("\"", "\"\"")}\"";
    }
}
