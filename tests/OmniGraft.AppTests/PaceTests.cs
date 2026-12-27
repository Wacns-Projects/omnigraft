using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using OmniGraft.App;
using Xunit;

namespace OmniGraft.AppTests;

/// Low-resource mode, and drawing without the graphics card.
/// One after the other with the tests of colours, as both are the same for all windows of the program.
[Collection("Look")]
public sealed class PaceTests
{
    [Fact]
    public void Only_what_the_note_names_is_slower_in_low_resource_mode()
    {
        var (usual, low) = (Pace.Of(new()), Pace.Of(new() { LowResources = true }));
        Assert.Equal(new(TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(20), TimeSpan.FromMinutes(5)), usual);
        Assert.Equal(new(TimeSpan.FromSeconds(12), TimeSpan.FromSeconds(15), TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(30)), low);
        // Whatever comes to it has to be told on the line.
        Assert.Equal(["Agents", "List", "HiddenList", "SpeechStays"], typeof(Pace).GetProperties().Where(p => p.PropertyType == typeof(TimeSpan)).Select(p => p.Name));
        TokensWindowTests.OnWindowThread(() =>
        {
            var note = new PaceBox().LowLine.Note;
            Assert.Contains($"agents can come up to {low.Agents.TotalSeconds} seconds later", note);
            Assert.Contains($"what you open or close shows up to {low.List.TotalSeconds} seconds later", note);
            Assert.Contains("first dictation after a pause takes longer", note);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void Both_can_be_chosen_and_drawing_changes_at_once_also_in_an_open_window() => TokensWindowTests.OnWindowThread(() =>
    {
        var model = new MainModel(new FakeBackend());
        var box = new PaceBox { DataContext = model };
        var window = new Window { Content = box, Left = -20_000, Top = 0, Width = 700, Height = 500, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        try
        {
            Assert.Equal((false, true), (box.LowSwitch.IsChecked, box.CardSwitch.IsChecked));
            box.LowSwitch.IsChecked = true;
            box.CardSwitch.IsChecked = false;
            Assert.Equal((true, true), (model.Settings.LowResources, model.Settings.NoGraphicsCard));
            var target = ((HwndSource)PresentationSource.FromVisual(window)).CompositionTarget;
            Assert.Equal((RenderMode.SoftwareOnly, RenderMode.SoftwareOnly), (RenderOptions.ProcessRenderMode, target.RenderMode));
            box.CardSwitch.IsChecked = true;
            Assert.Equal((RenderMode.Default, RenderMode.Default, false), (RenderOptions.ProcessRenderMode, target.RenderMode, model.Settings.NoGraphicsCard));
        }
        finally { WindowDrawing.Use(card: true); window.Close(); }
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData("SeeThrough")]
    [InlineData("Picture")]
    public void What_is_behind_a_window_stays_when_the_processor_draws(string back) => TokensWindowTests.OnWindowThread(() =>
    {
        var window = new Window { Left = -20_000, Top = 0, Width = 300, Height = 200, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
        var picture = new LinearGradientBrush(Colors.Red, Colors.Blue, 90);
        picture.Freeze();
        window.Show();
        try
        {
            WindowPaint.Choose(Enum.Parse<WindowBack>(back), null, isDark: false, isHighContrast: false, "", picture);
            var target = ((HwndSource)PresentationSource.FromVisual(window)).CompositionTarget;
            var (paint, colour) = (window.Background, target.BackgroundColor);
            Assert.Equal(back == "Picture", ReferenceEquals(paint, picture));
            foreach (var card in new[] { false, true })
            {
                WindowDrawing.Use(card);
                Assert.Same(paint, window.Background);
                Assert.Equal(colour, target.BackgroundColor);
            }
        }
        finally { WindowDrawing.Use(card: true); WindowPaint.Choose(WindowBack.Windows, null, false, false, "", null); window.Close(); }
        return Task.CompletedTask;
    });

    /// It would write to what another thread draws with.
    [Fact]
    public void Windows_of_other_threads_are_left_alone() => TokensWindowTests.OnWindowThread(async () =>
    {
        var (shown, goesOn) = (new TaskCompletionSource<HwndTarget>(), new ManualResetEventSlim());
        var mode = RenderMode.Default;
        var other = Task.Run(() => TokensWindowTests.OnWindowThread(() =>
        {
            var window = new Window { Left = -20_000, Top = 0, Width = 200, Height = 200, ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
            window.Show();
            var target = ((HwndSource)PresentationSource.FromVisual(window)).CompositionTarget;
            shown.SetResult(target);
            goesOn.Wait(TimeSpan.FromSeconds(30));
            mode = target.RenderMode;
            window.Close();
            return Task.CompletedTask;
        }));
        try
        {
            if (await Task.WhenAny(shown.Task, other) == other) await other;
            WindowDrawing.Use(card: false);
            goesOn.Set();
            await other;
        }
        finally { goesOn.Set(); WindowDrawing.Use(card: true); }
        Assert.Equal(RenderMode.Default, mode);
    });

    [Fact]
    public void Memory_is_given_back_once_when_nobody_looks_and_nothing_is_dictated() => TokensWindowTests.OnWindowThread(() =>
    {
        var (isShown, isAway, isBusy, tidied) = (true, false, false, 0);
        var rest = new Rest(() => isShown, () => isAway, () => isBusy, () => tidied++);
        rest.Begin();
        Assert.False(rest.Waits);
        (isShown, isAway, isBusy) = (false, true, true);
        rest.Begin();
        rest.Look();
        Assert.Equal((0, true), (tidied, rest.Waits));
        isBusy = false;
        rest.Look();
        Assert.Equal((1, false), (tidied, rest.Waits));
        // Shown again before it came to that.
        rest.Begin();
        (isShown, isAway) = (true, false);
        rest.Look();
        Assert.Equal((1, false), (tidied, rest.Waits));
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData("panel")]
    [InlineData("window")]
    public void Memory_is_also_given_back_after_whatever_was_open_last(string what) => TokensWindowTests.OnWindowThread(async () =>
    {
        Window New() => new() { Left = -20_000, Top = 0, Width = 200, Height = 200, ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
        var (main, panel, tidied) = (New(), New(), 0);
        var rest = new Rest(() => main.IsVisible, () => !WindowFamily.AnyOpen(main, panel), () => false, () => tidied++);
        rest.Follow(main, panel);
        main.Show();
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ContextIdle);
        Assert.False(rest.Waits);
        main.Hide();
        rest.Look();
        Assert.Equal((1, false), (tidied, rest.Waits));
        // Opened from the icon by the clock, or by a question.
        var other = what == "panel" ? panel : New();
        other.Show();
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ContextIdle);
        Assert.True(rest.Waits);
        rest.Look();
        Assert.Equal((1, true), (tidied, rest.Waits));
        if (what == "panel") other.Hide(); else other.Close();
        // Closed perhaps only a moment before, so the first look can still wait.
        rest.Look();
        if (rest.Waits) rest.Look();
        Assert.Equal((2, false), (tidied, rest.Waits));
        main.Close();
        panel.Close();
    });
}
