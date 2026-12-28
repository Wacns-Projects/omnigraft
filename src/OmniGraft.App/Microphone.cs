using System.Runtime.InteropServices;
using OmniGraft.Core;

namespace OmniGraft.App;

internal interface IMicrophone { IRecording Start(TimeSpan longest); }

/// <summary>Sound that is being recorded. Stop closes the microphone and hands over what it heard, from -1 to 1.</summary>
internal interface IRecording { float[] Stop(); }

/// <summary>What Windows offers for recording. Every number is an error, or 0.</summary>
internal interface IWaveCalls
{
    int Open(out nint device);
    int Prepare(nint device, nint header);
    int Add(nint device, nint header);
    int Start(nint device);
    /// Gives the buffer back with what it holds so far.
    int Reset(nint device);
    int Unprepare(nint device, nint header);
    int Close(nint device);
}

/// <summary>The microphone that is chosen in Windows. It is open only between Start and Stop, and the sound is only ever in memory.</summary>
internal sealed class Microphone(IWaveCalls calls) : IMicrophone
{
    public IRecording Start(TimeSpan longest)
    {
        if (calls.Open(out var device) is not 0 and var error) throw Problem(error);
        // One buffer for everything, so nothing has to be fetched while the person speaks.
        var recording = new Recording(calls, device, (int)(longest.TotalSeconds * SpeechText.Rate) * 2);
        error = recording.Begin();
        if (error == 0) return recording;
        recording.Stop();
        throw Problem(error);
    }

    private static GraftException Problem(int error) => new(error switch
    {
        2 or 6 => Phrase.Of("No microphone was found. Connect one, or choose one in Windows’ sound settings."), // MMSYSERR_BADDEVICEID, MMSYSERR_NODRIVER
        4 => Phrase.Of("Another program is using the microphone."), // MMSYSERR_ALLOCATED
        _ => Phrase.Of($"Windows didn’t let OmniGraft use the microphone (error {error}). In Windows’ settings, look under Privacy & security, Microphone, whether desktop apps may use it."),
    });

    private sealed class Recording(IWaveCalls calls, nint device, int bytes) : IRecording
    {
        private nint sound, header;

        public int Begin()
        {
            sound = Marshal.AllocHGlobal(bytes);
            header = Marshal.AllocHGlobal(Marshal.SizeOf<WaveHeader>());
            Marshal.StructureToPtr(new WaveHeader { Data = sound, Length = bytes }, header, false);
            var error = calls.Prepare(device, header);
            if (error == 0) error = calls.Add(device, header);
            return error != 0 ? error : calls.Start(device);
        }

        public float[] Stop()
        {
            if (sound == 0) return [];
            calls.Reset(device);
            var free = calls.Unprepare(device, header) == 0;
            calls.Close(device);
            var heard = new short[Math.Clamp(Marshal.PtrToStructure<WaveHeader>(header).Recorded, 0, bytes) / 2];
            Marshal.Copy(sound, heard, 0, heard.Length);
            var samples = Array.ConvertAll(heard, s => s / 32768f);
            Array.Clear(heard);
            Marshal.Copy(new byte[bytes], 0, sound, bytes);
            // While Windows still holds it, it can't be freed.
            if (free)
            {
                Marshal.FreeHGlobal(sound);
                Marshal.FreeHGlobal(header);
            }
            sound = header = 0;
            return samples;
        }
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct WaveHeader
{
    public nint Data;
    public int Length, Recorded;
    public nint User;
    public uint Flags, Loops;
    public nint Next, Reserved;
}

internal sealed class WaveCalls : IWaveCalls
{
    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct Format { public short Kind, Channels; public int Rate, BytesASecond; public short Block, Bits, Extra; }

    public int Open(out nint device)
    {
        const uint chosenInWindows = 0xFFFFFFFF;
        var format = new Format { Kind = 1, Channels = 1, Rate = SpeechText.Rate, BytesASecond = SpeechText.Rate * 2, Block = 2, Bits = 16 };
        return waveInOpen(out device, chosenInWindows, ref format, 0, 0, 0);
    }
    public int Prepare(nint device, nint header) => waveInPrepareHeader(device, header, Marshal.SizeOf<WaveHeader>());
    public int Add(nint device, nint header) => waveInAddBuffer(device, header, Marshal.SizeOf<WaveHeader>());
    public int Start(nint device) => waveInStart(device);
    public int Reset(nint device) => waveInReset(device);
    public int Unprepare(nint device, nint header) => waveInUnprepareHeader(device, header, Marshal.SizeOf<WaveHeader>());
    public int Close(nint device) => waveInClose(device);

    [DllImport("winmm.dll")] private static extern int waveInOpen(out nint device, uint which, ref Format format, nint callback, nint instance, uint flags);
    [DllImport("winmm.dll")] private static extern int waveInPrepareHeader(nint device, nint header, int size);
    [DllImport("winmm.dll")] private static extern int waveInAddBuffer(nint device, nint header, int size);
    [DllImport("winmm.dll")] private static extern int waveInStart(nint device);
    [DllImport("winmm.dll")] private static extern int waveInReset(nint device);
    [DllImport("winmm.dll")] private static extern int waveInUnprepareHeader(nint device, nint header, int size);
    [DllImport("winmm.dll")] private static extern int waveInClose(nint device);
}
