using System.Windows.Controls;
using System.Windows.Threading;

namespace OmniGraft.App;

/// <summary>Scrolls a list while something is dragged near or past its top or bottom. It chooses nothing, as a list that has the mouse itself would.</summary>
internal sealed class EdgeScroll
{
    private const double Edge = 36;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(30) };
    private ScrollViewer? scroller;
    private double at;

    public EdgeScroll() => timer.Tick += (_, _) =>
    {
        var by = at < Edge ? -1 : at > scroller!.ViewportHeight - Edge ? 1 : 0;
        if (by != 0) scroller!.ScrollToVerticalOffset(scroller.VerticalOffset + by * 12);
    };

    /// How far down in the part that scrolls the mouse is.
    public void Over(ScrollViewer its, double y)
    {
        (scroller, at) = (its, y);
        if (!timer.IsEnabled) timer.Start();
    }

    public void Stop() => timer.Stop();
}
