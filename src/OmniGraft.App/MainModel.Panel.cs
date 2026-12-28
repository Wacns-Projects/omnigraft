using System.Collections.ObjectModel;
using System.Text.Json.Serialization;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>What the accounts in the panel by the clock stand under.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PanelGrouping>))]
internal enum PanelGrouping { App, Tag, Nothing }

/// <summary>Whether an account in the panel has all of its limits or only the one that counts.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PanelSize>))]
internal enum PanelSize { Roomy, Compact }

/// <summary>Accounts that stand together in the panel by the clock. Without a label they are all there are.</summary>
internal sealed class PanelGroup(string key) : Observable
{
    private string label = "";
    public string Key => key;
    public string Label { get => label; set => Set(ref label, value); }
    /// Only for the accounts of one app, whose colour then stands beside the label.
    public Provider? Provider { get; init; }
    public bool HasApp => Provider is not null;
    public ObservableCollection<AccountRow> Rows { get; } = [];
    public string Spoken => label.Length > 0 ? label : Phrase.Of("Accounts");
    public override string ToString() => Spoken;
}

/// What the panel by the clock shows. It goes by the settings only, never by a search or filter of the main window.
internal sealed partial class MainModel
{
    internal static string Untagged => Phrase.Of("Without a tag");

    public PanelGrouping PanelGrouping { get => Settings.PanelGrouping; set => Choose(() => Settings.PanelGrouping = value); }
    public PanelSize PanelSize { get => Settings.PanelSize; set => Choose(() => Settings.PanelSize = value); }
    public ObservableCollection<PanelGroup> PanelGroups { get; } = [];
    /// What a choice leads to that can't be seen beside it.
    public string PanelNote { get; private set; } = "";

    private void ArrangePanel()
    {
        var rows = Rows.Where(r => r.ShowsInPanel).ToList();
        // While names are hidden there are no tags either, and one big group “without a tag” would say nothing.
        var hasTags = rows.Any(r => r.Tags.Count > 0);
        var by = Settings.PanelGrouping == PanelGrouping.Tag && !hasTags ? PanelGrouping.App : Settings.PanelGrouping;
        var note = Settings.PanelGrouping != PanelGrouping.Tag ? "" : hasTags ? Phrase.Of("An account stands under its first tag")
            : HiddenNames.Hides ? Phrase.Of("By app while names are hidden, as tags are hidden too") : Phrase.Of("By app until an account has a tag. “Colour, tags and note…” of an account adds one");
        if (note != PanelNote) { PanelNote = note; Changed(nameof(PanelNote)); }
        foreach (var row in rows) row.ShowInPanel(namesApp: by != PanelGrouping.App, isCompact: Settings.PanelSize == PanelSize.Compact);

        List<(string Key, string Label, Provider? App, List<AccountRow> Rows)> wanted = by switch
        {
            PanelGrouping.App => [.. rows.GroupBy(r => r.Provider).Select(g => ($"{g.Key}", Providers.Label(g.Key), (Provider?)g.Key, g.ToList()))],
            // Each once, as figures that stand there twice could be added up.
            PanelGrouping.Tag => [.. Sorted(rows.SelectMany(r => r.Tags.Take(1))).Select(t => ("#" + t.ToUpperInvariant(), "#" + t, (Provider?)null, rows.Where(r => r.Tags.Count > 0 && AccountTags.Same.Equals(r.Tags[0], t)).ToList())),
                .. rows.Where(r => r.Tags.Count == 0).ToList() is { Count: > 0 } others ? [("#", Untagged, (Provider?)null, others)] : Array.Empty<(string, string, Provider?, List<AccountRow>)>()],
            _ => rows.Count > 0 ? [("", "", null, rows)] : [],
        };
        // A group that stays is the same one, or the keyboard would lose its button each time figures come.
        PanelGroups.Follow([.. wanted.Select(w => PanelGroups.FirstOrDefault(g => g.Key == w.Key) ?? new PanelGroup(w.Key) { Provider = w.App })]);
        foreach (var (group, its) in PanelGroups.Zip(wanted)) { group.Label = its.Label; group.Rows.Follow(its.Rows); }
    }
}
