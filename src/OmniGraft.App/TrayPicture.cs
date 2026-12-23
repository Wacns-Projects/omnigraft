using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace OmniGraft.App;

/// <summary>Draws a percentage as an icon for the taskbar.</summary>
internal static class TrayPicture
{
    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);

    /// What can be read on the taskbar as it is now.
    public static Color Colour(bool low) =>
        System.Windows.Forms.SystemInformation.HighContrast ? SystemColors.WindowText
        : low ? TaskbarIsLight ? Color.FromArgb(0xC4, 0x2B, 0x1C) : Color.FromArgb(0xFF, 0x99, 0xA4)
        : TaskbarIsLight ? Color.Black : Color.White;

    /// The taskbar has a light or dark setting of its own, apart from the one for apps.
    private static bool TaskbarIsLight =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0) is 1;

    /// The mark on a taskbar button. The two differ in more than their colour: the one that waits has a bar in it.
    public static Icon Dot(bool waits)
    {
        using var picture = new Bitmap(32, 32);
        using (var canvas = Graphics.FromImage(picture))
        {
            canvas.SmoothingMode = SmoothingMode.AntiAlias;
            using var fill = new SolidBrush(waits ? Color.FromArgb(0xC4, 0x2B, 0x1C) : Color.FromArgb(0x0F, 0x7B, 0x0F));
            canvas.FillEllipse(Brushes.White, 0, 0, 31, 31);
            canvas.FillEllipse(fill, 2, 2, 27, 27);
            if (waits) { canvas.FillRectangle(Brushes.White, 13.5f, 7, 4, 11); canvas.FillRectangle(Brushes.White, 13.5f, 20.5f, 4, 4); }
        }
        return Iconize(picture);
    }

    public static Icon Draw(string text, Color colour, Size size)
    {
        using var picture = Paint(text, colour, size);
        return Iconize(picture);
    }

    private static Icon Iconize(Bitmap picture)
    {
        var handle = picture.GetHicon();
        // The copy owns its picture; the handle from Windows has to be given back.
        try { using var borrowed = Icon.FromHandle(handle); return (Icon)borrowed.Clone(); }
        finally { DestroyIcon(handle); }
    }

    internal static Bitmap Paint(string text, Color colour, Size size)
    {
        var picture = new Bitmap(size.Width, size.Height);
        using var canvas = Graphics.FromImage(picture);
        canvas.SmoothingMode = SmoothingMode.AntiAlias;
        canvas.TextRenderingHint = TextRenderingHint.AntiAlias;
        using var font = new FontFamily("Segoe UI");
        using var shape = new GraphicsPath();
        shape.AddString(text, font, (int)FontStyle.Bold, 100, PointF.Empty, StringFormat.GenericTypographic);
        // As large as fits, whatever the number of digits. Three are squeezed a little rather than made tiny.
        var box = shape.GetBounds();
        var across = (size.Width - 0.5f) / box.Width;
        var down = Math.Min((size.Height - 1f) * 0.8f / box.Height, across * 1.35f);
        across = Math.Min(across, down);
        using var fit = new Matrix();
        fit.Translate((size.Width - box.Width * across) / 2, (size.Height - box.Height * down) / 2);
        fit.Scale(across, down);
        fit.Translate(-box.X, -box.Y);
        shape.Transform(fit);
        using var brush = new SolidBrush(colour);
        canvas.FillPath(brush, shape);
        return picture;
    }
}
