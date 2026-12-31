using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OmniGraft.Core;

[JsonConverter(typeof(JsonStringEnumConverter<Repeats>))]
public enum Repeats { Once, Daily, Workdays, Weekly }

[JsonConverter(typeof(JsonStringEnumConverter<PlannedEnd>))]
public enum PlannedEnd { None, Done, Failed, Missed }

/// <summary>A prompt that goes to an account at a time of the person's own clock. Account is as in limits.json, and only Created tells a new one in the same folder from it.
/// Next is when it is due, or null when nothing is to come. Said is the beginning of the last answer; all of it is in the conversation.</summary>
public sealed record PlannedWork(Guid Id, string Name, AccountLink Account, string Folder, string Prompt, DateTime At, Repeats Repeats)
{
    public const int LongestName = 100, LongestSaid = 2000, MostMinutes = 240;
    public bool MayChange { get; init; }
    public int Minutes { get; init; } = 30;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public DateTimeOffset? Next { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public DateTimeOffset? Last { get; init; }
    public PlannedEnd Ended { get; init; }
    public string Said { get; init; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Session { get; init; }

    [JsonIgnore] public bool IsOn => Next is not null;

    /// The first time after a moment. A time that the clocks skip in spring is taken an hour later.
    public DateTimeOffset? After(DateTimeOffset moment, TimeZoneInfo zone)
    {
        for (var (day, tries) = (Repeats == Repeats.Once || At.Date > TimeZoneInfo.ConvertTime(moment, zone).Date ? At.Date : TimeZoneInfo.ConvertTime(moment, zone).Date, 0); tries < 9; (day, tries) = (day.AddDays(1), tries + 1))
        {
            if (Repeats == Repeats.Workdays && (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) || Repeats == Repeats.Weekly && day.DayOfWeek != At.DayOfWeek) continue;
            var local = DateTime.SpecifyKind(day + At.TimeOfDay, DateTimeKind.Unspecified);
            if (zone.IsInvalidTime(local)) local = local.AddHours(1);
            var its = new DateTimeOffset(local, zone.GetUtcOffset(local));
            if (its > moment) return its;
            if (Repeats == Repeats.Once) return null;
        }
        return null;
    }

    /// Switched on or changed. What is past already stays off.
    public PlannedWork Set(DateTimeOffset now, TimeZoneInfo zone) => this with { Next = After(now, zone) };

    /// Before it begins, so that a crash or a second start can't run it again.
    public PlannedWork Begun(DateTimeOffset now, TimeZoneInfo zone) => this with { Last = now, Next = Next is null ? null : After(now, zone), Ended = PlannedEnd.None, Said = "", Session = null };
    public PlannedWork Done(AgentAnswer answer) => this with { Ended = answer.Done ? PlannedEnd.Done : PlannedEnd.Failed, Said = answer.Text.Length > LongestSaid ? answer.Text[..LongestSaid] + "…" : answer.Text, Session = answer.Session };
    public PlannedWork Failed(string why) => this with { Ended = PlannedEnd.Failed, Said = why };
    public PlannedWork Missed(DateTimeOffset now, TimeZoneInfo zone) => this with { Last = Next, Next = After(now, zone), Ended = PlannedEnd.Missed, Said = "", Session = null };

    /// While the PC slept or OmniGraft was closed, the moment may be long gone: a morning summary in the evening helps nobody.
    public static readonly TimeSpan StillRuns = TimeSpan.FromHours(1);
}

/// <summary>The planned prompts, in planned.json beside accounts.json. They run only while OmniGraft does.</summary>
public sealed class PlannedWorks(string root)
{
    public const string FileName = "planned.json";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly Lock gate = new();
    private string Place => Path.Combine(root, FileName);

    public IReadOnlyList<PlannedWork> Load()
    {
        try
        {
            lock (gate)
            {
                if (Files.ReadIfThere(Place, new UTF8Encoding(false, throwOnInvalidBytes: true)) is not { } text) return [];
                var list = JsonSerializer.Deserialize<List<PlannedWork>>(text, Json);
                return list is not null && list.All(IsUsable) && list.DistinctBy(p => p.Id).Count() == list.Count ? list : throw new JsonException();
            }
        }
        catch (Exception e) when (e is JsonException or DecoderFallbackException or IOException or UnauthorizedAccessException)
        {
            throw new GraftException(Phrase.Of($"{Place} can’t be read, so nothing planned runs. Fix it or move it aside."));
        }
    }

    private static bool IsUsable(PlannedWork? p) => p is { Name: not null, Account.Key: not null, Folder: not null, Prompt.Length: > 0, Said: not null, Minutes: >= 1 and <= PlannedWork.MostMinutes }
        && p.Id != Guid.Empty && Enum.IsDefined(p.Repeats) && Enum.IsDefined(p.Ended);

    public void Save(IReadOnlyList<PlannedWork> list)
    {
        lock (gate)
        {
            // Never written over one that can't be read.
            Load();
            try { Files.WriteAtomic(Place, JsonSerializer.Serialize(list, Json)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of("The list of planned tasks couldn’t be saved.") + " " + e.Message); }
        }
    }
}
