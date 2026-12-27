using System.IO;
using OmniGraft.Core;

namespace OmniGraft.App;

/// The copy of the picture behind the pages.
internal partial interface IBackend
{
    /// Null without one that can be read.
    byte[]? Wallpaper();
    void KeepWallpaper(byte[] copy);
    void DropWallpaper();
}

internal sealed partial class LiveBackend
{
    private string WallpaperFile => Path.Combine(store.Root, "wallpaper.jpg");
    public byte[]? Wallpaper() => App.Wallpaper.Kept(WallpaperFile);
    public void KeepWallpaper(byte[] copy) => Files.WriteAtomic(WallpaperFile, copy);
    public void DropWallpaper() => File.Delete(WallpaperFile);
}

internal partial class DemoBackend
{
    /// Kept only while the demo is open.
    public byte[]? DemoWallpaper { get; set; }
    public byte[]? Wallpaper() => DemoWallpaper;
    public void KeepWallpaper(byte[] copy) => DemoWallpaper = copy;
    public void DropWallpaper() => DemoWallpaper = null;
}
