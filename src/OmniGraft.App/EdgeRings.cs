using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>How the mini window looks: a small window, or a slim panel with a ring for each account at an edge of the screen. Saved as numbers, so new ones come last.</summary>
internal enum MiniForm { Window, LeftEdge, RightEdge, TopEdge, BottomEdge }

/// <summary>How large the rings are. The first is the original.</summary>
internal enum RingSize { Medium, Small, Large }

/// <summary>What stands with each ring: its figure under it, or nothing but a sign on it when there is something to know.</summary>
internal enum RingLook { Figures, RingsOnly }

/// <summary>The measures of one ring and how they stand: side by side at the top and the bottom, below each other at the sides.</summary>
internal sealed record EdgeLook(RingSize Size, RingLook Look, bool IsFlat)
{
    public double Ring => Size switch { RingSize.Small => 32, RingSize.Large => 56, _ => 40 };
    public double Thickness => Size switch { RingSize.Small => 3, RingSize.Large => 6, _ => 4 };
    public double Mark => Size switch { RingSize.Small => 16, RingSize.Large => 28, _ => 20 };
    /// Wide enough for “Used up”.
    public double Width => HasFigure ? Size switch { RingSize.Small => 48, RingSize.Large => 72, _ => 56 } : Ring + 12;
    /// Never smaller than the smallest text there is.
    public double Font => Size == RingSize.Large ? 14 : 12;
    public bool HasFigure => Look == RingLook.Figures;
    public System.Windows.Controls.Orientation Along => IsFlat ? System.Windows.Controls.Orientation.Horizontal : System.Windows.Controls.Orientation.Vertical;
    public static EdgeLook Of(MainModel model) => new(model.MiniRingSize, model.MiniRingLook, model.MiniForm is MiniForm.TopEdge or MiniForm.BottomEdge);
}

/// <summary>The screen of the rings: which monitor it is, and a place on it in real pixels for when that monitor isn't found.</summary>
internal sealed record ScreenSpot(int Left, int Top)
{
    /// As ScreenNow has it. Not there in settings from before it was kept.
    public string? Id { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsUsable => Math.Abs((long)Left) < 1_000_000 && Math.Abs((long)Top) < 1_000_000;
}

internal enum RingState { Fine, Amber, Low, UsedUp, Old, Unknown }

/// <summary>One account at the edge. The ring is the tightest of the limits that the mini window shows for it, and Limits are all it has, that one first.</summary>
internal sealed record EdgeRing(string Key, Provider? Provider, string Letter, string? Colour, string Name, RingState State, double Bar, string Figure, IReadOnlyList<LimitRow> Limits, string Note, string Shared, bool StartsApp)
{
    public string? Picture { get; init; }
    public bool Equals(EdgeRing? other) => other is not null
        && (Key, Provider, Letter, Colour, Name, State, Bar, Figure) == (other.Key, other.Provider, other.Letter, other.Colour, other.Name, other.State, other.Bar, other.Figure)
        && (Note, Shared, StartsApp, Picture) == (other.Note, other.Shared, other.StartsApp, other.Picture) && Limits.SequenceEqual(other.Limits);
    public override int GetHashCode() => (Key, Figure, Note).GetHashCode();

    /// Beside the figure, so that a state never depends on its colour: the caution sign, or a clock.
    public string Sign => State switch { RingState.Low => "\uE7BA", RingState.Old => "\uE823", _ => "" };
    /// On the ring itself where no figure stands under it. Without the words “Used up”, that needs a sign too.
    public string SignAlone => State == RingState.UsedUp ? "\uE7BA" : Sign;
    /// The ends of a ring look alike, so only nothing looks empty and only everything looks full.
    public double Arc => Bar is <= 0 or >= 100 ? Math.Clamp(Bar, 0, 100) : Math.Clamp(Bar, 4, 96);
    public bool HasApp => Provider is not null;
    /// Of a made-up account.
    public bool IsDemo { get; init; }
    public string Spoken => string.Join(". ", new[] { IsDemo ? DemoMark.Spoken : "", Name, State is RingState.UsedUp ? Phrase.Of("Used up") : "", Note.TrimEnd('.') }.Concat(Limits.Select(l => l.Spoken)).Append(Shared.TrimEnd('.')).Where(t => t.Length > 0));
    public override string ToString() => Spoken;
}

/// <summary>Stays while what it shows changes, so that details that are being read stay open and the keyboard stays where it is.</summary>
internal sealed class EdgeLine(EdgeRing ring, EdgeLook look) : Observable
{
    public EdgeRing Ring { get => ring; set => Set(ref ring, value); }
    public EdgeLook Look { get => look; set => Set(ref look, value); }
    public override string ToString() => ring.Spoken;
}

internal static class EdgeRings
{
    /// Never empty: without an account, one ring says why.
    public static IReadOnlyList<EdgeRing> Of(MainModel model)
    {
        var all = new List<EdgeRing>();
        foreach (var (row, shown) in MiniLimits.Rows(model)) all.Add(Of(row, shown, all.Count > 0 && all[^1].Provider != shown.Provider));
        if (all.Count == 0) all.Add(new("", null, "", null, Phrase.Of("Nothing to show"), RingState.Unknown, 0, "?", [], MiniLimits.WhyNone(model), "", false));
        return model.Scene is null ? all : [.. all.Select(r => r with { IsDemo = true })];
    }

