using System.Windows;
using OmniGraft.App;

namespace OmniGraft.AppTests;

/// <summary>Pages in a window of their own, off the screen.</summary>
internal static class Pages
{
    /// The page itself, for what isn't found by a name in its window.
    public static T PageAs<T>(this Window window) where T : AppPage => (T)((PageWindow)window).Page;
}
