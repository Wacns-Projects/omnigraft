using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
using System.Text;
using OmniGraft.Core;
using Whisper.net;
using Whisper.net.LibraryLoader;

namespace OmniGraft.App;

internal interface IRecogniser
{
    /// Begins to load the model, so that it is ready when the person has finished speaking.
    void Warm(string model);
    /// To English says it in English, whatever was spoken.
    Task<string> ReadAsync(string model, float[] samples, string language, bool toEnglish, CancellationToken cancel);
    /// Gives the memory back. The next use loads the model again.
    Task UnloadAsync();
}

/// <summary>Turns speech into text on this PC, with Whisper. Nothing is sent, logged or saved.</summary>
internal sealed class Recogniser : IRecogniser
{
    /// One thing at a time, also after somebody stopped waiting for it.
    private readonly SemaphoreSlim turn = new(1);
    private WhisperFactory? factory;
    private string loaded = "";
    private static readonly int threads = Cores();

    /// The version for other processors of this kind took over 20 seconds for a short sentence.
    public static bool IsSupported => Avx2.IsSupported && Fma.IsSupported || AdvSimd.Arm64.IsSupported;

    public void Warm(string model) => _ = Task.Run(async () =>
    {
        await turn.WaitAsync();
        try { Load(model); }
        // ReadAsync meets the same problem and tells it.
        catch (Exception e) when (e is not OutOfMemoryException) { }
        finally { turn.Release(); }
    });

    public Task<string> ReadAsync(string model, float[] samples, string language, bool toEnglish, CancellationToken cancel) => Task.Run(async () =>
    {
        await turn.WaitAsync(cancel);
        try
        {
            Load(model);
            var text = new StringBuilder();
            foreach (var (start, length) in SpeechText.Parts(samples))
            {
                if (SpeechText.IsSilent(samples.AsSpan(start, length))) continue;
                // 50 steps are one second. A window as long as the speech is several times faster than the usual 30 seconds, but a very short one repeats words.
                var builder = factory!.CreateBuilder().WithThreads(threads).WithLanguage(language).WithAudioContextSize(Math.Clamp(length / 320 + 128, 512, 1500));
                await using var reader = (toEnglish ? builder.WithTranslate() : builder).Build();
                await foreach (var piece in reader.ProcessAsync(samples.AsMemory(start, length), cancel)) text.Append(piece.Text);
            }
            return text.ToString();
        }
        finally { turn.Release(); }
    }, cancel);

    public Task UnloadAsync() => Task.Run(async () =>
    {
        await turn.WaitAsync();
        try { Drop(); }
        finally { turn.Release(); }
    });

    private void Load(string model)
    {
        if (factory is not null && loaded == model) return;
        Drop();
        if (!IsSupported) throw new GraftException(Dictation.WrongProcessor);
        // Or it looks for graphics cards first.
        RuntimeOptions.RuntimeLibraryOrder = [RuntimeLibrary.Cpu];
        try
        {
            factory = WhisperFactory.FromPath(model, new WhisperFactoryOptions { UseGpu = false });
            // Only this tells that the model couldn't be loaded.
            factory.CreateBuilder();
        }
        catch (Exception e) when (e is WhisperModelLoadException) { throw new GraftException(Phrase.Of("The speech model couldn’t be loaded. Try again. If that doesn’t help, remove it in Settings, then download it again.")); }
        // The loader says little more than that it failed.
        catch (Exception e) when (e is not (OutOfMemoryException or GraftException)) { throw new GraftException(Phrase.Of("The part of OmniGraft that recognises speech couldn’t start. Install OmniGraft again.")); }
        loaded = model;
    }

    private void Drop()
    {
        factory?.Dispose();
        (factory, loaded) = (null, "");
    }

    /// More threads than there are real cores only get in each other's way.
    internal static int Cores()
    {
        const int cores = 0;
        uint size = 0;
        GetLogicalProcessorInformationEx(cores, null, ref size);
        var all = new byte[size];
        var count = 0;
        if (size > 0 && GetLogicalProcessorInformationEx(cores, all, ref size))
            for (var at = 0; at < size; at += BitConverter.ToInt32(all, at + 4)) count++;
        return Math.Clamp(count, 1, Environment.ProcessorCount);
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetLogicalProcessorInformationEx(int what, byte[]? all, ref uint size);
}
