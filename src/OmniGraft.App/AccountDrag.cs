using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace OmniGraft.App;

/// <summary>Drags an account to another place among those of its app. Only the person's own order can be changed, so nothing is
/// dragged while the list is sorted by something else. Points are those in the part that scrolls.</summary>
internal sealed class AccountDrag
{
    /// So far beside the accounts of the app, it still counts as at their edge.
    private const double Near = 24, Edge = 36;
    /// Half of the line, and a little.
    private const double Line = 3;

    private readonly MainModel model;
    private readonly ScrollViewer scroller;
    private readonly DispatcherTimer scrolling = new() { Interval = TimeSpan.FromMilliseconds(30) };
    /// What a drag would begin with, what letting go would choose, and what has the line.
    private AccountRow? pressed, clicked, marked;
    private Point from, at;
    private bool isTouch;
    private Window? host;

    public AccountDrag(MainModel model, ScrollViewer scroller)
    {
        (this.model, this.scroller) = (model, scroller);
        // Comes before Press, and also when the press isn't on a row.
        scroller.PreviewMouseLeftButtonDown += (_, _) => pressed = clicked = null;
        // Let go out there, it isn't told here.
        scroller.MouseLeave += (_, _) => clicked = null;
        scroller.PreviewMouseMove += (_, e) =>
        {
            if (pressed is null && clicked is null && Dragged is null) return;
            if (e.LeftButton != MouseButtonState.Pressed) Cancel(); else Over(e.GetPosition(scroller));
        };
        scroller.PreviewMouseLeftButtonUp += (_, e) =>
        {
            pressed = null;
            if (Dragged is null) return;
            // Or it would also choose the account under the mouse.
            e.Handled = true;
            _ = DropAsync();
        };
        scroller.LostMouseCapture += (_, e) => { if (e.OriginalSource == scroller) Cancel(); };
        scroller.ScrollChanged += (_, e) => { if (Dragged is not null) Look(); else if (isTouch && e.VerticalChange != 0) clicked = null; };
        scrolling.Tick += (_, _) =>
        {
            var by = at.Y < Edge ? -1 : at.Y > scroller.ViewportHeight - Edge ? 1 : 0;
            if (by != 0) scroller.ScrollToVerticalOffset(scroller.VerticalOffset + by * 12);
        };
    }

    public AccountRow? Dragged { get; private set; }
    /// Where it would land, or null when it would stay.
    public (AccountRow Beside, bool After)? Spot { get; private set; }

    /// A finger only chooses, as its swipe scrolls the list.
    public void Press(AccountRow row, Point point, bool isTouch = false) => (pressed, clicked, from, this.isTouch) = (row.ShowsMove && !isTouch ? row : null, row, point, isTouch);

    /// The button went up on a row. Only a press that began on it, and that didn't become a drag, chooses it.
    public bool Chooses(AccountRow row)
    {
        var chooses = clicked == row;
        clicked = null;
        return chooses;
    }

    public void Over(Point point)
    {
        at = point;
        if (Dragged is null)
        {
            // A click by a hand that isn't still is a click.
            if (pressed is null || Math.Abs(point.X - from.X) < 2 * SystemParameters.MinimumHorizontalDragDistance && Math.Abs(point.Y - from.Y) < 2 * SystemParameters.MinimumVerticalDragDistance) return;
            (Dragged, pressed, clicked) = (pressed, null, null);
            Dragged.IsDragged = true;
            (scroller.ForceCursor, host) = (true, Window.GetWindow(scroller));
            if (host is not null) host.PreviewKeyDown += Key;
            scroller.CaptureMouse();
            scrolling.Start();
        }
        Look();
    }

    /// Without a mouse, for pictures.
    internal void Hold(AccountRow row, AccountRow beside, bool after, bool upright)
    {
        (Dragged, row.IsDragged, Spot) = (row, true, (beside, after));
        Mark(upright);
    }

    private void Look()
    {
        if (Dragged is not { } row) return;
        var group = model.Groups.First(g => g.Provider == row.Provider);
        // Removed, or sorted anew, meanwhile.
        if (!row.ShowsMove || !group.Listed.Contains(row)) { Cancel(); return; }
        var spot = SpotAt(PlacesOf(group), new(0, 0, scroller.ViewportWidth, scroller.ViewportHeight), at, group.Listed.TakeWhile(r => !r.IsExtra).Count());
        scroller.Cursor = spot is null ? Cursors.No : Cursors.SizeAll;
        Spot = spot is { } s ? Landing(group.Listed, row, s.Index, s.After) : null;
        Mark(spot?.Upright == true);
    }

