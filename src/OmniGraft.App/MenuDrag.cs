using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace OmniGraft.App;

/// <summary>Drags a page to another place in the menu. A page is chosen when the button is let go, as a press can also be the beginning of a drag.
/// The rules are those of AccountDrag: a line shows the place, no line means it stays, and Escape gives up.</summary>
internal sealed class MenuDrag
{
    private readonly ListBox menu;
    private readonly Action<MenuPlace> choose;
    private readonly Action<MenuPlace, MenuPlace, bool> move;
    private MenuPlace? pressed, clicked, marked;
    private readonly EdgeScroll scrolling = new();
    private Point from, at;
    private Window? host;

    public MenuDrag(ListBox menu, Action<MenuPlace> choose, Action<MenuPlace, MenuPlace, bool> move)
    {
        (this.menu, this.choose, this.move) = (menu, choose, move);
        menu.PreviewMouseLeftButtonDown += (_, e) =>
        {
            pressed = clicked = null;
            if (LineAt(e.OriginalSource) is not { } line) return;
            // Or the list would open the page now, and each page that the mouse goes over.
            e.Handled = true;
            Press((MenuPlace)line.DataContext, e.GetPosition(menu), isTouch: e.StylusDevice is not null);
        };
        menu.PreviewMouseMove += (_, e) =>
        {
            if (pressed is null && Dragged is null) return;
            if (e.LeftButton != MouseButtonState.Pressed) Cancel(); else Over(e.GetPosition(menu));
        };
        menu.PreviewMouseLeftButtonUp += (_, e) =>
        {
            var its = clicked;
            if (Dragged is not null) { e.Handled = true; Let(); }
            else if (its is not null && LineAt(e.OriginalSource)?.DataContext == its) { e.Handled = true; Cancel(); this.choose(its); }
            else Cancel();
        };
        menu.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, _) => { if (Holder is not null) Look(); }));
        menu.LostMouseCapture += (_, e) => { if (e.OriginalSource == Holder) Cancel(); };
    }

    /// What has the mouse meanwhile.
    internal ScrollViewer? Holder { get; private set; }
    public MenuPlace? Dragged { get; private set; }
    /// Where it would land, or null when it would stay.
    public (MenuPlace Beside, bool After)? Spot { get; private set; }

    internal static ListBoxItem? LineAt(object source)
    {
        for (var part = source as DependencyObject; part is not null; part = part is Visual ? VisualTreeHelper.GetParent(part) : LogicalTreeHelper.GetParent(part))
            if (part is ListBoxItem { DataContext: MenuPlace } line) return line;
        return null;
    }

    /// One that is only there while it is open has no place of its own. A finger only chooses, as its swipe scrolls.
    public void Press(MenuPlace place, Point point, bool isTouch = false) => (clicked, pressed, from) = (place, place.IsLeftOut || isTouch ? null : place, point);

    public void Over(Point point)
    {
        at = point;
        if (Dragged is null)
        {
            // A click by a hand that isn't still is a click.
            if (pressed is null || Math.Abs(point.X - from.X) < 2 * SystemParameters.MinimumHorizontalDragDistance && Math.Abs(point.Y - from.Y) < 2 * SystemParameters.MinimumVerticalDragDistance) return;
            (Dragged, pressed, clicked) = (pressed, null, null);
            Dragged.IsDragged = true;
            (menu.ForceCursor, host) = (true, Window.GetWindow(menu));
            if (host is not null) host.PreviewKeyDown += Key;
            // Never the list itself: it would scroll by itself while the mouse is outside, and open one page after another.
            Holder = AccountsPage.Parts(menu).OfType<ScrollViewer>().First();
            Holder.CaptureMouse();
        }
        if (Holder is not null) scrolling.Over(Holder, menu.TranslatePoint(point, Holder).Y);
        Look();
    }

    private void Look()
    {
        // Gone meanwhile, such as when conversations are turned off.
        if (Dragged is null || !menu.Items.Contains(Dragged)) { Cancel(); return; }
        var lines = menu.Items.Cast<MenuPlace>().Where(p => !p.IsLeftOut).ToList();
        var places = lines.Select(p => menu.ItemContainerGenerator.ContainerFromItem(p) is UIElement { IsVisible: true } its ? its.TransformToAncestor(menu).TransformBounds(new(its.RenderSize)) : Rect.Empty).ToList();
        var spot = AccountDrag.SpotAt(places, new(0, 0, menu.ActualWidth, menu.ActualHeight), at);
        menu.Cursor = spot is null ? Cursors.No : Cursors.SizeAll;
        Show(spot is { } s && s.Index + (s.After ? 1 : 0) is var then && lines.IndexOf(Dragged) is var now && then != now && then != now + 1 ? (lines[s.Index], s.After) : null);
    }

    /// Without a mouse, for pictures.
    internal void Hold(MenuPlace place, MenuPlace beside, bool after)
    {
        (Dragged, place.IsDragged) = (place, true);
        Show((beside, after));
    }

    private void Show((MenuPlace Beside, bool After)? spot)
    {
        if (marked is not null && marked != spot?.Beside) marked.Drop = Drop.None;
        (Spot, marked) = (spot, spot?.Beside);
        if (marked is not null) marked.Drop = spot!.Value.After ? Drop.Below : Drop.Above;
    }

    public void Let()
    {
        var (place, spot) = (Dragged, Spot);
        Cancel();
        if (place is not null && spot is { } to && menu.Items.Contains(place) && menu.Items.Contains(to.Beside)) move(place, to.Beside, to.After);
    }

    public void Cancel()
    {
        pressed = clicked = null;
        if (Dragged is null) return;
        Dragged.IsDragged = false;
        Show(null);
        Dragged = null;
        if (host is not null) host.PreviewKeyDown -= Key;
        (menu.ForceCursor, menu.Cursor, host) = (false, null, null);
        if (Holder is { IsMouseCaptured: true }) Holder.ReleaseMouseCapture();
        Holder = null;
        scrolling.Stop();
    }

    private void Key(object sender, KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Escape) return;
        e.Handled = true;
        Cancel();
    }
}
