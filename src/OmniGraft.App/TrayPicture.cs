using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace OmniGraft.App;

/// <summary>How an icon by the clock shows a limit: its percentage, or the letter of the account with a bar or a ring.</summary>
internal enum TrayStyle { Number, Bar, Ring }

/// <summary>What can be read on a taskbar, and its own colour, for the picture in Settings.</summary>
internal sealed record TrayInk(Color Text, Color Low, Color Back)
{
    public static readonly TrayInk OnDark = new(Color.White, Color.FromArgb(0xFF, 0x99, 0xA4), Color.FromArgb(0x1C, 0x1C, 0x1C)),
        OnLight = new(Color.Black, Color.FromArgb(0xC4, 0x2B, 0x1C), Color.FromArgb(0xEE, 0xEE, 0xEE));

    public static TrayInk Now => System.Windows.Forms.SystemInformation.HighContrast ? Contrast : TaskbarIsLight ? OnLight : OnDark;

    /// As plain colours. Those of the system are equal by name, also after another contrast theme gave them other values.
    internal static TrayInk Contrast => new(Plain(SystemColors.WindowText), Plain(SystemColors.WindowText), Plain(SystemColors.Window));
    private static Color Plain(Color colour) => Color.FromArgb(colour.ToArgb());

    /// The taskbar has a light or dark setting of its own, apart from the one for apps.
    private static bool TaskbarIsLight =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0) is 1;
}

/// <summary>Draws the icons for the taskbar.</summary>
internal static class TrayPicture
{
    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);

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

    public static Icon Draw(TrayIcon icon, TrayInk ink, Size size)
    {
        using var picture = Paint(icon, ink, size);
        return Iconize(picture);
    }

    /// Without a figure there is the letter alone, as an empty bar would say that nothing is left.
    internal static Bitmap Paint(TrayIcon icon, TrayInk ink, Size size)
    {
        var fill = icon.IsLow ? ink.Low : ink.Text;
        if (icon.Style == TrayStyle.Number && icon.Shown is { } number) return Paint($"{number:0}", fill, size);
        var picture = new Bitmap(size.Width, size.Height);
        using var canvas = Graphics.FromImage(picture);
        var (side, unit) = (Math.Min(size.Width, size.Height), Math.Max(1, Math.Min(size.Width, size.Height) / 16));
        if (icon.Shown is not { } shown) Letter(canvas, icon.Mark, ink.Text, new(2 * unit, 2 * unit, side - 4 * unit, side - 4 * unit));
        else if (icon.Style == TrayStyle.Ring)
        {
            var thick = side * 0.17f;
            DrawRing(canvas, shown, thick, ink.Text, fill, side);
            // A little more than fits inside, as a letter has no ink in its corners.
            var (wide, high) = ((side - 2 * thick) * 0.82f, (side - 2 * thick) * 0.76f);
            Letter(canvas, icon.Mark, ink.Text, new((side - wide) / 2, (side - high) / 2, wide, high));
        }
        else
        {
            var low = (int)Math.Round(side * 5 / 16.0);
            DrawBar(canvas, shown, new(0, side - low, side, low), unit, ink.Text, fill);
            Letter(canvas, icon.Mark, ink.Text, new(0, 0, side, side - low - unit));
        }
        return picture;
    }

    /// On whole pixels, so that it stays sharp. The outline shows where full is, in every colour scheme.
    private static void DrawBar(Graphics canvas, double shown, Rectangle bar, int line, Color outline, Color fill)
    {
        using var around = new SolidBrush(outline);
        using var inside = new SolidBrush(fill);
        canvas.FillRectangle(around, bar);
        bar.Inflate(-line, -line);
        canvas.CompositingMode = CompositingMode.SourceCopy;
        canvas.FillRectangle(Brushes.Transparent, bar);
        canvas.CompositingMode = CompositingMode.SourceOver;
        canvas.FillRectangle(inside, bar with { Width = Filled(shown, bar.Width) });
    }

    /// Only nothing looks empty, and only everything looks full.
    internal static int Filled(double shown, int most) => shown <= 0 ? 0 : shown >= 100 ? most : Math.Clamp((int)Math.Round(most * shown / 100), 1, most - 1);

    /// A thin circle for the whole and a thick one for the part, so that they differ in more than their colour.
    private static void DrawRing(Graphics canvas, double shown, float thick, Color track, Color fill, int side)
    {
        canvas.SmoothingMode = SmoothingMode.AntiAlias;
        canvas.PixelOffsetMode = PixelOffsetMode.Half;
        var place = new RectangleF(thick / 2, thick / 2, side - thick, side - thick);
        using var thin = new Pen(track, side / 16f);
        canvas.DrawEllipse(thin, place);
        using var pen = new Pen(fill, thick);
        if (shown >= 100) canvas.DrawEllipse(pen, place);
        else if (shown > 0) canvas.DrawArc(pen, place, -90, Math.Clamp((float)shown * 3.6f, 15, 330));
    }

    private static void Letter(Graphics canvas, string letter, Color colour, RectangleF room)
    {
        using var font = new FontFamily("Segoe UI");
        using var shape = new GraphicsPath();
        shape.AddString(letter, font, (int)FontStyle.Bold, 100, PointF.Empty, StringFormat.GenericTypographic);
        var box = shape.GetBounds();
        if (box.Width <= 0 || box.Height <= 0) return;
        var scale = Math.Min(room.Width / box.Width, room.Height / box.Height);
        using var fit = new Matrix();
        fit.Translate(room.X + (room.Width - box.Width * scale) / 2, room.Y + (room.Height - box.Height * scale) / 2);
        fit.Scale(scale, scale);
        fit.Translate(-box.X, -box.Y);
        shape.Transform(fit);
        canvas.SmoothingMode = SmoothingMode.AntiAlias;
        canvas.PixelOffsetMode = PixelOffsetMode.Half;
        using var brush = new SolidBrush(colour);
        canvas.FillPath(brush, shape);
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
