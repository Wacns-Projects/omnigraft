using System.Diagnostics;
using System.Globalization;

namespace OmniGraft.Core;

/// <summary>The address and the country by which this PC is seen in the internet, and how fast it downloads. Asked only when the person chooses it.</summary>
/// <param name="Speed">In megabits a second, or null when nothing came of it.</param>
public sealed record PublicAddress(string Address, string Country, double? Speed)
{
    public const string Host = "speed.cloudflare.com";
    internal const int Bytes = 10_000_000;
    private static readonly HttpClient Web = new(Internet.Handler(InternetUse.Address, connect: TimeSpan.FromSeconds(8))) { Timeout = TimeSpan.FromSeconds(20) };

    public static async Task<PublicAddress> AskAsync(CancellationToken cancel, HttpClient? web = null)
    {
        web ??= Web;
        string said;
        try { said = await web.GetStringAsync($"https://{Host}/cdn-cgi/trace", cancel).ConfigureAwait(false); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !cancel.IsCancellationRequested) { throw new GraftException(Phrase.Of("speed.cloudflare.com can’t be reached now.")); }
        var lines = said.Split('\n').Select(l => l.Split('=', 2)).Where(p => p.Length == 2).DistinctBy(p => p[0]).ToDictionary(p => p[0], p => p[1].Trim());
        if (!System.Net.IPAddress.TryParse(lines.GetValueOrDefault("ip"), out var address)) throw new GraftException(Phrase.Of("speed.cloudflare.com gave an answer that OmniGraft can’t read."));
        return new(address.ToString(), CountryOf(lines.GetValueOrDefault("loc") ?? ""), await SpeedAsync(web, cancel).ConfigureAwait(false));
    }

    private static string CountryOf(string code)
    {
        // T1 is Tor, and XX nobody knows.
        if (code.Length != 2 || !code.All(char.IsAsciiLetterUpper) || code == "XX") return "";
        try { return new RegionInfo(code).EnglishName; }
        catch (ArgumentException) { return code; }
    }

    /// A slow connection isn't kept waiting for all of it.
    private static async Task<double?> SpeedAsync(HttpClient web, CancellationToken cancel)
    {
        using var most = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var (clock, read) = (new Stopwatch(), 0L);
        try
        {
            using var answer = await web.GetAsync($"https://{Host}/__down?bytes={Bytes}", HttpCompletionOption.ResponseHeadersRead, most.Token).ConfigureAwait(false);
            if (!answer.IsSuccessStatusCode) return null;
            most.CancelAfter(TimeSpan.FromSeconds(10));
            using var stream = await answer.Content.ReadAsStreamAsync(most.Token).ConfigureAwait(false);
            var room = new byte[1 << 16];
            clock.Start();
            while (await stream.ReadAsync(room, most.Token).ConfigureAwait(false) is > 0 and var some) read += some;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException && !cancel.IsCancellationRequested) { }
        return read < 100_000 ? null : read * 8 / 1e6 / Math.Max(clock.Elapsed.TotalSeconds, 0.001);
    }
}
