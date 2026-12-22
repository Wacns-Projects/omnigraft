using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace OmniGraft.Core;

/// <summary>The app's own icon with the account's first letter on it, so that several copies can be told apart.</summary>
public static class AccountIcon
{
    private static readonly int[] Sizes = [16, 20, 24, 32, 40, 48, 64, 256];
    // White letters are readable on each of these.
    private static readonly Color[] Colours =
        [Color.FromArgb(0, 95, 184), Color.FromArgb(194, 57, 52), Color.FromArgb(16, 124, 65), Color.FromArgb(135, 72, 196),
         Color.FromArgb(180, 80, 0), Color.FromArgb(0, 118, 128), Color.FromArgb(190, 40, 120), Color.FromArgb(90, 90, 90)];

    /// Returns null when it can't be made. The file is kept, because shortcuts go on using it.
    public static string? For(Account account, string root) =>
        account.IsDefault || Apps.FindDesktop(account.Provider) is not { } app ? null : Make(account, app.Exe, Path.Combine(root, "icons"));

    internal static string? Make(Account account, string exe, string folder)
    {
        // Another name after a rename, because Windows remembers an icon by its file.
        var file = Path.Combine(folder, $"{Providers.Key(account.Provider)}-{account.Name.ToLowerInvariant()}.ico");
        if (File.Exists(file)) return file;
        try
        {
            var images = Sizes.Select(size => (size, Png: Draw(exe, size, account))).ToList();
            Directory.CreateDirectory(folder);
            var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            using (var writer = new BinaryWriter(File.Create(temp)))
            {
                writer.Write((short)0); writer.Write((short)1); writer.Write((short)images.Count);
                var offset = 6 + 16 * images.Count;
                foreach (var (size, png) in images)
                {
                    writer.Write((byte)size); writer.Write((byte)size); // 256 is written as 0.
                    writer.Write((short)0); writer.Write((short)1); writer.Write((short)32);
                    writer.Write(png.Length); writer.Write(offset);
                    offset += png.Length;
                }
                foreach (var (_, png) in images) writer.Write(png);
            }
            File.Move(temp, file, overwrite: true);
            return file;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ExternalException or ArgumentException) { return null; }
    }

    private static byte[] Draw(string exe, int size, Account account)
    {
        using var picture = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var pen = Graphics.FromImage(picture))
        {
            pen.SmoothingMode = SmoothingMode.AntiAlias;
            pen.InterpolationMode = InterpolationMode.HighQualityBicubic;
            pen.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using (var icon = Icon.ExtractIcon(exe, 0, size) ?? throw new ArgumentException("No icon."))
            using (var own = icon.ToBitmap()) pen.DrawImage(own, 0, 0, size, size);
            var side = size * 0.6f;
            var badge = new RectangleF(size - side, size - side, side - 0.5f, side - 0.5f);
            using var ground = new SolidBrush(ColourOf(account));
            pen.FillEllipse(ground, badge);
            using var font = new Font("Segoe UI", side * 0.68f, FontStyle.Bold, GraphicsUnit.Pixel);
            using var centred = new StringFormat(StringFormat.GenericTypographic)
                { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            pen.DrawString(account.Name[..1].ToUpperInvariant(), font, Brushes.White, badge, centred);
        }
        using var png = new MemoryStream();
        picture.Save(png, ImageFormat.Png);
        return png.ToArray();
    }

    private static Color ColourOf(Account account) =>
        Colours[SHA256.HashData(Encoding.UTF8.GetBytes(account.Name.ToLowerInvariant()))[0] % Colours.Length];
}
