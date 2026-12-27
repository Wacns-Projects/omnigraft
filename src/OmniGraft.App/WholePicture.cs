using System.Buffers.Binary;

namespace OmniGraft.App;

/// <summary>Whether a picture was cut off or damaged on its way. Windows says nothing about it, and leaves the rest of the picture empty.</summary>
internal static class WholePicture
{
    public static bool Is(ReadOnlySpan<byte> its) => its[0] switch { 0x89 => IsPng(its), 0xFF => IsJpeg(its), _ => IsBmp(its) };

    /// Every part has a checksum, up to one that says it is the last.
    private static bool IsPng(ReadOnlySpan<byte> its)
    {
        for (its = its[8..]; its.Length >= 12;)
        {
            var length = BinaryPrimitives.ReadUInt32BigEndian(its);
            if (length > its.Length - 12) return false;
            var part = its.Slice(4, 4 + (int)length);
            // Only what can be left out begins with a small letter.
            if (part[0] < 'a' && Sum(part) != BinaryPrimitives.ReadUInt32BigEndian(its[(8 + (int)length)..])) return false;
            if (part.StartsWith("IEND"u8)) return true;
            its = its[(12 + (int)length)..];
        }
        return false;
    }

    private static readonly uint[] Sums = [.. Enumerable.Range(0, 256).Select(n => Enumerable.Range(0, 8).Aggregate((uint)n, (sum, _) => (sum & 1) != 0 ? sum >> 1 ^ 0xEDB88320 : sum >> 1))];
    private static uint Sum(ReadOnlySpan<byte> part)
    {
        var sum = uint.MaxValue;
        foreach (var b in part) sum = Sums[(byte)(sum ^ b)] ^ sum >> 8;
        return ~sum;
    }

    /// It has no checksum, but a mark at its end. A small picture inside, for a preview, has one too, so the parts before the large one are stepped over.
    private static bool IsJpeg(ReadOnlySpan<byte> its)
    {
        const byte begins = 0xDA;
        for (its = its[2..]; its.Length >= 4 && its[0] == 0xFF;)
        {
            if (its[1] == begins) return its.IndexOf((ReadOnlySpan<byte>)[0xFF, 0xD9]) > 0;
            // Any number of these can stand before a mark.
            if (its[1] == 0xFF) { its = its[1..]; continue; }
            var length = 2 + BinaryPrimitives.ReadUInt16BigEndian(its[2..]);
            if (length > its.Length) return false;
            its = its[length..];
        }
        return false;
    }

    private static bool IsBmp(ReadOnlySpan<byte> its)
    {
        const int plain = 0, masks = 3;
        if (its.Length < 54) return false;
        int At(ReadOnlySpan<byte> all, int at) => BinaryPrimitives.ReadInt32LittleEndian(all[at..]);
        // Very old and packed ones have no length that could be calculated.
        if (At(its, 14) < 40 || At(its, 30) is not (plain or masks)) return true;
        var row = ((long)At(its, 18) * BinaryPrimitives.ReadUInt16LittleEndian(its[28..]) + 31) / 32 * 4;
        return (uint)At(its, 10) + row * Math.Abs((long)At(its, 22)) <= its.Length;
    }
}
