using System.Text.Json.Serialization;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>What a widget on the desktop shows. Saved as numbers, so new ones come last.</summary>
internal enum WidgetKind { Accounts, Limits, Figure, Past }

internal enum ScreenCorner { TopLeft, TopRight, BottomLeft, BottomRight }

/// <summary>Where a widget was put on one screen: from the upper left corner of that screen, in real pixels.</summary>
internal sealed record WidgetSpot(string Screen, int Left, int Top);

/// <summary>A widget that the person put on the desktop. The account is the key of one, and the limit the service's own name for it.</summary>
internal sealed record DeskWidget(string Id, WidgetKind Kind, string Account = "", string Limit = "")
{
    /// One for each screen it was on, the last one at the end. So it goes back to a screen that was away.
    public IReadOnlyList<WidgetSpot> Spots { get; init; } = [];

    public static bool NeedsAccount(WidgetKind kind) => kind != WidgetKind.Accounts;
    public static bool NeedsLimit(WidgetKind kind) => kind is WidgetKind.Figure or WidgetKind.Past;

    [JsonIgnore]
    public bool IsUsable => Id is { Length: > 0 } && Enum.IsDefined(Kind) && Account is not null && Limit is not null && Spots is not null
        && (!NeedsAccount(Kind) || Account.Length > 0) && (!NeedsLimit(Kind) || Limit.Length > 0) && Spots.All(s => s is { Screen: not null } && Math.Abs((long)s.Left) < 1_000_000 && Math.Abs((long)s.Top) < 1_000_000);

    public DeskWidget At(WidgetSpot spot) => this with { Spots = [.. Spots.Where(s => s.Screen != spot.Screen), spot] };
}

/// <summary>What stands in a widget now. The note says what the figures don't.</summary>
internal sealed record WidgetView(string Title, AccountRow? Row, IReadOnlyList<MiniAccount> Accounts, LimitRow? Limit, string LimitName, string Note);

internal static class DeskWidgets
{
    public const int Most = 20;

    public static WidgetView Of(DeskWidget widget, MainModel model)
    {
        if (widget.Kind == WidgetKind.Accounts)
        {
            var all = MiniLimits.Lowests(model);
            return new(Phrase.Of("Accounts"), null, all, null, "", all.Count == 0 ? MiniLimits.WhyNone(model) : "");
        }
        if (MiniLimits.RowOf(model, widget.Account) is not { } row)
            return new(Phrase.Of("Account not shown"), null, [], null, "", model.ShowsLoading ? Phrase.Of("Loading…") : model.LoadError.Length > 0 ? model.LoadError : Phrase.Of("This account isn’t in OmniGraft’s list now."));
        var name = MiniLimits.NameOf(row);
        var (note, _) = MiniLimits.NoteOf(row, model.Now);
        if (widget.Kind == WidgetKind.Limits)
            return new(name, row, [new(row.Account.Provider, row.Letter, row.Colour, name, row.AllLimits, "", "") { Picture = row.Picture }], null, "", row.AllLimits.Count == 0 && note.Length == 0 ? Phrase.Of("No limits yet.") : note);
        var limit = row.AllLimits.Zip(row.Chosen).FirstOrDefault(l => l.Second.Limit.Name == widget.Limit).First;
        return new(name, row, [], limit, limit?.Name ?? Wording.LimitName(widget.Limit), limit is null && note.Length == 0 ? Phrase.Of("This limit isn’t there now.") : note);
    }

    public static string NameOf(WidgetKind kind) => kind switch
    {
        WidgetKind.Limits => Phrase.Of("All limits of one account"),
        WidgetKind.Figure => Phrase.Of("One limit as a large figure"),
        WidgetKind.Past => Phrase.Of("The past of one limit"),
        _ => Phrase.Of("The lowest limit of each account"),
    };

    /// One for each kind of accounts and limits that are there.
    public static string NameOf(DeskWidget widget, MainModel model) => widget.Kind == WidgetKind.Accounts ? NameOf(widget.Kind)
        : Of(widget, model) is var its && DeskWidget.NeedsLimit(widget.Kind) ? string.Join(Phrase.Comma, its.Title, its.LimitName, widget.Kind == WidgetKind.Past ? Phrase.Of("past", "of a limit") : Phrase.Of("figure", "of a limit"))
        : string.Join(Phrase.Comma, its.Title, Phrase.Of("all limits"));

    /// A screen that has no name of its own is known by its place.
    public static string KeyOf(ScreenNow screen) => screen.Id.Length > 0 ? screen.Id : screen.Name;

    /// Where it was put last, on a screen that is there. Null for a new one, and while all of its screens are away.
    public static (ScreenNow Screen, WidgetSpot Spot)? Place(DeskWidget widget, IReadOnlyList<ScreenNow> screens)
    {
        foreach (var spot in widget.Spots.Reverse()) if (screens.FirstOrDefault(s => KeyOf(s) == spot.Screen) is { } screen) return (screen, spot);
        return null;
    }

    /// The first room beside a corner that no other widget has: below it, or above it from the lower ones, and then in the next column.
    public static ScreenBox Free(ScreenBox area, int width, int height, int gap, ScreenCorner corner, IReadOnlyList<ScreenBox> others)
    {
        var (right, low) = (corner is ScreenCorner.TopRight or ScreenCorner.BottomRight, corner is ScreenCorner.BottomLeft or ScreenCorner.BottomRight);
        var (left, top) = (right ? area.Right - gap - width : area.Left + gap, low ? area.Bottom - gap - height : area.Top + gap);
        for (var x = left; x >= area.Left && x + width <= area.Right; x += right ? -(width + gap) : width + gap)
            for (var y = top; y >= area.Top && y + height <= area.Bottom;)
            {
                var box = new ScreenBox(x, y, width, height);
                if (others.Where(o => o.And(box) is { Width: > 0, Height: > 0 }).ToList() is not { Count: > 0 } hit) return box;
                y = low ? hit.Min(o => o.Top) - gap - height : hit.Max(o => o.Bottom) + gap;
            }
        return new ScreenBox(left, top, width, height).Inside(area);
    }
}
