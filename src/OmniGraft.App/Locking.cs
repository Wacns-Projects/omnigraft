using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Covers every window of OmniGraft until the person says who they are. What is under a cover goes on: nothing is closed and nothing typed is lost.
/// The widgets, the mini window, the dictation bar and the icons by the clock stay, as they are there to be seen.</summary>
internal sealed class Locking
{
    private readonly IBackend backend;
    private readonly Dictionary<Window, (string Title, object? Content, IInputElement? Focus)> under = [];
    private AppLock its = AppLock.None;
    private int wrong;
    private static Locking? current;

    static Locking() => EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, _) =>
    {
        if (current is { IsLocked: true } now && now.windows.Contains((Window)sender)) now.Cover((Window)sender);
    }));

    private readonly WindowsOf windows;
    /// Those it covers. Tests have others on other threads at the same time.
    internal sealed record WindowsOf(Func<IEnumerable<Window>> All, Predicate<Window> Contains);

    public Locking(IBackend backend, WindowsOf? windows = null)
    {
        this.backend = backend;
        this.windows = windows ?? new(() => Application.Current?.Windows.Cast<Window>() ?? [], _ => true);
    }

    public IHello Hello { get; set; } = new WindowsHello();
    /// Where one unlocks who can't type in the window itself.
    public Action ShowMain { get; set; } = () => { };
    public AppLock Choice => its;
    public bool IsLocked { get; private set; }
    public DateTime LastUse { get; set; } = DateTime.UtcNow;
    public event Action? Changed;

    /// Whether what is pressed there is for the cover.
    public static bool Covers(Window window) => current?.under.ContainsKey(window) == true;

    /// Whether a question would show what is locked. One without a window counts for whoever has the lock on this thread.
    public static bool Silences(Window? owner) => owner is null ? current is { IsLocked: true } its && its.thread == Environment.CurrentManagedThreadId : Covers(owner);
    private readonly int thread = Environment.CurrentManagedThreadId;

    public void Start()
    {
        current = this;
        its = backend.ReadLock();
        if (its.IsOn) Lock();
    }

    public void Lock()
    {
        if (IsLocked || !its.IsOn) return;
        (current, IsLocked) = (this, true);
        // A question can name an account, and it has no room for a cover.
        QuestionBox.CloseAll();
        foreach (var window in windows.All().Where(w => w.IsLoaded).ToList()) Cover(window);
        Changed?.Invoke();
    }

    /// Asked now and then.
    public void LookAtTime(DateTime now) { if (its.Minutes > 0 && now - LastUse >= TimeSpan.FromMinutes(its.Minutes)) Lock(); }

    public void Save(AppLock chosen)
    {
        backend.SaveLock(chosen);
        its = chosen;
        (LastUse, current) = (DateTime.UtcNow, this);
        Changed?.Invoke();
    }

    /// For what changes a window that is covered, such as hidden names.
    public void Lifted(Action change)
    {
        if (!IsLocked) { change(); return; }
        var covered = under.Keys.ToList();
        foreach (var window in covered) Lift(window);
        try { change(); }
        finally { foreach (var window in covered.Where(w => w.IsLoaded)) Cover(window); }
    }

    /// Says what is wrong, or null when it is open now.
    public async Task<string?> UnlockAsync(string password)
    {
        // Slower with each wrong one, so that nobody tries many.
        if (wrong > 2) await Task.Delay(TimeSpan.FromSeconds(Math.Min(30, 1 << (wrong - 2))));
        if (!await Task.Run(() => its.Fits(password))) { wrong++; return Phrase.Of("This isn’t the password."); }
        Open();
        return null;
    }

    public async Task<string?> UnlockWithHelloAsync(Window window)
    {
        if (!await Hello.AskAsync(new WindowInteropHelper(window).Handle, Phrase.Of("Unlock OmniGraft"))) return Phrase.Of("Windows didn’t confirm that it’s you.");
        Open();
        return null;
    }

    private void Open()
    {
        if (!IsLocked) return;
        (IsLocked, wrong, LastUse) = (false, 0, DateTime.UtcNow);
        foreach (var window in under.Keys.ToList()) Lift(window);
        Changed?.Invoke();
    }

    /// What a covered window is called, as its own title can name an account.
    private const string Bare = "OmniGraft";
    private static bool Stays(Window window) => window is WidgetWindow or MiniWindow or EdgeWindow or DictationBar;

    internal void Cover(Window window)
    {
        if (Stays(window) || under.ContainsKey(window)) return;
        under[window] = (window.Title, window.Content, FocusManager.GetFocusedElement(window));
        window.Closed += Gone;
        window.Title = Bare;
        window.Content = Made(window);
    }

    private void Gone(object? sender, EventArgs e) => under.Remove((Window)sender!);

    private void Lift(Window window)
    {
        if (!under.Remove(window, out var was)) return;
        window.Closed -= Gone;
        window.Content = was.Content;
        // One that has another name by now keeps it.
        if (window.Title == Bare) window.Title = was.Title;
        window.UpdateLayout();
        was.Focus?.Focus();
    }

    private Border Made(Window window)
    {
        var said = new TextBlock { Text = Phrase.Of("OmniGraft is locked."), TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold };
        AutomationProperties.SetLiveSetting(said, AutomationLiveSetting.Assertive);
        var parts = new StackPanel { MaxWidth = 360, VerticalAlignment = VerticalAlignment.Center, Children = { said } };
        void Say(string? problem) { if (problem is null) return; said.Text = problem; MainWindow.Announce(said); }
        // They have no room, or take no keyboard.
        if (window is TrayPanel or AskWindow)
        {
            var go = new Button { Content = Phrase.Of("_Unlock…"), Margin = new(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            go.Click += (_, _) => ShowMain();
            parts.Children.Add(go);
        }
        else
        {
            var buttons = new WrapPanel { Margin = new(0, 8, 0, 0) };
            FrameworkElement? first = null;
            if (its.HasPassword)
            {
                var box = new PasswordBox { MaxLength = 200 };
                AutomationProperties.SetName(box, Phrase.Of("Password"));
                parts.Children.Add(new Label { Content = Phrase.Of("_Password"), Target = box, Padding = new(0, 12, 0, 4) });
                parts.Children.Add(box);
                var open = new Button { Content = Phrase.Of("_Unlock"), IsDefault = true, MinWidth = 96, Margin = new(0, 4, 8, 4) };
                open.Click += async (_, _) =>
                {
                    if (!open.IsEnabled) return;
                    open.IsEnabled = false;
                    Say(await UnlockAsync(box.Password));
                    open.IsEnabled = true;
                    if (!IsLocked) return;
                    box.Clear();
                    box.Focus();
                };
                buttons.Children.Add(open);
                first = box;
            }
            if (its.Hello)
            {
                var hello = new Button { Content = Phrase.Of("Use Windows _Hello"), Margin = new(0, 4, 8, 4) };
                hello.Click += async (_, _) => { hello.IsEnabled = false; Say(await UnlockWithHelloAsync(window)); hello.IsEnabled = true; };
                buttons.Children.Add(hello);
                first ??= hello;
            }
            parts.Children.Add(buttons);
            first!.Loaded += (_, _) => first.Focus();
        }
        var cover = new Border { Child = new ScrollViewer { Content = parts, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false }, Padding = new(24), Background = Brushes.Transparent };
        TextSize.Follow(window, cover, _ => { });
        cover.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        return cover;
    }
}
