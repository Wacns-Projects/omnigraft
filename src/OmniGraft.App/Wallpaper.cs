using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A picture of the person's own behind the pages. OmniGraft keeps a smaller copy, and never changes or moves the file it was made from.</summary>
internal static class Wallpaper
{
    private const int LargestFile = 50 << 20, LargestCopy = 20 << 20, Wide = 1920, High = 1200;
    private const long MostPoints = 64_000_000;

    private static bool IsOfPicture(Exception e) => e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or InvalidOperationException or FormatException or ArithmeticException
        or System.Security.SecurityException or System.Runtime.InteropServices.ExternalException;

    /// The copy to keep. Says why when the file is no picture that can be used.
    public static byte[] Copy(string file)
    {
        byte[] bytes;
        try { bytes = Read(file, LargestFile); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of("The file can’t be opened. It may have been moved, or another program may be using it.")); }
        // Only these three, whatever the name says, as Windows can have readers of others that nobody has checked.
        if (!IsKnown(bytes)) throw new GraftException(Phrase.Of("It is no PNG, JPEG or BMP picture. Save it as one of these first, for example with Paint."));
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            // Its size is known before anything is unpacked, as a small file can hold a huge picture.
            var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
            if ((long)frame.PixelWidth * frame.PixelHeight > MostPoints) throw new GraftException(Phrase.Of("The picture is too large. It can have up to 64 megapixels."));
            var scale = Math.Min(1, Math.Max((double)Wide / frame.PixelWidth, (double)High / frame.PixelHeight));
            // A very long or high one is only as large as needed on its longer side.
            scale = Math.Min(scale, 4.0 * Wide / Math.Max(frame.PixelWidth, frame.PixelHeight));
            if (!WholePicture.Is(bytes)) throw new FormatException();
            // White under what is see-through, as a JPEG has nothing there.
            var drawing = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(drawing, BitmapScalingMode.HighQuality);
            // Unpacked here, as a drawing would show nothing instead of saying what went wrong.
            var its = new CachedBitmap(frame, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            var whole = new Rect(0, 0, Math.Max(1, Math.Round(frame.PixelWidth * scale)), Math.Max(1, Math.Round(frame.PixelHeight * scale)));
            // Phones write down how the photo was held instead of turning it.
            var turn = Turn(frame);
            var (wide, high) = turn is 90 or 270 ? (whole.Height, whole.Width) : (whole.Width, whole.Height);
            using (var pen = drawing.RenderOpen())
            {
                pen.PushTransform(new MatrixTransform(turn switch { 90 => new(0, 1, -1, 0, wide, 0), 180 => new(-1, 0, 0, -1, wide, high), 270 => new(0, -1, 1, 0, 0, high), _ => Matrix.Identity }));
                pen.DrawRectangle(Brushes.White, null, whole);
                pen.DrawImage(its, whole);
            }
            var small = new RenderTargetBitmap((int)wide, (int)high, 96, 96, PixelFormats.Pbgra32);
            small.Render(drawing);
            // Written anew, so nothing else of the file comes along, such as where a photo was taken.
            using var made = new MemoryStream();
            new JpegBitmapEncoder { QualityLevel = 88, Frames = { BitmapFrame.Create(small) } }.Save(made);
            return made.ToArray();
        }
        catch (Exception e) when (e is OutOfMemoryException or InsufficientMemoryException) { throw new GraftException(Phrase.Of("There isn’t enough memory for a picture this large. Make it smaller first.")); }
        catch (Exception e) when (IsOfPicture(e)) { throw new GraftException(Phrase.Of("The picture is damaged or of a kind that can’t be read.")); }
    }

    private static int Turn(BitmapFrame frame)
    {
        try { return (frame.Metadata as BitmapMetadata)?.GetQuery("/app1/ifd/{ushort=274}") switch { (ushort)3 => 180, (ushort)6 => 90, (ushort)8 => 270, _ => 0 }; }
        catch (Exception e) when (IsOfPicture(e)) { return 0; }
    }

    private static bool IsKnown(ReadOnlySpan<byte> bytes) => bytes.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]) || bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) || bytes.StartsWith("BM"u8);

    private static byte[] Read(string file, int longest)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        // Not by the length it says it has, and a drive or pipe has none.
        using var read = new MemoryStream();
        var part = new byte[1 << 16];
        for (int count; (count = stream.Read(part)) > 0;)
        {
            read.Write(part, 0, count);
            if (read.Length > longest) throw new GraftException(Phrase.Of("The file is too large. It can have up to 50 MB."));
        }
        return read.ToArray();
    }

    /// The copy, or null when there is none that can be shown.
    public static byte[]? Kept(string file)
    {
        try { return File.Exists(file) && Read(file, LargestCopy) is { } bytes && IsKnown(bytes) ? bytes : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or GraftException) { return null; }
    }

    /// Ready to be painted behind text: pale in the light look and dim in the dark one. Null for a damaged copy.
    public static Brush? Paint(byte[] copy, bool isDark)
    {
        try
        {
            using var stream = new MemoryStream(copy, writable: false);
            var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0];
            if ((long)frame.PixelWidth * frame.PixelHeight > 4L * Wide * 4 * Wide) return null;
            var its = new FormatConvertedBitmap(frame, PixelFormats.Bgr32, null, 0);
            var (wide, high) = (its.PixelWidth, its.PixelHeight);
            var points = new byte[wide * 4 * high];
            its.CopyPixels(points, wide * 4, 0);
            Shade.Soften(points, isDark);
            var brush = new ImageBrush(BitmapSource.Create(wide, high, 96, 96, PixelFormats.Bgr32, null, points, wide * 4)) { Stretch = Stretch.UniformToFill };
            brush.Freeze();
            return brush;
        }
        catch (Exception e) when (IsOfPicture(e)) { return null; }
    }
}
