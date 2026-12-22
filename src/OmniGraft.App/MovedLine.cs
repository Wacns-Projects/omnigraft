using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace OmniGraft.App;

/// <summary>A line that moves is made anew, which would take the keyboard's place in the window with it.</summary>
internal static class MovedLine
{
    /// Goes back to the first of these buttons that is on: an arrow turns off at either end.
    public static void Focus(ItemsControl list, int at, params string[] buttons) => list.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
    {
        if (list.ItemContainerGenerator.ContainerFromIndex(at) is not ContentPresenter { ContentTemplate: { } parts } line) return;
        buttons.Select(b => parts.FindName(b, line)).OfType<ButtonBase>().FirstOrDefault(b => b.IsEnabled)?.Focus();
    });

    public static void FocusArrow(ItemsControl list, int at, bool up)
    {
        if (up) Focus(list, at, "UpButton", "DownButton");
        else Focus(list, at, "DownButton", "UpButton");
    }
}
