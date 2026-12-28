using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// What the person can do with the lines of the menu.
internal partial class MainWindow
{
    internal MenuDrag Dragging { get; private set; } = null!;

    /// Every page that can be opened now, those of the menu first.
    internal IReadOnlyList<MenuPlace> Reachable => [.. MenuPages.InMenu(model.Settings).Concat(MenuPages.LeftOut(model.Settings)).Select(p => all[(int)p])];

    private void StartMenu()
    {
        Dragging = new(Menu, place => { Open(place.Place); FocusPlace(place); }, (place, beside, after) => { model.MovePage(place.Place, beside.Place, after); TellPlace(place); });
        // The list would open the page that only its menu is wanted of.
        Menu.PreviewMouseRightButtonDown += (_, e) => e.Handled = MenuDrag.LineAt(e.OriginalSource) is not null;
        Menu.ContextMenuOpening += (_, e) =>
        {
            if (MenuDrag.LineAt(e.OriginalSource) is not { } line) return;
            e.Handled = true;
            // So that the keyboard is there afterwards, and the keys shown in the menu work on this one.
            line.Focus();
            var menu = line.ContextMenu = MenuFor((MenuPlace)line.DataContext);
            menu.PlacementTarget = line;
            // The keyboard asks for it without a place.
            if (e.CursorLeft < 0) menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Center;
            menu.IsOpen = true;
        };
        Menu.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control && MenuDrag.LineAt(e.OriginalSource) is { DataContext: MenuPlace { IsReady: true } its })
            {
                e.Handled = true;
                if (!e.IsRepeat && OpenOut(its.Place) is null) Tell(Menu, Phrase.Of($"{its.Label} stays in this window"));
                return;
            }
            if (e.Key != Key.System || e.SystemKey is not (Key.Up or Key.Down) || Keyboard.Modifiers != ModifierKeys.Alt || MenuDrag.LineAt(e.OriginalSource) is not { DataContext: MenuPlace place }) return;
            e.Handled = true;
            MovePlace(place, e.SystemKey == Key.Up);
        };
    }

    internal void MovePlace(MenuPlace place, bool up)
    {
        if (place.IsLeftOut) { Tell(Menu, Phrase.Of($"{place.Label} is hidden from the menu. Settings › Look shows it there again, and then it can be moved")); return; }
        model.MovePage(place.Place, up, MenuPages.InMenu(model.Settings));
        FocusPlace(place);
        TellPlace(place);
    }

    private void TellPlace(MenuPlace place)
    {
        var menu = MenuPages.InMenu(model.Settings).ToList();
        Tell(Menu, Phrase.Of($"{place.Label}: place {menu.IndexOf(place.Place) + 1} of {menu.Count}"));
    }

    /// The line may be made anew, and the keyboard would lose its place.
    private void FocusPlace(MenuPlace place)
    {
        UpdateLayout();
        (Menu.ItemContainerGenerator.ContainerFromItem(place) as ListBoxItem)?.Focus();
    }

    internal ContextMenu MenuFor(MenuPlace place)
    {
        var menu = new ContextMenu { LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale) };
        var inMenu = MenuPages.InMenu(model.Settings);
        void Add(string label, string icon, Action does, bool can = true, string keys = "", string? tip = null, bool points = false)
        {
            var glyph = new TextBlock { Text = icon };
            if (points) Languages.TurnPicture(glyph);
            glyph.SetResourceReference(StyleProperty, "Glyph");
            var item = new MenuItem { Header = label, Icon = glyph, InputGestureText = KeyCombination.InWords(keys), IsEnabled = can, ToolTip = tip };
            System.Windows.Automation.AutomationProperties.SetHelpText(item, tip ?? "");
            item.Click += (_, _) => does();
            menu.Items.Add(item);
        }
        if (IsOut(place.Place))
        {
            Add(Phrase.Of("Show its _window"), "\uE8A7", () => GoTo(place.Place), keys: "Ctrl+Enter");
            Add(Phrase.Of("_Bring it back here"), "\uE72B", () => { BringBack(place.Place); GoTo(place.Place); }, points: true);
            menu.Items.Add(new Separator());
        }
        else if (MenuPages.CanGoOut(place.Place))
        {
            Add(Phrase.Of("Open in its _own window"), "\uE8A7", () => OpenOut(place.Place), place.IsReady, "Ctrl+Enter");
            menu.Items.Add(new Separator());
        }
        if (place.IsLeftOut) Add(Phrase.Of("_Show in the menu"), "\uE7B3", () => { model.ShowPage(place.Place, true); FocusPlace(place); TellPlace(place); });
        else
        {
            Add(Phrase.Of("Move _up"), "\uE74A", () => MovePlace(place, up: true), inMenu[0] != place.Place, "Alt+Up");
            Add(Phrase.Of("Move _down"), "\uE74B", () => MovePlace(place, up: false), inMenu[^1] != place.Place, "Alt+Down");
            if (!MenuPages.Stays(place.Place))
            {
                menu.Items.Add(new Separator());
                Add(Phrase.Of("_Hide from the menu"), "\uED1A", () => HidePlace(place),
                    // Afterwards there is no line left that could say it.
                    tip: (model.OpensHidden(place.Place) is { Length: > 0 } key ? Phrase.Of($"{key} still opens it, and “Choose pages…” shows it again") : Phrase.Of("“Choose pages…” shows it again"))
                        + (place.Place == Place.Agents ? ". " + Phrase.Of("The menu then doesn’t say how many sessions wait for you") : ""));
            }
        }
        menu.Items.Add(new Separator());
        Add(Phrase.Of("_Choose pages…"), "\uE713", () => ChoosePages(place.Place));
        return menu;
    }

    internal void HidePlace(MenuPlace place)
    {
        var line = places.IndexOf(place);
        // Else its line would only go to the end of the menu, as if nothing had been hidden.
        var wasOpen = at == place.Place;
        if (wasOpen) Go(Place.Accounts);
        model.ShowPage(place.Place, false);
        FocusPlace(wasOpen ? all[(int)at] : places[Math.Min(line, places.Count - 1)]);
        Tell(Menu, Phrase.Of($"{place.Label} is hidden from the menu") + ". " + (model.OpensHidden(place.Place) is { Length: > 0 } key ? Phrase.Of($"{key} still opens it") : Phrase.Of("Settings › Look shows it there again"))
            + (wasOpen ? ". " + Phrase.Of($"{all[(int)at].Label} is open now") : ""));
    }

    /// Where a hidden page comes back, with the keyboard on the switch of this one.
    internal void ChoosePages(Place page)
    {
        var settings = (SettingsPage)Go(Place.Settings);
        settings.Go(settings.PagesBox.SettingOf(settings.Look, page));
    }
}
