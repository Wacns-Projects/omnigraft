namespace OmniGraft.AppTests;

internal sealed partial class FakeBackend
{
    public byte[]? KeptWallpaper { get; set; }
    public byte[]? Wallpaper() => KeptWallpaper;
    public void KeepWallpaper(byte[] copy) => KeptWallpaper = copy;
    public void DropWallpaper() => KeptWallpaper = null;
}
