using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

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
            pen.DrawRectangle(new VisualBrush(part) { Stretch = Stretch.Fill }, null, whole);
        }
        var bitmap = new RenderTargetBitmap((int)(size.Width * sharpness), (int)(size.Height * sharpness), 96 * sharpness, 96 * sharpness, PixelFormats.Pbgra32);
        bitmap.Render(drawing);
        return bitmap;
    }

    public static void Save(BitmapSource picture, string path)
    {
        // Complete before the file is touched, which may be an older picture.
        using var made = new MemoryStream();
        new PngBitmapEncoder { Frames = { BitmapFrame.Create(picture) } }.Save(made);
        File.WriteAllBytes(path, made.ToArray());
    }
}
