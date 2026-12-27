using System.Net;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>Which version of OmniGraft is out. Only the installed app can install one.</summary>
public static class Releases
{
    public const string Project = "https://github.com/Wacns-Projects/omnigraft";

    private static readonly HttpClient web = new(Internet.Handler(InternetUse.Updates, redirects: true)) { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = 1 << 20, DefaultRequestHeaders = { { "User-Agent", "OmniGraft" } } };

    /// The newest published version, from the small file that every release has. Unlike a question to GitHub's API this doesn't count towards
    /// the few that it answers in an hour, so it can be asked often. That file only knows what is out for everybody, so test versions take such a question, and so does a release that has no such file for this processor. Null when there is no answer to go by.
    public static Task<string?> NewestAsync(bool withTests = false) => NewestAsync(web.GetStringAsync, withTests, ListFor(RuntimeInformation.ProcessArchitecture));

    /// <param name="get">Reads an address, so that a test can stand in for GitHub.</param>
    public static async Task<string?> NewestAsync(Func<string, Task<string>> get, bool withTests, string file)
    {
        async Task<string?> OfAllAsync() => NewestOfAll(await get("https://api.github.com/repos" + new Uri(Project).AbsolutePath + "/releases?per_page=10"), file, withTests);
        try
        {
            if (withTests) return await OfAllAsync();
            try { return Newest(await get($"{Project}/releases/latest/download/{file}")); }
            // An urgent version can come out without the files for ARM. The one before it may still be newer than this copy.
            catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound) { return await OfAllAsync(); }
        }
        catch (Exception e) when (e is HttpRequestException or HttpIOException or IOException or TimeoutException or TaskCanceledException or OfflineException) { return null; }
    }

    /// Whether the person gets test versions, as the file of settings has it.
    public static bool WantsTests(string root) => SettingTable.Find("test-versions") is { } its && its.In(SettingsFile.Look(root)).Word == "on";

    /// Copies for ARM have a list of their own in each release. The name is that of their Velopack channel.
    public static string ListFor(Architecture processor) => processor == Architecture.Arm64 ? "releases.win-arm64.json" : "releases.win.json";

    /// The same choice as the app makes: a release without the list for this processor is passed over.
    public static string? NewestOfAll(string answer, string file, bool withTests = true)
    {
        try
        {
            using var read = JsonDocument.Parse(answer);
            return read.RootElement.EnumerateArray().Where(r => (withTests || !(r.TryGetProperty("prerelease", out var its) && its.GetBoolean())) && r.GetProperty("assets").EnumerateArray().Any(a => a.GetProperty("name").GetString() == file))
                .Select(r => r.GetProperty("tag_name").GetString()?.TrimStart('v')).Where(v => Version.TryParse(v, out _)).MaxBy(v => Version.Parse(v!));
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { return null; }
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
