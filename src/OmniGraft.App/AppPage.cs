using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace OmniGraft.App;

/// <summary>A page of the main window. It can also stand in a window of its own, and go from one to the other.</summary>
internal class AppPage : UserControl
{
    private Window? hooked;

    public AppPage()
    {
        Loaded += (_, _) =>
        {
            if (hooked == Host) return;
            if (hooked is not null) hooked.Activated -= Came;
            hooked = Host;
            if (hooked is not null) hooked.Activated += Came;
        };
        IsVisibleChanged += (_, _) => { if (IsActive) Came(this, EventArgs.Empty); };
        IsVisibleChanged += (_, _) => PutBackIfSeen();
        PreviewMouseDown += (_, _) => IsTouched = true;
        PreviewMouseWheel += (_, _) => IsTouched = true;
        PreviewKeyDown += (_, _) => IsTouched = true;
    }

    /// For the first reading. A page that goes to another window is loaded there again, but has read everything already.
    protected void OnceLoaded(Func<Task> read)
    {
        async void Read(object sender, RoutedEventArgs e) { Loaded -= Read; await (FirstRead = read()); }
        Loaded += Read;
    }
    protected Task FirstRead { get; private set; } = Task.CompletedTask;

    // Over an update while the window is left behind others.

    /// What a new start can't know about this page. Null when something here would be lost that is neither typed text nor a message, which are found by themselves (TypedText, OnlyHere).
    internal virtual LeftPage? Noted() => null;
    /// The same page in the new version. It never takes the keyboard, which would bring the window to the front. What the person changed here meanwhile stays, and only that.
    protected virtual Task PutBackAsync(LeftPage left) => Task.CompletedTask;
    /// Noted before the update, and not back yet.
    internal LeftPage? Awaited { get; private set; }
    /// The person has done something here, so nothing scrolls and no row is chosen any more by itself.
    protected bool IsTouched { get; private set; }

    internal void PutBackWhenSeen(LeftPage left) { Awaited = left; PutBackIfSeen(); }
    private async void PutBackIfSeen()
    {
        if (!IsVisible || Awaited is not { } left || isPuttingBack) return;
        isPuttingBack = true;
        // Once its parts and what it reads by itself are there.
        await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
        try { await PutBackAsync(left); }
        catch (OperationCanceledException) { }
        finally { Awaited = null; }
    }
    private bool isPuttingBack;

    /// The page fills up bit by bit, so this goes on until it is as long as it was and stays there for a moment, or the person does something.
    protected async Task ScrollBackAsync(Func<ScrollViewer?> its, double to)
    {
        if (to <= 0) return;
        for (var (i, stays) = (0, 0); i < 100 && stays < 10 && !IsTouched; i++, await Task.Delay(100))
        {
            if (its() is not { } scroller) continue;
            stays = Math.Abs(scroller.VerticalOffset - to) < 1 ? stays + 1 : 0;
            if (stays == 0) scroller.ScrollToVerticalOffset(to);
        }
    }

    public string Title { get; protected init; } = "OmniGraft";
    /// The room it likes to have in a window of its own, before the text size counts.
    public Size Wanted { get; protected init; } = new(860, 760);
    /// Less than this, and something would be cut off.
    public Size Least { get; protected init; } = new(360, 380);

    /// Its window. There is none before it is shown for the first time.
    public Window Host => Window.GetWindow(this)!;
    /// The person is looking at this page, and its window has the keyboard.
    public bool IsActive => IsVisible && Host is { IsActive: true };
    /// What has the keyboard in its window, or gets it back when the window does.
    protected IInputElement? Held => Host is { } host ? FocusManager.GetFocusedElement(host) : null;

    /// The person came to this page, from another one or from another window.
    public event EventHandler? Activated;
    /// The page is gone for good.
    public event EventHandler? Closed;

    private void Came(object? sender, EventArgs e) { if (IsVisible) Activated?.Invoke(this, e); }

    public void Close()
    {
        if (hooked is not null) hooked.Activated -= Came;
        Closed?.Invoke(this, EventArgs.Empty);
        Closed = null;
    }

    /// Also right while another window is in front: the keyboard then comes to it together with the person.
    internal static void GiveKeyboard(UIElement to)
    {
        if (Window.GetWindow(to) is not { } host) return;
        if (host.IsActive) to.Focus(); else FocusManager.SetFocusedElement(host, to);
    }

    /// The names were hidden, or can be seen again, so what has one is written anew. What was chosen and the keyboard stay where they are.
    public virtual void NamesChanged() { }

    /// Another clock was chosen, so times that aren't bound to the model are written anew.
    public virtual void TimesChanged() { }

    /// Puts the keyboard where work on this page begins.
    public virtual void TakeKeyboard() => MoveFocus(new(FocusNavigationDirection.First));

    // Popups don't inherit the scale of the window they belong to.
    protected void ScaleMenu(object sender, RoutedEventArgs e) => ((ContextMenu)sender).LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
}

/// <summary>One page alone in a window that ends it, for the pictures and the tests. A person gets an OutWindow.</summary>
internal sealed class PageWindow : Window
{
    public AppPage Page { get; }

    public PageWindow(AppPage page)
    {
        Page = page;
        DataContext = page.DataContext;
        Title = page.Title + " - OmniGraft";
        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/OmniGraft;component/Assets/OmniGraft.ico"));
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var (scale, room) = (TextSize.Scale, SystemParameters.WorkArea);
        TextSize.Follow(this, page, _ => { });
        (Width, Height) = (Math.Min(page.Wanted.Width * scale, room.Width), Math.Min(page.Wanted.Height * scale, room.Height));
        // Large text needs more room before anything is cut off.
        (MinWidth, MinHeight) = (Math.Min(Math.Max(page.Least.Width, 290 * scale), room.Width), Math.Min(Math.Max(page.Least.Height, 240 * scale), room.Height));
        Content = page;
        // The parts of the page can be found by name from here as well.
        NameScope.SetNameScope(this, NameScope.GetNameScope(page));
        Loaded += (_, _) => page.TakeKeyboard();
        KeyDown += (_, e) => { if (e.Key == Key.Escape && !e.Handled) { e.Handled = true; Close(); } };
        Closed += (_, _) => page.Close();
    }
}
