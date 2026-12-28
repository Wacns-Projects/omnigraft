using System.Windows.Media;

namespace OmniGraft.App;

/// <summary>OmniGraft's copy of the picture behind the pages, looked up once and painted once for each look.</summary>
internal sealed class BackPicture(IBackend backend)
{
    private byte[]? copy;
    private bool hasLooked;
    private (bool IsDark, Brush? Its)? painted;
    private byte[]? Copy
    {
        get
        {
            if (!hasLooked) (hasLooked, copy) = (true, backend.Wallpaper());
            return copy;
        }
        set => (hasLooked, copy, painted) = (true, value, null);
    }

    public bool Has => Copy is not null;
    /// Null without one.
    public Brush? Brush(bool isDark)
    {
        if (Copy is not { } its) return null;
        if (painted is not { } ready || ready.IsDark != isDark) painted = ready = (isDark, Wallpaper.Paint(its, isDark));
        // A damaged one is as good as none.
        if (ready.Its is null) Copy = null;
        return ready.Its;
    }

    /// Shown, but not kept for the next start.
    public void Take(byte[] made) => Copy = made;
    public void Keep(byte[] made) { backend.KeepWallpaper(made); Copy = made; }
    public void Drop() { backend.DropWallpaper(); Copy = null; }
}
