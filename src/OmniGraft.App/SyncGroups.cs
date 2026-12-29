using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Which choices can be the same on several PCs. A choice that isn't listed here never leaves this PC and is never taken from another, also when it is in a backup.
/// So nothing that names a program, a file, an account or a screen is here, and nothing that would read, keep, show or connect to more on another PC without being asked there:
/// hidden names, conversations, agents and their warnings, dictation, the history, the log, updates and the internet.</summary>
internal static class SyncGroups
{
    public static readonly IReadOnlyList<SyncGroup> All =
    [
        new("look", true,
            [nameof(Settings.Theme), nameof(Settings.Scheme), nameof(Settings.OwnPage), nameof(Settings.OwnAccent), nameof(Settings.Accent), nameof(Settings.ClearColours), nameof(Settings.WindowBack), nameof(Settings.Font), nameof(Settings.LineSpace), nameof(Settings.Clock), nameof(Settings.NumberForm)]),
        new("lists", true,
            [nameof(Settings.Layout), nameof(Settings.Sort), nameof(Settings.AppOrder), nameof(Settings.PageOrder), nameof(Settings.HiddenPages), nameof(Settings.TrayStyle), nameof(Settings.PanelGrouping), nameof(Settings.PanelSize), nameof(Settings.TrayMenuOrder), nameof(Settings.HiddenTrayItems)]),
        new("limits", true,
            [nameof(Settings.ShowUsed), nameof(Settings.ShowCountdown), nameof(Settings.Rings), nameof(Settings.ShowPace), nameof(Settings.DaysOff), nameof(Settings.Limits), nameof(Settings.TightestFirst), nameof(Settings.ListOnce), nameof(Settings.AmberBelow), nameof(Settings.RedBelow)]),
        new("notices", true,
            [nameof(Settings.AlertBelow), nameof(Settings.AlertWhenUsedUp), nameof(Settings.AlertWhenBack), nameof(Settings.AlertWhenTooFast), nameof(Settings.AlertWhenMuchLeft), nameof(Settings.AlertBeforeExpiry), nameof(Settings.AlertBeforeSignInEnds), nameof(Settings.AlertWhenResetEarly), nameof(Settings.AlertWhenWorthChanges), nameof(Settings.QuietInFront), nameof(Settings.LimitSound)]),
        // These also hold back the warnings about agents, so each person ticks them.
        new("quiet", false, [nameof(Settings.MutedApps), nameof(Settings.QuietAtNight), nameof(Settings.QuietFrom), nameof(Settings.QuietTo), nameof(Settings.MuteSounds)]),
        new("pc", false,
            [nameof(Settings.Zoom), nameof(Settings.ShowMini), nameof(Settings.MiniForm), nameof(Settings.MiniOnTop), nameof(Settings.MiniSlides), nameof(Settings.MiniRingSize), nameof(Settings.MiniRingLook), nameof(Settings.ShowAtSignIn), nameof(Settings.QuitOnClose), nameof(Settings.WindowOnTop), nameof(Settings.OutOfTaskbar), nameof(Settings.ClickOpensWindow), nameof(Settings.HideTrayIcon), nameof(Settings.Keys), nameof(Settings.HiddenApps), nameof(Settings.RefreshEvery), nameof(Settings.OpenOnesMoreOften)]),
    ];

    private static readonly HashSet<string> known = [.. All.SelectMany(g => g.Properties)];
    public static bool Has(string property) => known.Contains(property);
    public static IReadOnlyList<string> Of(IEnumerable<string> groups) => [.. All.Where(g => groups.Contains(g.Key)).SelectMany(g => g.Properties)];

    private static readonly Lazy<IReadOnlyDictionary<string, JsonNode>> originals = new(() => Values(new()));
    public static bool IsOriginal(string property, JsonNode value) => originals.Value.TryGetValue(property, out var its) && JsonNode.DeepEquals(its, value);

