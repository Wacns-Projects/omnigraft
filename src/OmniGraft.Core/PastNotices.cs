using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OmniGraft.Core;

/// <summary>What a notification was about. A newer version can have others.</summary>
public static class NoticeKind
{
    public const string Limit = "limit", Budget = "budget", Update = "update", ClaudeUpdate = "claude-update", Agent = "agent", Settings = "settings";
}

/// <summary>Where a notification leads, when its kind doesn't say.</summary>
public static class NoticeAbout
{
    public const string Usage = "usage";
}

/// <summary>Why a notification wasn't shown when it came. A newer version can have others.</summary>
public static class HeldBy
{
    public const string QuietHours = "quiet-hours", InFront = "in-front", Muted = "muted";
}

/// <summary>A time that the text goes on with, kept apart because it reads differently later. Kind is a word of the app.</summary>
public sealed record NoticeTime(string Kind, DateTimeOffset At);

/// <summary>A notification of the past. The words are text and not one of a few values, so that what a newer version wrote can still be shown.</summary>
public sealed record PastNotice(Guid Id, DateTimeOffset At, string Kind, string Title, string Text)
{
    /// Null when it was shown at once.
    public string? Held { get; init; }
    /// As in Providers.Key.
    public string? App { get; init; }
    /// The account, as PastNotices.MarkOf has it. Neither its name nor its folder, which has its first name, is saved: either can be made from an email address,
    /// and a name can be one the person has given up.
    public string? Account { get; init; }
    /// As the service calls it.
    public string? Limit { get; init; }
    /// The page it leads to, when that isn't the one of its account. A newer version can have others.
    public string? About { get; init; }
    public IReadOnlyList<NoticeTime>? Times { get; init; }
    /// Since when it is too old, by the clock of the PC. Null while it isn't.
    public DateTimeOffset? Old { get; init; }
    /// What a newer version knows besides. It is written back as it was.
    [JsonExtensionData] public Dictionary<string, JsonElement>? More { get; init; }
}

/// <summary>The last notifications, in notices.jsonl beside accounts.json, with a line for each.</summary>
public sealed class PastNotices(string root)
{
    /// SureDays is how long one has to stay too old before it is deleted. By then a wrong clock has been noticed.
    public const int KeptDays = 30, SureDays = 7, Most = 200;
    /// Windows corrects its clock by a little now and then.
    private static readonly TimeSpan Ahead = TimeSpan.FromMinutes(5);
    private const int LongestTitle = 120, LongestText = 600;
    private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    private readonly Lock gate = new();
    private string Place => Path.Combine(root, "notices.jsonl");

    /// By which an account is found again. Another one that is made later in the same folder has another.
    public static string MarkOf(Account account) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{Figures.KeyOf(account)}|{account.Created.UtcDateTime:O}")))[..16];

    /// The newest first. What is too old, or seems to be from the future, is only left out, and can still be deleted by its Id. Whole is false when a part couldn't be read, which costs only itself.
    public (IReadOnlyList<PastNotice> Notices, bool Whole, IReadOnlyList<Guid> LeftOut) Load(DateTimeOffset now)
    {
        lock (gate)
        {
            var (all, whole) = Read();
            var shown = all.ToLookup(n => n.At <= now + Ahead && !IsOld(n, now));
            return (shown[true].Reverse().OrderByDescending(n => n.At).ToList(), whole, shown[false].Select(n => n.Id).ToList());
        }
    }

    /// Adds these, and drops what is too old or too much. With none, it only does the latter.
    public void Add(IReadOnlyList<PastNotice> notices, DateTimeOffset now)
    {
        lock (gate)
        {
            // A file that is there and can't be opened throws, so it is never written over.
            var (all, whole) = Read();
            var kept = Kept([.. all, .. notices.Select(n => n with { Title = Cut(n.Title, LongestTitle), Text = Cut(n.Text, LongestText) })], now).ToList();
            if (notices.Count > 0 || !whole || !kept.SequenceEqual(all)) Write(kept);
        }
    }

    /// Deletes these, and no others that have come since.
    public void Remove(IReadOnlySet<Guid> ids)
    {
        lock (gate)
        {
            var left = Read().All.Where(n => !ids.Contains(n.Id)).ToList();
            if (left.Count > 0) { Write(left); return; }
            try { Files.Retry(() => { File.Delete(Place); return true; }); }
            catch (DirectoryNotFoundException) { }
        }
    }

    private void Write(IEnumerable<PastNotice> notices) => Files.WriteAtomic(Place, string.Concat(notices.Select(n => JsonSerializer.Serialize(n, Json) + "\n")));

    private static bool IsOld(PastNotice notice, DateTimeOffset now) => now - notice.At >= TimeSpan.FromDays(KeptDays);

    /// The clock can be wrong, also by years, and be put right a minute later. So one that is too old is marked at first, and the mark goes when the clock says
    /// otherwise again. One from the future stays: either it was saved by a wrong clock, or the clock is wrong now.
    private static IEnumerable<PastNotice> Kept(IEnumerable<PastNotice> all, DateTimeOffset now) => all
        .Select(n => !IsOld(n, now) ? n.Old is null ? n : n with { Old = null } : n.Old is { } since && since <= now ? n : n with { Old = now })
        .Where(n => n.Old is not { } since || now - since < TimeSpan.FromDays(SureDays)).TakeLast(Most);

    private static string Cut(string text, int most) => text.Length <= most ? text : text[..(char.IsHighSurrogate(text[most - 2]) ? most - 2 : most - 1)] + "…";

    private (IReadOnlyList<PastNotice> All, bool Whole) Read()
    {
        string text;
        try { text = Files.Retry(() => File.ReadAllText(Place, Encoding.UTF8)); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return ([], true); }
        var (notices, whole) = (new List<PastNotice>(), true);
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            PastNotice? notice = null;
            try { notice = JsonSerializer.Deserialize<PastNotice>(line, Json); }
            catch (JsonException) { }
            if (notice is { Kind.Length: > 0, Title.Length: > 0, Text: not null } && notice.Times?.Any(t => t is not { Kind: not null }) != true) notices.Add(notice);
            else whole = false;
        }
        return (notices, whole);
    }
}
