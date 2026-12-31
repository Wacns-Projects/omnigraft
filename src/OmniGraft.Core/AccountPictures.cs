using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>The pictures that the person chose for accounts, as small square copies in OmniGraft's folder. The file that was chosen can go afterwards.</summary>
public static partial class AccountPictures
{
    public const string FolderName = "pictures";
    private const int Side = 256;
    /// Enough for a photo. A larger one would take long to open.
    private const long LongestFile = 40_000_000;

    [GeneratedRegex(@"^[0-9a-f]{32}\.png$")] private static partial Regex Ours();

    /// Where the picture with that name is. Null for a name that isn't one of ours, so that a changed file leads nowhere else.
    internal static string? PathOf(string root, string? name) => name is not null && Ours().IsMatch(name) ? Path.Combine(root, FolderName, name) : null;

    /// Makes the copy and hands back where it is. The same picture is there only once.
    internal static string Take(string root, string file)
    {
        var folder = Path.Combine(root, FolderName);
        if (Path.GetDirectoryName(Path.GetFullPath(file)) is { } from && Files.Same(from, folder) && PathOf(root, Path.GetFileName(file)) is { } own && File.Exists(own)) return own;
        byte[] made;
        try
        {
            if (new FileInfo(file).Length > LongestFile) throw new GraftException(Phrase.Of("The picture is larger than 40 MB. Choose a smaller one."));
            made = Small(File.ReadAllBytes(file));
        }
        // An unknown format is an ArgumentException, and some damaged files are the others.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or ExternalException or OutOfMemoryException or OverflowException)
        {
            throw new GraftException(Phrase.Of("The picture couldn't be opened. Choose a PNG, JPG or BMP file."));
        }
        var path = Path.Combine(folder, Convert.ToHexStringLower(SHA256.HashData(made))[..32] + ".png");
        if (!File.Exists(path)) Files.WriteAtomic(path, made);
        return path;
    }

    /// The middle of the picture as a square.
    private static byte[] Small(byte[] file)
    {
        using var read = new MemoryStream(file);
        using var whole = Image.FromStream(read);
        // A photo from a phone says how it was held.
        const int held = 0x0112;
        if (whole.PropertyIdList.Contains(held) && whole.GetPropertyItem(held)?.Value is { Length: > 0 } value)
            whole.RotateFlip(value[0] switch { 3 => RotateFlipType.Rotate180FlipNone, 6 => RotateFlipType.Rotate90FlipNone, 8 => RotateFlipType.Rotate270FlipNone, _ => RotateFlipType.RotateNoneFlipNone });
        var side = Math.Min(whole.Width, whole.Height);
        using var small = new Bitmap(Side, Side, PixelFormat.Format32bppArgb);
        using (var pen = Graphics.FromImage(small))
        using (var edge = new ImageAttributes())
        {
            // Without it the edges get lighter.
            edge.SetWrapMode(WrapMode.TileFlipXY);
            (pen.InterpolationMode, pen.PixelOffsetMode) = (InterpolationMode.HighQualityBicubic, PixelOffsetMode.HighQuality);
            pen.DrawImage(whole, new Rectangle(0, 0, Side, Side), (whole.Width - side) / 2, (whole.Height - side) / 2, side, side, GraphicsUnit.Pixel, edge);
        }
        using var made = new MemoryStream();
        small.Save(made, ImageFormat.Png);
        return made.ToArray();
    }

    /// Deletes a copy that no account has any more. An account in the Recycle Bin that had it shows its letter when it comes back.
    internal static void Tidy(string root, string? before, IEnumerable<Account> accounts)
    {
        if (before is null || PathOf(root, Path.GetFileName(before)) is not { } own || accounts.Any(a => a.Picture is { } its && Files.Same(its, own))) return;
        // It is small, and does no harm.
        try { File.Delete(own); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
