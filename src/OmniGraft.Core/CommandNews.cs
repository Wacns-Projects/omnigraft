using System.Net;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>Which versions of the commands are out. Each copy is compared with what its own update would get: that of npm with npm, and one of the maker's installer with
/// the small file that this installer reads itself. Nothing but the address is sent, no address is asked twice within a day, and none for a command that isn't here.</summary>
public static partial class CommandNews
{
    /// In OmniGraft's folder: what was out, and when that was asked.
    public const string FileName = "command-versions.json";
    private static readonly TimeSpan Every = TimeSpan.FromDays(1), AgainAfterFailure = TimeSpan.FromHours(1);

    private static readonly HttpClient web = new(Internet.Handler(InternetUse.Commands, decompress: DecompressionMethods.All)) { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 1 << 20, DefaultRequestHeaders = { { "User-Agent", "OmniGraft" } } };

    internal sealed record Answer(DateTimeOffset At, string? Version);

    /// Null for a copy of which nobody can say what its update would get. WinGet has its versions later than the makers.
    internal static string? AddressOf(CommandCopy copy) => (copy.Source, copy.App) switch
    {
        // As their own installers have it, seen on 29 December 2026.
        (CommandSource.Maker, Provider.Claude) => "https://downloads.claude.ai/claude-code-releases/latest",
        (CommandSource.Maker, Provider.ChatGpt) => "https://releases.openai.com/codex/channels/latest",
        (CommandSource.Maker, Provider.Antigravity) => $"https://antigravity-cli-auto-updater-974169037036.us-central1.run.app/manifests/windows_{(RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "amd64")}.json",
        (CommandSource.Maker, Provider.Kimi) => "https://code.kimi.ai/kimi-code/latest",
        (CommandSource.Maker, Provider.Grok) => "https://x.ai/cli/stable",
        (CommandSource.Npm, _) when Commands.NpmPackage(copy.App) is { } package => $"https://registry.npmjs.org/-/package/{package}/dist-tags",
        _ => null,
    };

    /// The version that is out for each copy that is older than it, by its file. Complete is false when an address gave no answer.
    public static Task<(IReadOnlyDictionary<string, string> Newer, bool Complete)> NewerAsync(IReadOnlyList<CommandCopy> copies, string root, CancellationToken cancel = default) =>
        NewerAsync(copies, Path.Combine(root, FileName), DateTimeOffset.Now, address => web.GetStringAsync(address, cancel));

    /// <param name="get">Reads an address, so that a test can stand in for the makers.</param>
    internal static async Task<(IReadOnlyDictionary<string, string> Newer, bool Complete)> NewerAsync(IReadOnlyList<CommandCopy> copies, string file, DateTimeOffset now, Func<string, Task<string>> get)
    {
        var asked = Read(file);
        var wanted = copies.Where(c => Parts(c.Version) is not null).Select(c => (Copy: c, Address: AddressOf(c)!)).Where(c => c.Address is not null).ToList();
        // A clock that was set back would otherwise keep an answer for good.
        bool IsFresh(Answer its) => now >= its.At && now - its.At < (its.Version is null ? AgainAfterFailure : Every);
        var due = wanted.Select(w => w.Address).Distinct().Where(a => !(asked.TryGetValue(a, out var its) && IsFresh(its))).ToList();
        async Task<string?> AskAsync(string address)
        {
            try { return VersionIn(await get(address)); }
            catch (Exception e) when (e is HttpRequestException or IOException or TimeoutException or OperationCanceledException or OfflineException) { return null; }
        }
        var answers = await Task.WhenAll(due.Select(AskAsync));
        foreach (var (address, version) in due.Zip(answers)) asked[address] = new(now, version);
        if (due.Count > 0) Write(file, asked.Where(a => IsFresh(a.Value)).ToDictionary());
        var newer = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (copy, address) in wanted) if (asked[address].Version is { } its && IsNewer(its, copy.Version)) newer[copy.File] = its;
        return (newer, wanted.All(w => asked[w.Address].Version is not null));
    }

    /// Out of a number alone, npm's list of tags, or a list of files. Null for anything else, such as the page of a proxy, and for a version that is only a test.
    internal static string? VersionIn(string answer)
    {
        var text = answer.Trim();
        if (text.StartsWith('{'))
            try
            {
                using var read = JsonDocument.Parse(text);
                text = new[] { "latest", "version", "tag_name" }.Select(n => read.RootElement.TryGetProperty(n, out var its) && its.ValueKind == JsonValueKind.String ? its.GetString() : null).FirstOrDefault(t => t is not null) ?? "";
                if (text.StartsWith("rust-v", StringComparison.Ordinal)) text = text["rust-v".Length..];
            }
            catch (JsonException) { return null; }
        return Parts(text) is { IsTest: false } ? text : null;
    }

    public static bool IsNewer(string version, string? than) => Parts(version) is { } its && Parts(than) is { } other
        && (its.Number > other.Number || its.Number == other.Number && !its.IsTest && other.IsTest);

    private static (Version Number, bool IsTest)? Parts(string? version) => version is not null && Whole().Match(version) is { Success: true } m && Version.TryParse(m.Groups[1].Value, out var number) ? (number, m.Groups[2].Success) : null;
    [GeneratedRegex(@"^(\d{1,9}\.\d{1,9}\.\d{1,9})(-[0-9A-Za-z.-]{1,60})?$")] private static partial Regex Whole();

    private static Dictionary<string, Answer> Read(string file)
    {
        try { return JsonSerializer.Deserialize<Dictionary<string, Answer?>>(File.ReadAllBytes(file))?.Where(a => a.Value is not null && (a.Value.Version is null || Parts(a.Value.Version) is not null)).ToDictionary(a => a.Key, a => a.Value!) ?? []; }
        // It is only asked again then.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }

    private static void Write(string file, Dictionary<string, Answer> answers)
    {
        try { Files.WriteAtomic(file, JsonSerializer.SerializeToUtf8Bytes(answers)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
