using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace OmniGraft.App;

/// <summary>How often OmniGraft looks at what goes on, and how long it keeps what it may need again. Only what is listed here is slower in low-resource mode:
/// questions, scheduled backups, reading usage and all other work keep their times.</summary>
internal sealed record Pace(TimeSpan Agents, TimeSpan List, TimeSpan HiddenList, TimeSpan SpeechStays)
{
    /// The model of dictation takes more memory than all the rest, and a second or two to load again.
    private static readonly Pace usual = new(TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(20), Dictation.StaysLoaded),
        low = new(TimeSpan.FromSeconds(12), TimeSpan.FromSeconds(15), TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(30));
    public static Pace Of(Settings settings) => settings.LowResources ? low : usual;
}

/// <summary>Gives memory back once nobody looks. With nothing going on, .NET wouldn't tidy up for hours.</summary>
/// <param name="isShown">The main window is there to look at. It says itself when that ends.</param>
/// <param name="isAway">Nor is anything else, such as the panel or a page in a window of its own.</param>
/// <param name="isBusy">Somebody would notice that everything stands still for a moment.</param>
internal sealed class Rest(Func<bool> isShown, Func<bool> isAway, Func<bool> isBusy, Action? tidy = null)
{
    /// Many hide the window only for a moment.
    internal static readonly TimeSpan After = TimeSpan.FromSeconds(10);
    private readonly DispatcherTimer timer = new(DispatcherPriority.Background) { Interval = After };

    public void Begin()
    {
        timer.Tick -= Look;
        timer.Tick += Look;
        timer.Stop();
        wasOpen = false;
        if (!isShown()) timer.Start();
    }

    /// Whatever opens while the main window is hidden needs memory too, and not everything tells when it closes. So from then on this looks until nothing is open.
    public void Follow(Window main, Window panel)
    {
        main.IsVisibleChanged += (_, _) => Begin();
        main.StateChanged += (_, _) => Begin();
        panel.IsVisibleChanged += (_, _) => Begin();
        // Each window gets its size when it opens. WPF tells of Loaded only where somebody listens to it.
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler((_, _) => { if (timer.Dispatcher.CheckAccess()) Begin(); }));
        Begin();
    }

    private void Look(object? sender, EventArgs e) => Look();
    internal void Look()
    {
        if (isShown()) { timer.Stop(); return; }
        if (!isAway()) { wasOpen = true; return; }
        // It can have been closed just now.
        if (wasOpen || isBusy()) { wasOpen = false; return; }
        timer.Stop();
        (tidy ?? Tidy)();
    }
    private bool wasOpen;
    internal bool Waits => timer.IsEnabled;

    private static void Tidy() => Task.Run(() => GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true));
}

/// <summary>Whether Windows' graphics card or the processor draws the windows.</summary>
internal static class WindowDrawing
{
    /// Also those that are open, so that the person sees at once whether it helps. Only tests have windows of other threads, which could be drawing now.
    public static void Use(bool card)
    {
        var mode = card ? RenderMode.Default : RenderMode.SoftwareOnly;
        RenderOptions.ProcessRenderMode = mode;
        foreach (var target in PresentationSource.CurrentSources.OfType<HwndSource>().Where(s => s.CheckAccess()).Select(s => s.CompositionTarget).OfType<HwndTarget>()) target.RenderMode = mode;
    }
}

internal sealed partial class MainModel
{
    public bool LowResources { get => Settings.LowResources; set => Choose(() => Settings.LowResources = value); }
    public bool UsesGraphicsCard { get => !Settings.NoGraphicsCard; set { Choose(() => Settings.NoGraphicsCard = !value); WindowDrawing.Use(value); } }
}
