using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Lets every message in every window be copied, with a right click on it or with a key (KeyAction.CopyMessage). A message is a text that a screen reader is told about
/// when it changes (AutomationProperties.LiveSetting), so a new one can be copied without doing anything for it. IsMessage marks the few others.
/// The newest is what was read out last, or what one of those others has said since. A text that shows something else by now is no news any more.
/// One that is written with other names (Rewrite) says nothing new.</summary>
internal static class Messages
{
    public static readonly DependencyProperty IsMessageProperty = DependencyProperty.RegisterAttached("IsMessage", typeof(bool), typeof(Messages), new(false, (text, _) => Follow((TextBlock)text)));
    public static bool GetIsMessage(DependencyObject text) => (bool)text.GetValue(IsMessageProperty);
    public static void SetIsMessage(DependencyObject text, bool value) => text.SetValue(IsMessageProperty, value);

    /// Reads a text out whenever it changes, for one that nothing else reads out.
    public static readonly DependencyProperty AnnouncesProperty = DependencyProperty.RegisterAttached("Announces", typeof(bool), typeof(Messages), new(false, (text, _) => Follow((TextBlock)text)));
    public static bool GetAnnounces(DependencyObject text) => (bool)text.GetValue(AnnouncesProperty);
    public static void SetAnnounces(DependencyObject text, bool value) => text.SetValue(AnnouncesProperty, value);

    /// What is copied instead of the text's own words, for something that is written in two texts, such as a title and what is under it. Set on both, with IsMessage only
    /// on the first: a right click works on each, and the key copies it once.
    public static readonly DependencyProperty CopiesProperty = DependencyProperty.RegisterAttached(nameof(GetCopies)[3..], typeof(string), typeof(Messages), new(""));
    public static string GetCopies(DependencyObject text) => (string)text.GetValue(CopiesProperty);
    public static void SetCopies(DependencyObject text, string value) => text.SetValue(CopiesProperty, value);