    private void Mark(bool upright)
    {
        if (marked is not null && marked != Spot?.Beside) marked.Drop = Drop.None;
        marked = Spot?.Beside;
        if (marked is not null) marked.Drop = (Spot!.Value.After, upright) switch { (false, false) => Drop.Above, (true, false) => Drop.Below, (false, _) => Drop.Left, _ => Drop.Right };
    }

    private List<Rect> PlacesOf(AppGroup group)
    {
        var list = AccountsPage.Parts(scroller).OfType<ItemsControl>().First(i => i.ItemsSource == group.Listed);
        return group.Listed.Select(r => list.ItemContainerGenerator.ContainerFromItem(r) is UIElement { IsVisible: true } its && scroller.IsAncestorOf(its)
            ? its.TransformToAncestor(scroller).TransformBounds(new(its.RenderSize)) : Rect.Empty).ToList();
    }

    /// The place nearest to a point, before or after an account, and whether they stand beside each other, as cards do where there is room for two.
    /// Null when the point is away from all of them. Only where the line can be seen in the view, and never before the first ones that stay.
    internal static (int Index, bool After, bool Upright)? SpotAt(IReadOnlyList<Rect> places, Rect view, Point point, int stay = 0)
    {
        var seen = places.Select(p => Rect.Intersect(p, view)).ToList();
        var all = seen.Aggregate(Rect.Empty, Rect.Union);
        if (all.IsEmpty) return null;
        // Above or below the view the list scrolls, and the nearest place at that edge counts.
        point.Y = Math.Clamp(point.Y, view.Top, view.Bottom);
        all.Inflate(Near, Near);
        if (!all.Contains(point)) return null;
        var isBeside = places.Where(p => !p.IsEmpty).Select(p => p.Left).Distinct().Count() > 1;
        var spots = Enumerable.Range(0, places.Count).SelectMany(i => new[] { (Index: i, After: false), (Index: i, After: true) })
            .Where(s => !seen[s.Index].IsEmpty && (s.After || s.Index >= stay) && (isBeside ? seen[s.Index].Height >= Near : SideOf(s) is var y && y >= view.Top + Line && y <= view.Bottom - Line)).ToList();
        if (spots.Count == 0) return null;
        // First the account, then its nearer side. Where that can't be seen, the nearest one that can.
        var nearest = Enumerable.Range(0, places.Count).MinBy(i => Away(seen[i]));
        var spot = spots.OrderBy(s => s.Index == nearest ? 0 : 1).ThenBy(s => Away(seen[s.Index])).ThenBy(Off).First();
        return (spot.Index, spot.After, isBeside);

        double SideOf((int Index, bool After) s) => s.After ? places[s.Index].Bottom : places[s.Index].Top;
        double Off((int Index, bool After) s) => isBeside ? Math.Abs(point.X - (s.After ? places[s.Index].Right : places[s.Index].Left)) : Math.Abs(point.Y - SideOf(s));
        double Away(Rect r) => r.IsEmpty ? double.MaxValue : Math.Pow(Math.Max(0, Math.Max(r.Left - point.X, point.X - r.Right)), 2) + Math.Pow(Math.Max(0, Math.Max(r.Top - point.Y, point.Y - r.Bottom)), 2);
    }

    /// The app's own account stays first. Null when nothing would change.
    internal static (AccountRow Beside, bool After)? Landing(IReadOnlyList<AccountRow> rows, AccountRow row, int index, bool after)
    {
        after |= !rows[index].IsExtra;
        var (now, then) = (rows.ToList().IndexOf(row), index + (after ? 1 : 0));
        return then == now || then == now + 1 ? null : (rows[index], after);
    }

    public Task DropAsync()
    {
        var (row, spot) = (Dragged, Spot);
        Cancel();
        return row is null || spot is null ? Task.CompletedTask : model.MoveAsync(row, () => model.Groups.Any(g => g.Listed.Contains(spot.Value.Beside)) ? spot : null);
    }

    public void Cancel()
    {
        pressed = clicked = null;
        if (Dragged is null) return;
        Dragged.IsDragged = false;
        if (marked is not null) marked.Drop = Drop.None;
        (Dragged, marked, Spot) = (null, null, null);
        scrolling.Stop();
        if (host is not null) host.PreviewKeyDown -= Key;
        (scroller.ForceCursor, scroller.Cursor, host) = (false, null, null);
        if (scroller.IsMouseCaptured) scroller.ReleaseMouseCapture();
    }

    private void Key(object sender, KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Escape) return;
        e.Handled = true;
        Cancel();
    }
}

/// <summary>The side of an account at which a dragged one would land.</summary>
internal enum Drop { None, Above, Below, Left, Right }