    /// The choices as they can be sent. One that names a file of this PC, such as a sound of the person's own, isn't among them.
    public static IReadOnlyDictionary<string, JsonNode> Values(Settings settings) =>
        NewerChoices.Joined(SettingsBackup.Of(settings, [])).Where(s => s.Value is not null && known.Contains(s.Key)).ToDictionary(s => s.Key, s => s.Key == nameof(Settings.AppOrder) ? Whole(s.Value!) : s.Value!);

    /// The settings with one choice from elsewhere, or null when this version can't take it just as it is. SettingsBackup checks it like one from a backup.
    public static Settings? With(Settings settings, string property, JsonNode value)
    {
        if (!Has(property)) return null;
        try { return Taken(settings, property, value); }
        // Whatever it is, it costs only this choice.
        catch (Exception e) when (StrictJson.IsDamage(e) || e is ArgumentException or NotSupportedException or OverflowException) { return null; }
    }

    private static Settings? Taken(Settings settings, string property, JsonNode value)
    {
        var before = Values(settings);
        var from = new JsonObject(before.Select(b => KeyValuePair.Create(b.Key, (JsonNode?)b.Value.DeepClone()))) { [property] = value.DeepClone() };
        var next = SettingsBackup.Restored(settings, from, []);
        var after = Values(next);
        return after.TryGetValue(property, out var its) && JsonNode.DeepEquals(its, value) && before.All(b => b.Key == property || JsonNode.DeepEquals(b.Value, after.GetValueOrDefault(b.Key))) ? next : null;
    }

    // What can be in a file. The window asks for less.
    private const int LongestText = 100, LongestLabel = 30, MostItems = 300, LongestValue = 1 << 16;
    private static readonly JsonSerializerOptions compact = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// A value out of a file in the form this version has it, or null when it is none that anybody could have chosen in OmniGraft. Whether this version can take it is asked of With.
    public static JsonNode? Read(string property, JsonElement value)
    {
        try
        {
            if (Plain(value, isOurs: Has(property)) is not { } node || node.ToJsonString(compact).Length > LongestValue) return null;
            return property switch { nameof(Settings.Limits) => AreLimits(node) ? node : null, nameof(Settings.AppOrder) => Whole(node), _ => node };
        }
        // Half a character, for one.
        catch (Exception e) when (StrictJson.IsDamage(e)) { return null; }
    }

    /// Whether other PCs would take this value of ours. One that is too long, or has signs that they refuse, stays here.
    public static bool MayGo(string property, JsonNode value)
    {
        using var its = JsonDocument.Parse(value.ToJsonString());
        return Read(property, its.RootElement) is not null;
    }

    private static JsonNode? Plain(JsonElement its, bool isOurs)
    {
        switch (its.ValueKind)
        {
            case JsonValueKind.True or JsonValueKind.False: return JsonValue.Create(its.GetBoolean());
            case JsonValueKind.String: return its.GetString() is { } text && (!isOurs || IsText(text)) ? JsonValue.Create(text) : null;
            // One with a huge power can be read, but not compared.
            case JsonValueKind.Number: return its.TryGetInt64(out var whole) ? JsonValue.Create(whole) : its.TryGetDouble(out var number) && double.IsFinite(number) ? JsonValue.Create(number) : null;
            case JsonValueKind.Array:
                var list = new JsonArray();
                foreach (var one in its.EnumerateArray())
                    if (list.Count < MostItems && Plain(one, isOurs) is { } node) list.Add(node); else return null;
                return list;
            case JsonValueKind.Object:
                var all = new JsonObject();
                foreach (var one in its.EnumerateObject())
                    if (all.Count < MostItems && (!isOurs || IsText(one.Name)) && Plain(one.Value, isOurs) is { } node) all[one.Name] = node; else return null;
                return all;
            default: return null;
        }
    }