    /// Only how something stands, which a new start finds out and says again by itself. Goes for all that is inside too. What a message says otherwise is known only to this
    /// run, such as what came of something the person did, so an update doesn't restart OmniGraft while one is there (see OnlyHere).
    public static readonly DependencyProperty SaysAgainProperty = DependencyProperty.RegisterAttached("SaysAgain", typeof(bool), typeof(Messages), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));
    public static bool GetSaysAgain(DependencyObject of) => (bool)of.GetValue(SaysAgainProperty);
    public static void SetSaysAgain(DependencyObject of, bool value) => of.SetValue(SaysAgainProperty, value);

    private static readonly DependencyProperty SeenProperty = DependencyProperty.RegisterAttached("Seen", typeof(string), typeof(Messages), new("", (on, _) => { if (Whole(on) is { } text) Look(text); }));
    private static readonly DependencyProperty NewsProperty = DependencyProperty.RegisterAttached(nameof(News), typeof(News), typeof(Messages));

    /// What a text says and when it began to, with what it said before. At is 0 for what was there when its window opened, or when it began to be about something else.
    private sealed record News(string Words, long At, object? About, string Before = "", long BeforeAt = 0, DateTime Until = default);
    [ThreadStatic] private static long count;

    private static void Follow(TextBlock text)
    {
        if (!Watch(text)) return;
        text.Loaded += (_, _) => { WatchParts(text); if (NewsOf(text) is null) Keep(text, 0); };
        if (text.IsLoaded) Keep(text, 0);
    }

    /// False when it is watched already.
    private static bool Watch(TextBlock text)
    {
        if (BindingOperations.IsDataBound(text, SeenProperty)) return false;
        text.SetBinding(SeenProperty, Its);
        text.DataContextChanged += (_, _) => Look(text);
        if (text.IsLoaded) WatchParts(text);
        return true;
    }
    private static void WatchParts(TextBlock text) { if (HasParts(text)) foreach (var run in Runs(text.Inlines)) run.SetBinding(SeenProperty, Its); }
    private static Binding Its => new(nameof(TextBlock.Text)) { RelativeSource = RelativeSource.Self };
    /// Speaks for itself. The others are only watched since they were read out, for when they are rewritten.
    private static bool IsFollowed(TextBlock text) => GetIsMessage(text) || GetAnnounces(text);

    /// Made of several parts, such as one with a link in it. Its Text doesn't have them.
    private static bool HasParts(TextBlock text) => !BindingOperations.IsDataBound(text, TextBlock.TextProperty) && text.Inlines.Count > 1;
    private static IEnumerable<Run> Runs(InlineCollection all) => all.SelectMany(i => i switch { Run run => [run], Span span => Runs(span.Inlines), _ => Enumerable.Empty<Run>() });
    internal static string Words(TextBlock text) => HasParts(text) ? string.Concat(Runs(text.Inlines).Select(r => r.Text)) : text.Text;

    private static TextBlock? Whole(DependencyObject? at)
    {
        while (at is FrameworkContentElement part) at = part.Parent;
        return at as TextBlock;
    }

    private static News? NewsOf(TextBlock text) => (News?)text.GetValue(NewsProperty);

    private static void Keep(TextBlock text, long at)
    {
        var (old, words) = (NewsOf(text), Words(text));
        text.SetValue(NewsProperty, old is null || old.About != text.DataContext ? new News(words, at, text.DataContext)
            : old.Words == words ? old with { At = at } : new(words, at, text.DataContext, old.Words, old.At, Clock()));
    }

    /// Once everything that changes together has changed, as a line in a list that is about another conversation now has no news.
    private static void Look(TextBlock text)
    {
        // What it opens with isn't new.
        if (NewsOf(text) is null) return;
        if (rewrites) { rewritten.Add(text); return; }
        if (!IsFollowed(text)) return;
        var at = ++count;
        text.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            var (old, words) = (NewsOf(text)!, Words(text));
            if (old.About != text.DataContext) { Keep(text, 0); return; }
            if (old.Words == words) return;
            // A look that nobody asked for says for a moment that it reads, and then the same as before. What is read out answers the person, each time.
            var again = !GetAnnounces(text) && old.Before == words && Clock() - old.Until < GoesOn;
            Keep(text, again ? old.BeforeAt : at);
            if (again || words.Length == 0) return;
            if (GetAnnounces(text)) { if (IsMessage(text)) MainWindow.Announce(text); }
            else if (IsMessage(text)) copied = null;
        });
    }

    [ThreadStatic] private static bool rewrites;
    internal static bool IsRewriting => rewrites;
    [ThreadStatic] private static HashSet<TextBlock>? justRewritten;
    private static HashSet<TextBlock> rewritten => justRewritten ??= [];

    /// For names that are hidden or shown: texts that this changes say the same as before. They stay as old as they are, and aren't read out again.
    public static void Rewrite(Action change)
    {
        rewrites = true;
        try { change(); }
        finally { rewrites = false; }
        foreach (var text in rewritten)
            // A text about a sentence, as in a template, has another sentence now.
            if (NewsOf(text) is { } news) text.SetValue(NewsProperty, news.About == text.DataContext || news.About is string && text.DataContext is string ? news with { Words = Words(text), About = text.DataContext } : new(Words(text), 0, text.DataContext));
        // What a page reads out after a change waits until that is on screen.
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, rewritten.Clear);
    }

    /// Whether what it says now is only what it said before, with other names.
    internal static bool IsOnlyRewritten(UIElement text) => text is TextBlock its && NewsOf(its) is { } news && (rewrites || rewritten.Contains(its) && news.Words == Words(its));

    /// Replaced by tests, which must leave the clipboard alone.
    internal static Action<string> Copy { get; set; } = Clipboard.SetText;

    /// The folder with the person's name, which is left out of what is copied. Replaced by tests.
    internal static string Profile { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    /// Replaced by tests, which can't wait for minutes.
    internal static Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

    private static bool listens;
    // Weak, as a window can be closed meanwhile. A test has a thread of its own for its windows.
    [ThreadStatic] private static WeakReference<TextBlock>? copied;
    [ThreadStatic] private static ToolTip? answer;
    [ThreadStatic] private static DateTime copiedAt;
    /// How long the key goes on from the last message it copied. The note beside a message is gone sooner than a person has pasted it.
    private static readonly TimeSpan GoesOn = TimeSpan.FromMinutes(2);
    /// For the tests.
    internal static ToolTip? Answer => answer;

    /// Once, before the first window.
    public static void Listen()
    {
        if (listens) return;
        listens = true;
        // At the window, which hears of it last. So every page, list and box that opens a menu of its own has done it by then, in whatever way.
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.ContextMenuOpeningEvent, new ContextMenuEventHandler(Asked));
        EventManager.RegisterClassHandler(typeof(Window), Keyboard.KeyDownEvent, new KeyEventHandler(Pressed));
    }

    /// Was just read out, so it is what the key is about.
    public static void Told(UIElement text)
    {
        if (text is not TextBlock its) return;
        Watch(its);
        Keep(its, ++count);
        copied = null;
    }

    /// For a list that is written anew: the line about the same thing can be another text then, and is as old as before.
    internal static void GiveAge(TextBlock text, long at)
    {
        if (at == 0) return;
        Watch(text);
        Keep(text, at);
    }

    /// 0 for one that isn't news, or no longer says what was news.
    internal static long NewsAt(TextBlock text) => NewsOf(text) is { } news && news.Words == Words(text) ? news.At : 0;

    internal static bool IsMessage(TextBlock text) => text.IsVisible && SaysSomething(text);
    /// Also on a page that isn't shown now.
    internal static bool SaysSomething(TextBlock text) => (GetIsMessage(text) || AutomationProperties.GetLiveSetting(text) != AutomationLiveSetting.Off) && !string.IsNullOrWhiteSpace(Words(text));

    private static void Asked(object sender, ContextMenuEventArgs e)
    {
        if (e.Handled || MessageAt(e.OriginalSource as DependencyObject) is not { } text || HasMenu(text)) return;
        e.Handled = true;
        var menu = opened = MenuFor(text);
        menu.PlacementTarget = text;
        menu.IsOpen = true;
        CloseWithTheRest(menu);
    }

    [ThreadStatic] private static ContextMenu? opened;
    /// For a window that goes when the mouse leaves it.
    internal static bool MenuIsOpen => opened is { IsOpen: true };
    internal static void CloseMenu() { if (opened is not null) opened.IsOpen = false; }

    /// Whether a mouse button was pressed outside the menu since the last look, and the window that the person works with, or 0 for one of ours. Replaced by tests.
    internal static Func<ContextMenu, (bool Pressed, nint Front)> Elsewhere { get; set; } = LookElsewhere;

    /// Windows tells a program in the background neither of a click in another one nor that the person goes on elsewhere. The rings and the bar of the dictation
    /// never come to the front, so a menu over them would stay.
    private static void CloseWithTheRest(ContextMenu menu)
    {
        // The click that opened it doesn't count.
        var before = Elsewhere(menu).Front;
        var look = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        look.Tick += (_, _) =>
        {
            if (menu.IsOpen)
            {
                var (pressed, front) = Elsewhere(menu);
                if (!pressed && (front == before || front == 0)) return;
                menu.IsOpen = false;
            }
            look.Stop();
        };
        look.Start();
    }

    private static (bool, nint) LookElsewhere(ContextMenu menu)
    {
        // Each button is asked, as that also forgets that it was pressed.
        var pressed = new[] { 1, 2, 4, 5, 6 }.Count(b => GetAsyncKeyState(b) != 0) > 0;
        var isOver = GetCursorPos(out var at) && PresentationSource.FromVisual(menu) is System.Windows.Interop.HwndSource its && WindowFromPoint(at) == its.Handle;
        var front = GetForegroundWindow();
        GetWindowThreadProcessId(front, out var program);
        return (pressed && !isOver, program == Environment.ProcessId ? 0 : front);
    }

    [StructLayout(LayoutKind.Sequential)] private struct Place { public int X, Y; }
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Place at);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(Place at);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int program);

    /// The mouse can be on a part of the text, such as a link in it.
    private static TextBlock? MessageAt(DependencyObject? at) => Whole(at) is { } text && (IsMessage(text) || GetCopies(text).Length > 0) ? text : null;

    /// The menu of an account or a list stays what a right click there opens.
    private static bool HasMenu(DependencyObject? at)
    {
        for (; at is not null; at = VisualTreeHelper.GetParent(at)) if (at is FrameworkElement { ContextMenu: not null }) return true;
        return false;
    }

    internal static ContextMenu MenuFor(TextBlock text)
    {
        var item = new MenuItem { Header = Phrase.Of("_Copy message"), InputGestureText = KeyTip.Of(text).Text(KeyAction.CopyMessage) };
        item.Click += (_, _) => CopyOne(text);
        return new() { LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale), Items = { item } };
    }

    private static void Pressed(object sender, KeyEventArgs e)
    {
        if (e.IsRepeat || KeyTip.Of((Window)sender).Pressed(e) != KeyAction.CopyMessage) return;
        e.Handled = CopyNext((Window)sender);
    }

    /// The newest message, and with each further press the next one in the window. False when there is none.
    internal static bool CopyNext(Window window)
    {
        var all = In(window).Where(IsMessage).OrderByDescending(NewsAt).ThenBy(t => AutomationProperties.GetLiveSetting(t) switch { AutomationLiveSetting.Assertive => 1, AutomationLiveSetting.Off => 2, _ => 3 }).ToList();
        if (all.Count == 0) return false;
        var before = Clock() - copiedAt < GoesOn && copied?.TryGetTarget(out var last) == true ? all.IndexOf(last) : -1;
        var text = all[(before + 1) % all.Count];
        text.BringIntoView();
        CopyOne(text);
        (copied, copiedAt) = (new(text), Clock());
        return true;
    }

    private static IEnumerable<TextBlock> In(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            // What opens over a window, such as the details of a ring, isn't a part of it and calls itself hidden.
            if (child is Popup { IsOpen: true, Child: { } over }) { foreach (var inside in In(over)) yield return inside; continue; }
            // What is hidden has nothing visible in it.
            if (child is UIElement { IsVisible: false }) continue;
            if (child is TextBlock text) yield return text;
            foreach (var inside in In(child)) yield return inside;
        }
    }

    private static void CopyOne(TextBlock text)
    {
        // It may be pasted where others read it. On screen it stays whole, as the person needs to know which file it is.
        var (words, isCopied) = (HiddenNames.Copied(ProfilePaths.Hide(Phrase.Bare(GetCopies(text) is { Length: > 0 } whole ? whole : Words(text)).Trim(), Profile)), false);
        try { Copy(words); isCopied = true; }
        catch (ExternalException) { }
        var said = Phrase.Of(isCopied ? "Copied" : "Another program is using the clipboard. Try again.");
        if (answer is not null) answer.IsOpen = false;
        // Beside the message, so that it is seen which one it was.
        var note = answer = new ToolTip { Content = said, PlacementTarget = text, Placement = PlacementMode.Bottom, LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale), IsOpen = true };
        MainWindow.Tell(text, isCopied ? Phrase.Of($"Copied: {words}") : said);
        var end = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        void Close(object? sender, EventArgs e) { end.Stop(); note.IsOpen = false; }
        end.Tick += Close;
        if (Window.GetWindow(text) is { } window) window.Closed += Close;
        end.Start();
    }
}
