namespace OmniGraft.Core;

/// <summary>A window or the free part of a screen, in real pixels.</summary>
public readonly record struct ScreenBox(int Left, int Top, int Width, int Height)
{
    public int Right => Left + Width;
    public int Bottom => Top + Height;

    /// The screen that shows most of it. When none does, such as after one was unplugged, the nearest.
    public ScreenBox On(IReadOnlyList<ScreenBox> screens)
    {
        var box = this;
        return screens.OrderByDescending(s => Shared(box, s)).ThenBy(s => Apart(box, s)).First();
    }

    /// The same box, moved onto that screen, and made smaller when it is too big for it.
    public ScreenBox Inside(ScreenBox screen)
    {
        var (width, height) = (Math.Min(Width, screen.Width), Math.Min(Height, screen.Height));
        return new(Math.Clamp(Left, screen.Left, screen.Right - width), Math.Clamp(Top, screen.Top, screen.Bottom - height), width, height);
    }

    /// The part that both have, without a size when there is none.
    public ScreenBox And(ScreenBox other)
    {
        var (left, top) = (Math.Max(Left, other.Left), Math.Max(Top, other.Top));
        return new(left, top, Math.Max(0, Math.Min(Right, other.Right) - left), Math.Max(0, Math.Min(Bottom, other.Bottom) - top));
    }

    private static long Shared(ScreenBox a, ScreenBox b) => a.And(b) is var both ? (long)both.Width * both.Height : 0;

    private static long Apart(ScreenBox a, ScreenBox b)
    {
        long x = Math.Max(0, Math.Max(b.Left - a.Right, a.Left - b.Right)), y = Math.Max(0, Math.Max(b.Top - a.Bottom, a.Top - b.Bottom));
        return x * x + y * y;
    }
}