    /// Short, and without signs that nobody sees and that could make it look like something else: control signs, ends of lines and those that turn the direction.
    private static bool IsText(string text) => text.Length <= LongestText && !text.Any(c => char.IsControl(c) || c is '\u061C' or '\u200E' or '\u200F' or '\u2028' or '\u2029' or '\uFEFF' or (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069'));

    private static bool AreLimits(JsonNode node) => node is JsonArray all && all.All(l => l is JsonObject its && its[nameof(LimitChoice.App)] is JsonValue app && app.TryGetValue(out string? _) && its[nameof(LimitChoice.Name)] is JsonValue name && name.TryGetValue(out string? _)
        && (its[nameof(LimitChoice.Label)] is null || its[nameof(LimitChoice.Label)] is JsonValue label && label.TryGetValue(out string? text) && text.Length <= LongestLabel));

    /// An order from before OmniGraft knew the newest app is the same one with that app last, as the settings have it. A list with an app that this version doesn't know stays as it is.
    private static JsonNode Whole(JsonNode node)
    {
        if (node is not JsonArray all || all.Any(a => a is not JsonValue one || !one.TryGetValue(out string? name) || !Enum.GetNames<Provider>().Contains(name))) return node;
        var names = all.Select(a => a!.GetValue<string>()).ToList();
        return new JsonArray([.. names.Concat(Enum.GetNames<Provider>().Except(names)).Select(n => (JsonNode)n)]);
    }

    /// The names of the choices by which the person would be told less than before.
    public static IReadOnlyList<string> Fewer(Settings was, Settings now)
    {
        static int Hours(Settings its) => !its.QuietAtNight ? 0 : (its.QuietTo - its.QuietFrom + 1440) % 1440;
        List<string> less =
        [
            .. new[] { nameof(Settings.AlertWhenUsedUp), nameof(Settings.AlertWhenBack), nameof(Settings.AlertWhenTooFast), nameof(Settings.AlertWhenMuchLeft), nameof(Settings.AlertBeforeExpiry), nameof(Settings.AlertBeforeSignInEnds), nameof(Settings.AlertWhenResetEarly), nameof(Settings.AlertWhenWorthChanges) }.Where(p => IsOn(was, p) && !IsOn(now, p)),
            .. new[] { nameof(Settings.QuietAtNight), nameof(Settings.QuietInFront), nameof(Settings.MuteSounds) }.Where(p => !IsOn(was, p) && IsOn(now, p)),
        ];
        if (now.AlertBelow < was.AlertBelow) less.Add(nameof(Settings.AlertBelow));
        if (now.MutedApps.Except(was.MutedApps).Any()) less.Add(nameof(Settings.MutedApps));
        if (was.QuietAtNight && Hours(now) > Hours(was)) less.Add(was.QuietFrom != now.QuietFrom ? nameof(Settings.QuietFrom) : nameof(Settings.QuietTo));
        // No limit of an app that isn't in the list is read, and one that is read later is told later.
        if (now.HiddenApps.Except(was.HiddenApps).Any()) less.Add(nameof(Settings.HiddenApps));
        if (Wait(now) > Wait(was)) less.Add(nameof(Settings.RefreshEvery));
        if (was.OpenOnesMoreOften && !now.OpenOnesMoreOften) less.Add(nameof(Settings.OpenOnesMoreOften));
        return Names(less);
        static int Wait(Settings its) => its.RefreshEvery switch { Settings.OnlyByHand => int.MaxValue, Settings.WhenShown => int.MaxValue - 1, var minutes => minutes };
        static bool IsOn(Settings its, string property) => typeof(Settings).GetProperty(property)!.GetValue(its) is true;
    }

    /// The same for what comes later: only those whose groups aren't ticked at first, as the others are in the list of what came.
    public static IReadOnlyList<string> Muted(Settings was, Settings now) => [.. Fewer(was, now).Intersect(Names(Of(All.Where(g => !g.IsUsual).Select(g => g.Key))))];

    public static IReadOnlyList<string> Names(IEnumerable<string> properties) => [.. SettingsBackup.All.Where(k => properties.Contains(k.Property)).Select(k => k.Name)];
}
