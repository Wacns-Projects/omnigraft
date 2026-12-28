using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace OmniGraft.App;

/// <summary>Finds the messages in a window that would be gone after a restart. Every message counts, also one that nobody thought of here, unless Messages.SaysAgain says otherwise.</summary>
internal static class OnlyHere
{
    public static IEnumerable<TextBlock> In(DependencyObject whole) => Everything(whole).OfType<TextBlock>().Where(t => Messages.SaysSomething(t) && !Messages.GetSaysAgain(t));

    /// Also what isn't on screen now: another page, a category, or a tab, which is only in the logical tree then.
    internal static IEnumerable<DependencyObject> Everything(DependencyObject whole)
    {
        var (seen, left) = (new HashSet<DependencyObject>(), new Stack<DependencyObject>([whole]));
        while (left.TryPop(out var part))
        {
            if (!seen.Add(part)) continue;
            yield return part;
            for (var i = 0; part is Visual && i < VisualTreeHelper.GetChildrenCount(part); i++) left.Push(VisualTreeHelper.GetChild(part, i));
            foreach (var inner in LogicalTreeHelper.GetChildren(part).OfType<DependencyObject>()) left.Push(inner);
        }
    }
}
