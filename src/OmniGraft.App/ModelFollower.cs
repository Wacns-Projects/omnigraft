using System.Windows;

namespace OmniGraft.App;

/// <summary>For a part of a page that shows something XAML can't bind to: it follows the model only while it is on a page that is open.</summary>
internal static class ModelFollower
{
    public static void Follow(FrameworkElement part, Action<MainModel> start, Action<MainModel> stop, Action show)
    {
        MainModel? followed = null;
        void Stop()
        {
            if (followed is { } model) stop(model);
            followed = null;
        }
        part.DataContextChanged += (_, _) => show();
        part.Unloaded += (_, _) => Stop();
        part.Loaded += (_, _) =>
        {
            Stop();
            if (part.DataContext is not MainModel model) return;
            start(followed = model);
            show();
        };
    }
}
