using System.IO;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A sound file of the person's own. Only .wav, because that is all Windows plays everywhere without another program or package.</summary>
internal static class SoundFile
{
    /// Windows reads all of it before it plays.
    public const long MostBytes = 50_000_000;
    /// A longer one is cut off there.
    public static readonly TimeSpan Longest = TimeSpan.FromSeconds(30);

    /// Why it can't be played, or "", and how long it takes. Reads only the beginning. Not for the window's thread: a drive on a network can take long.
    public static (string Problem, TimeSpan Length) Look(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Look(file);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return (Phrase.Of("It isn’t there any more."), default); }
        catch (Exception e) when (e is not OutOfMemoryException) { return (Problem.Describe(e, Phrase.Of("It can’t be read.")), default); }
    }

    internal static (string Problem, TimeSpan Length) Look(Stream file)
    {
        var other = Phrase.Of("It isn’t a .wav file that Windows can play. Save it as WAV with PCM in another program.");
        if (file.Length > MostBytes) return (Phrase.Of($"It is larger than {MostBytes / 1_000_000} MB."), default);
        using var read = new BinaryReader(file);
        try
        {
            if (read.ReadUInt32() != 0x46464952) return (other, default); // RIFF
            read.ReadUInt32();
            if (read.ReadUInt32() != 0x45564157) return (other, default); // WAVE
            uint perSecond = 0;
            while (true)
            {
                var (kind, size) = (read.ReadUInt32(), read.ReadUInt32());
                var next = file.Position + size + size % 2;
                if (kind == 0x20746D66) // fmt
                {
                    // PCM, ADPCM and floating point are what every Windows has a decoder for.
                    if (size < 16 || read.ReadUInt16() is not (1 or 2 or 3) || read.ReadUInt16() is 0 or > 2) return (other, default);
                    read.ReadUInt32();
                    perSecond = read.ReadUInt32();
                    if (perSecond == 0) return (other, default);
                }
                else if (kind == 0x61746164) // data
                {
                    if (perSecond == 0) return (other, default);
                    // The size that it claims can be more than there is.
                    var bytes = Math.Min(size, file.Length - file.Position);
                    return bytes <= 0 ? (Phrase.Of("There is no sound in it."), default) : ("", TimeSpan.FromSeconds((double)bytes / perSecond));
                }
                if (next >= file.Length) return (other, default);
                file.Position = next;
            }
        }
        catch (EndOfStreamException) { return (other, default); }
    }
}
