using System.Windows;
using System.Windows.Input;

namespace OmniGraft.App;

/// The pages that are in a window of their own.
internal partial class MainWindow
{
    private readonly Dictionary<Place, OutWindow> outs = [];
    private OutPage? standIn;
    private WindowSpot? here;
    /// The main window is gone, and takes the others along. They are open again the next time.
    private bool isEnding;

    internal IReadOnlyCollection<OutWindow> Outs => outs.Values;
    internal bool IsOut(Place place) => outs.ContainsKey(place);
    internal Func<IReadOnlyList<ScreenNow>> Screens { get; init; } = () => MainModel.Screens();

    /// Shows this window and brings it to the front, also from the clock. The running app knows how it was there.
    internal Action ComeForward { get; init; }

    /// What the main window shows at that place of the menu.
    private AppPage ShownAt(Place place)
    {
        if (!IsOut(place)) return PageOf(place);
        if (standIn is null)
        {
            standIn = new(p => GoTo(p), p => { BringBack(p); GoTo(p); }) { Visibility = Visibility.Collapsed };
            Pages.Children.Add(standIn);
        }
        standIn.StandFor(place);
        return standIn;
    }

    /// Opens the page in a window of its own, or brings that window to the front.
    internal OutWindow? OpenOut(Place place)
    {
        if (!MenuPages.CanGoOut(place) || !MenuPages.IsThere(model.Settings, place)) return null;
        if (!outs.TryGetValue(place, out var window))
        {
            window = MakeOut(place);
            ShowOut(window, withKeyboard: true);
            Remembered();
        }
        led = window;
        Bring(window);
        window.UpdateLayout();
        window.Page.TakeKeyboard();
        return window;
    }

    /// Takes the page out of this window, into one that isn't shown yet.
    internal OutWindow MakeOut(Place place)
    {
        var page = PageOf(place);
        // Or the keyboard would go to the other window whenever the person comes back to this one.
        if (FocusManager.GetFocusedElement(this) is DependencyObject held && IsIn(held, page)) FocusManager.SetFocusedElement(this, null);
        Pages.Children.Remove(page);
        var window = outs[place] = new(place, page, model, () => Screens());
        KeyTip.SetKeys(window, model.Keys);
        WindowFamily.Follow(window, model);
        FollowZoomKeys(window);
        window.PreviewKeyDown += (_, e) => { if (!model.IsChoosingKey && !Locking.Covers(window) && model.Keys.Pressed(e) is { } action) e.Handled = Do(action, held: e.IsRepeat, window); };
        window.KeyDown += (_, e) => PageKey(page, e);
        window.StateChanged += (_, _) =>
        {
            if (place != Place.Agents) return;
            // In the taskbar it doesn't look for sessions, and the number in the menu would stay as it was.
            if (window.WindowState == WindowState.Minimized) model.AgentAlerts.SeenOnPage(null);
            _ = model.AgentAlerts.ShownChanged();
        };
        window.Closing += (_, _) => Keep(window);
        window.Closed += (_, _) => { if (!isEnding && outs.GetValueOrDefault(place) == window) TakeBack(window); };
        if (at == place) Open(place); else ShowPlaces();
        page.Visibility = Visibility.Visible;
        return window;
    }

    private static bool IsIn(DependencyObject part, DependencyObject whole)
    {
        for (var its = part; its is not null; its = LogicalTreeHelper.GetParent(its) ?? (its is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(its) : null))
            if (its == whole) return true;
        return false;
    }

    private void ShowOut(OutWindow window, bool withKeyboard)
    {
        if (model.Settings.PagePlaces.GetValueOrDefault(window.Place.ToString()) is { } saved) { window.ShowAt(saved, withKeyboard); return; }
        var screens = Screens();
        here ??= new(this, () => Least, () => Screens());
        // One in the taskbar or by the clock is nowhere that something could stand beside.
        var main = IsVisible && WindowState != WindowState.Minimized ? here.Box() : (Core.ScreenBox?)null;
        var screen = main is { } box ? ScreenNow.Of(box, screens) : screens[0];
        var own = new Core.ScreenBox(0, 0, (int)Math.Round(window.Width * screen.Scale), (int)Math.Round(window.Height * screen.Scale));
        var room = screen.Room;
        var place = main is { } its ? OutWindow.Beside(its, own, room, [.. outs.Values.Where(o => o != window && o.IsVisible).Select(o => o.Spot.Box())])
            : WindowScreens.Middle(screen, window.Width, window.Height).Box;
        window.ShowAt(new(place.Left, place.Top, place.Width / screen.Scale, place.Height / screen.Scale) { Scale = screen.Scale, On = screen.Name }, withKeyboard);
    }

