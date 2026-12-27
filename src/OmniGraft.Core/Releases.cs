using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>Which version of OmniGraft is out. Only the installed app can install one.</summary>
public static class Releases
{
    public const string Project = "https://github.com/Wacns-Projects/omnigraft";

    private static readonly HttpClient web = new(Internet.Handler(InternetUse.Updates, redirects: true)) { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = 1 << 20, DefaultRequestHeaders = { { "User-Agent", "OmniGraft" } } };

    /// The newest published version, from the small file that every release has. Unlike a question to GitHub's API this doesn't count towards
    /// the few that it answers in an hour, so it can be asked often. Null when there is no answer to go by.
    public static async Task<string?> NewestAsync()
    {
        try { return Newest(await web.GetStringAsync($"{Project}/releases/latest/download/releases.win.json")); }
        catch (Exception e) when (e is HttpRequestException or HttpIOException or IOException or TimeoutException or TaskCanceledException or OfflineException) { return null; }
    }

    public static string? Newest(string file)
    {
        try
        {
            using var read = JsonDocument.Parse(file);
            return read.RootElement.GetProperty("Assets").EnumerateArray().Select(a => a.GetProperty("Version").GetString())
                .Where(v => Version.TryParse(v, out _)).MaxBy(v => Version.Parse(v!));
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { return null; }
    }

    public static bool IsNewer(string version, string than) => Version.TryParse(version, out var its) && Version.TryParse(than, out var other) && its > other;
}
