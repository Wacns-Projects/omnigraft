using System.Text;

namespace OmniGraft.Core;

/// <summary>A link as a square that a phone's camera reads: always 33 dots wide (version 4, level L, mask 0), which holds 78 letters.</summary>
public static class QrCode
{
    public const int Size = 33, Longest = 78;
    private const int Data = 80, Check = 20, Format = 0x77C4;

    /// By column and row. True is dark.
    public static bool[,] Of(string text)
    {
        var bytes = Encoding.ASCII.GetBytes(text);
        if (bytes.Length > Longest) throw new ArgumentException("Too long for this square.", nameof(text));
        var (dots, isFixed) = (new bool[Size, Size], new bool[Size, Size]);
        void Set(int x, int y, bool dark) { if (x is >= 0 and < Size && y is >= 0 and < Size) (dots[x, y], isFixed[x, y]) = (dark, true); }
        for (var i = 0; i < Size; i++) { Set(6, i, i % 2 == 0); Set(i, 6, i % 2 == 0); }
        foreach (var (left, top) in new[] { (3, 3), (Size - 4, 3), (3, Size - 4) })
            for (var x = -4; x <= 4; x++)
                for (var y = -4; y <= 4; y++) Set(left + x, top + y, Math.Max(Math.Abs(x), Math.Abs(y)) is not (2 or 4));
        for (var x = -2; x <= 2; x++)
            for (var y = -2; y <= 2; y++) Set(Size - 7 + x, Size - 7 + y, Math.Max(Math.Abs(x), Math.Abs(y)) != 1);
        for (var i = 0; i < 15; i++)
        {
            var dark = (Format >> i & 1) == 1;
            if (i < 6) Set(8, i, dark); else if (i < 8) Set(8, i + 1, dark); else if (i == 8) Set(7, 8, dark); else Set(14 - i, 8, dark);
            if (i < 8) Set(Size - 1 - i, 8, dark); else Set(8, Size - 15 + i, dark);
        }
        Set(8, Size - 8, true);

        var (all, bit) = (Words(bytes), 0);
        for (var right = Size - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            var goesUp = (right + 1 & 2) == 0;
            for (var step = 0; step < Size; step++)
                for (var x = right; x > right - 2; x--)
                {
                    var y = goesUp ? Size - 1 - step : step;
                    if (isFixed[x, y]) continue;
                    var dark = bit < all.Length * 8 && (all[bit / 8] >> 7 - bit % 8 & 1) == 1;
                    bit++;
                    dots[x, y] = dark ^ (x + y) % 2 == 0;
                }
        }
        return dots;
    }

    /// The text, filled up, and what repairs it when a part can't be read.
    private static byte[] Words(byte[] bytes)
    {
        var all = new byte[Data + Check];
        all[0] = (byte)(0x40 | bytes.Length >> 4);
        all[1] = (byte)(bytes.Length << 4);
        for (var i = 0; i < bytes.Length; i++) { all[i + 1] |= (byte)(bytes[i] >> 4); all[i + 2] = (byte)(bytes[i] << 4); }
        for (var (i, isFirst) = (bytes.Length + 2, true); i < Data; (i, isFirst) = (i + 1, !isFirst)) all[i] = (byte)(isFirst ? 0xEC : 0x11);

        var divisor = new byte[Check];
        divisor[^1] = 1;
        byte root = 1;
        for (var i = 0; i < Check; i++, root = Times(root, 2))
            for (var j = 0; j < Check; j++) divisor[j] = (byte)(Times(divisor[j], root) ^ (j + 1 < Check ? divisor[j + 1] : 0));
        var rest = new byte[Check];
        for (var i = 0; i < Data; i++)
        {
            var factor = (byte)(all[i] ^ rest[0]);
            for (var j = 0; j < Check; j++) rest[j] = (byte)((j + 1 < Check ? rest[j + 1] : 0) ^ Times(divisor[j], factor));
        }
        rest.CopyTo(all, Data);
        return all;
    }

    private static byte Times(byte a, byte b)
    {
        var sum = 0;
        for (var i = 7; i >= 0; i--) sum = sum << 1 ^ (sum >> 7) * 0x11D ^ (b >> i & 1) * a;
        return (byte)sum;
    }
}