    /// Closes the window of the page, and the page is in this one again.
    internal void BringBack(Place place)
    {
        if (!outs.TryGetValue(place, out var window)) return;
        goesThere = true;
        window.Close();
        goesThere = false;
    }
    /// Whoever brings a page back goes to it, and gives it the keyboard then.
    private bool goesThere;

    private void TakeBack(OutWindow window)
    {
        outs.Remove(window.Place);
        var page = window.Give();
        page.Visibility = Visibility.Collapsed;
        Pages.Children.Add(page);
        if (at == window.Place) Open(at); else ShowPlaces();
        Remembered();
        if (at != window.Place || goesThere || !IsKeyboardFree) return;
        takesKeyboard = true;
        if (IsActive) TakeKeyboardLater(); else FocusManager.SetFocusedElement(this, null);
    }

    /// The button that had the keyboard went with the stand-in, and the next Enter or Tab would be about nothing.
    private bool IsKeyboardFree => FocusManager.GetFocusedElement(this) is not DependencyObject held || held == this || standIn is not null && IsIn(held, standIn);
    private bool takesKeyboard;
    private void TakeKeyboardLater()
    {
        if (!takesKeyboard) return;
        takesKeyboard = false;
        // Windows gives this one the keyboard first.
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () => { if (IsActive && IsKeyboardFree) { UpdateLayout(); Page.TakeKeyboard(); } });
    }

    /// For a page whose feature was turned off. It doesn't come back.
    private void EndOut(Place place)
    {
        if (!outs.Remove(place, out var window)) return;
        window.Close();
        window.Give();
        Remembered();
    }

    private void CloseOuts()
    {
        isEnding = true;
        foreach (var window in outs.Values.ToList()) window.Close();
    }

    // What is remembered.

    private bool comesBack;

    /// The windows of the last time, once this one is there. They don't take the keyboard from it.
    private void ShowOutsAgain()
    {
        // It can be put in the taskbar without having been looked at.
        if (!comesBack || WindowState == WindowState.Minimized) return;
        comesBack = false;
        foreach (var name in model.Settings.OutPages.ToList())
            if (Enum.TryParse<Place>(name, out var place) && MenuPages.CanGoOut(place) && MenuPages.IsThere(model.Settings, place) && !IsOut(place)) ShowOut(MakeOut(place), withKeyboard: false);
        // Windows gives the keyboard to one that fills its screen, whatever it is asked.
        if (outs.Values.Any(o => o.WindowState == WindowState.Maximized)) Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => { if (IsVisible) Activate(); });
    }

    private void Keep(OutWindow window)
    {
        if (window.IsLoaded && window.Spot.Now(model.Settings.PagePlaces.GetValueOrDefault(window.Place.ToString())) is { } place) model.Settings.PagePlaces[window.Place.ToString()] = place;
    }

    /// Notes which pages are out and where. True when that is something new. Before the ones of the last time are back, they aren't forgotten.
    internal bool RememberOuts()
    {
        if (comesBack || isEnding) return false;
        var (was, places) = (model.Settings.OutPages, new Dictionary<string, WindowPlace>(model.Settings.PagePlaces));
        foreach (var window in outs.Values) Keep(window);
        model.Settings.OutPages = [.. outs.Keys.Order().Select(p => p.ToString())];
        return !was.SequenceEqual(model.Settings.OutPages) || !places.OrderBy(p => p.Key).SequenceEqual(model.Settings.PagePlaces.OrderBy(p => p.Key));
    }

    /// Without the person's own settings nothing of this is saved, so nothing can go wrong with it either.
    private void Remembered() { if (RememberOuts() && !model.Settings.AreNotOwn) model.SaveSettings(); }
}
