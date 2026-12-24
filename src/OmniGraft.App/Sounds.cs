using System.Runtime.InteropServices;

namespace OmniGraft.App;

/// <summary>Plays one sound at a time, on another thread, and can stop it. Output takes a file, or null for silence, and says whether that worked.</summary>
internal sealed class Sounds(Func<string?, bool> output, Func<string> usual, TimeSpan longest)
{
    [DllImport("winmm.dll", EntryPoint = "PlaySoundW", CharSet = CharSet.Unicode)] private static extern bool PlaySound(string? sound, nint module, uint flags);

    private const uint Async = 0x1, NoDefault = 0x2, FileName = 0x20000;
    /// Of the running app. The usual sound is the one chosen in Windows.
    public static Sounds Windows { get; } = new(file => PlaySound(file, 0, file is null ? 0 : Async | NoDefault | FileName), () => WindowsSounds.ToTry(""), SoundFile.Longest);

    private readonly Lock gate = new();
    private int turn;

    /// The sound is as in Settings.AgentSound. For a file that can't be played, the usual sound is heard, so that nothing goes unnoticed.
    public Task Play(string sound)
    {
        if (sound == Settings.Silent) return Task.CompletedTask;
        var mine = Interlocked.Increment(ref turn);
        return Task.Run(async () =>
        {
            var file = sound.Length > 0 && SoundFile.Look(sound).Problem.Length == 0 ? sound : usual();
            lock (gate)
            {
                // Muted, or followed by another one, while the file was looked at.
                if (mine != turn || file == Settings.Silent) return;
                if (!output(file) && file == sound && usual() is var other && other != Settings.Silent) output(other);
            }
            await Task.Delay(longest);
            lock (gate) if (mine == turn) output(null);
        });
    }

    public Task Stop()
    {
        Interlocked.Increment(ref turn);
        return Task.Run(() => { lock (gate) output(null); });
    }
}