    private static EdgeRing Of(AccountRow row, MiniAccount shown, bool startsApp)
    {
        var limit = shown.Limits.MinBy(l => l.Remaining);
        var isStopped = row.IsCurrent && row.Newest.Stopped is not null;
        var state = limit is null ? RingState.Unknown
            // As the list says "As of" then.
            : !row.IsCurrent || row.AtWork || row.PanelAge.Length > 0 ? RingState.Old
            // Nothing can be used once the service has stopped the account, whatever its limits say.
            : isStopped || limit.Remaining <= 0 ? RingState.UsedUp
            : limit.IsLow ? RingState.Low : limit.IsAmber ? RingState.Amber : RingState.Fine;
        var bar = isStopped && state == RingState.UsedUp ? limit!.ShowsUsed ? 100 : 0 : limit?.Bar ?? 0;
        return new(MainModel.Key(row.Account), row.Account.Provider, row.Letter, row.Colour, shown.Name, state, bar, state switch { RingState.Unknown => "?", RingState.UsedUp => Phrase.Of("Used up"), _ => limit!.Short },
            // Without the mark for even use, whose explanation would take more room than the limits.
            limit is null ? [] : [.. row.AllLimits.OrderBy(l => !ReferenceEquals(l, limit)).Select(l => l with { Pace = null })], string.Join("\n", new[] { shown.Note, shown.Details, row.PanelAge }.Where(t => t.Length > 0).Distinct()), row.PanelShared, startsApp) { Picture = row.Picture };
    }
}

/// <summary>Where the panel stands. Only with numbers, so that it can be tried with screens that aren't there.</summary>
internal static class EdgePlace
{
    /// Room above and below it, which also leaves the edge to a taskbar that hides itself.
    public const int Gap = 12;

    /// The screen that was chosen, also when it was moved. While it is gone, the nearest one. Without a choice, the main one, which comes first.
    public static ScreenNow ScreenFor(IReadOnlyList<ScreenNow> screens, ScreenSpot? spot) =>
        spot is null ? screens[0] : spot.Id is { Length: > 0 } id && screens.FirstOrDefault(s => s.Id == id) is { } same ? same : screens.First(s => s.Whole == new ScreenBox(spot.Left, spot.Top, 1, 1).On([.. screens.Select(x => x.Whole)]));

    /// In the middle of the edge, beside a taskbar that stands there.
    public static (int Left, int Top) At(ScreenNow screen, MiniForm edge, int width, int height)
    {
        var (area, across, down) = (screen.Area, Math.Max(0, (screen.Area.Width - width) / 2), Math.Max(0, (screen.Area.Height - height) / 2));
        return edge switch
        {
            MiniForm.RightEdge => (area.Right - width, area.Top + down),
            MiniForm.TopEdge => (area.Left + across, area.Top),
            MiniForm.BottomEdge => (area.Left + across, area.Bottom - height),
            _ => (area.Left, area.Top + down),
        };
    }

    public static double MostHeight(ScreenNow screen) => Math.Max(100, screen.Area.Height / screen.Scale - 2 * Gap);
    public static double MostWidth(ScreenNow screen) => Math.Max(100, screen.Area.Width / screen.Scale - 2 * Gap);

    /// The main screen has no place of its own, so that the panel goes with it.
    public static IReadOnlyList<Choice<ScreenSpot?>> Choices(IReadOnlyList<ScreenNow> screens)
    {
        var others = screens.Skip(1).OrderBy(s => s.Whole.Left).ThenBy(s => s.Whole.Top).ToList();
        return [new(null, Phrase.Of("The main screen")), .. others.Select((s, i) => new Choice<ScreenSpot?>(SpotOf(s), string.Join(Phrase.Comma, others.Count == 1 ? Phrase.Of("Other screen") : Phrase.Of($"Screen {i + 2}"), Side(s.Whole, screens[0].Whole), Phrase.Of($"{s.Whole.Width} × {s.Whole.Height}"))))];
    }

    /// Seen from the main screen, as two of the same size can't be told apart otherwise.
    private static string Side(ScreenBox its, ScreenBox main) => its.Left >= main.Right ? Phrase.Of("right", "a screen") : its.Right <= main.Left ? Phrase.Of("left", "a screen") : its.Top >= main.Bottom ? Phrase.Of("below", "a screen") : Phrase.Of("above", "a screen");

    public static ScreenSpot SpotOf(ScreenNow screen) => new(screen.Whole.Left + screen.Whole.Width / 2, screen.Whole.Top + screen.Whole.Height / 2) { Id = screen.Id.Length > 0 ? screen.Id : null };
}
