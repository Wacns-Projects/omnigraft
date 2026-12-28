using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Turns a part of a window into a picture.</summary>
internal static class Picture
{
    /// Never see-through: a window is, where Windows 11 paints its backdrop.
    public static BitmapSource Render(FrameworkElement part, Size size, double sharpness)
    {
        var whole = new Rect(size);
        var drawing = new DrawingVisual();
        using (var pen = drawing.RenderOpen())
        {
            pen.DrawRectangle((Brush)part.FindResource("SolidBackgroundFillColorBaseBrush"), null, whole);
            // What is painted behind the pages is a part of the window, and not of what is in it.
            if (Window.GetWindow(part) is { } window && window != part && window.Background is { } back) pen.DrawRectangle(back, null, whole);
            // The window turns round as a whole from right to left, and a part of it alone would be the wrong way round.
            if (part.FlowDirection == FlowDirection.RightToLeft) pen.PushTransform(new ScaleTransform(-1, 1, size.Width / 2, 0));
            pen.DrawRectangle(new VisualBrush(part) { Stretch = Stretch.Fill }, null, whole);
        }
        var bitmap = new RenderTargetBitmap((int)(size.Width * sharpness), (int)(size.Height * sharpness), 96 * sharpness, 96 * sharpness, PixelFormats.Pbgra32);
        bitmap.Render(drawing);
        return bitmap;
    }

    public static void Save(BitmapSource picture, string path)
    {
        // An older picture stays until this one is complete.
        using var made = new MemoryStream();
        new PngBitmapEncoder { Frames = { BitmapFrame.Create(picture) } }.Save(made);
        // That would make a folder which is missing, such as on a drive that went away.
        if (Path.GetDirectoryName(Path.GetFullPath(path)) is { } folder && !Directory.Exists(folder)) throw new DirectoryNotFoundException(Phrase.Of($"Could not find the folder '{folder}'."));
        Files.WriteAtomic(path, made.ToArray());
    }
}
