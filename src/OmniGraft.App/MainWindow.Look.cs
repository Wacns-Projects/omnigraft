using System.Windows;
using System.Windows.Input;

namespace OmniGraft.App;

/// <summary>What the window does when the person chooses another look.</summary>
internal partial class MainWindow
{
    private void FollowLook()
    {
        model.ClockChanged += TimesChanged;
        Closed += (_, _) => model.ClockChanged -= TimesChanged;
    }

    /// Narrower than this, or lower, large text would leave no room for a page beside the menu. A small screen can have less.
    internal static Size Least => new(Math.Max(440, 400 * TextSize.Scale), Math.Max(420, 340 * TextSize.Scale));

    /// Also in the window of a conversation or a page. After every other use of the keys, so that a box can take them for itself.
    private void FollowZoomKeys(Window window) => window.KeyDown += (_, e) =>
    {
        if (e.Handled || model.IsChoosingKey || ZoomKeys.Step(KeyList.Of(e), Keyboard.Modifiers) is not { } step) return;
        // As the list of keys says, also where that does nothing just now, such as a search on a page without one.
        if (window is MainWindow or OutWindow && model.Keys.Pressed(e) is not null) return;
        e.Handled = true;
        // Held down, it would run to the end at once.
        if (!e.IsRepeat) Tell(window, model.ZoomBy(step));
    };

    private void TimesChanged()
    {
        foreach (var page in pages.Values) page.TimesChanged();
        foreach (var reader in readers.Values) reader.TimesChanged();
    }
}
