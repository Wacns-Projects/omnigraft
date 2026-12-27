using System.IO;
using System.Text;
using OmniGraft.App;
using Xunit;

namespace OmniGraft.AppTests;

/// Nothing here is ever heard: what would play is only written down.
public sealed class SoundTests
{
    public SoundTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    private static byte[] Wave(double seconds, ushort format = 1, int? claims = null, bool extra = true)
    {
        const int perSecond = 8000;
        var data = new byte[(int)(seconds * perSecond)];
        using var file = new MemoryStream();
        using var write = new BinaryWriter(file);
        void Name(string text) => write.Write(Encoding.ASCII.GetBytes(text));
        Name("RIFF"); write.Write(36 + data.Length); Name("WAVE");
        // Other programs put their own parts first, and one of odd length has a byte after it.
        if (extra) { Name("LIST"); write.Write(3); write.Write(new byte[4]); }
        Name("fmt "); write.Write(16); write.Write(format); write.Write((ushort)1); write.Write(perSecond); write.Write(perSecond); write.Write((ushort)1); write.Write((ushort)8);
        Name("data"); write.Write(claims ?? data.Length); write.Write(data);
        return file.ToArray();
    }

    private static string Problem(byte[] file) => SoundFile.Look(new MemoryStream(file)).Problem;

    private static async Task InFolder(Func<string, Task> test)
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try { await test(folder); } finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void Only_a_file_that_Windows_can_play_is_taken()
    {
        Assert.Equal(("", TimeSpan.FromSeconds(2)), SoundFile.Look(new MemoryStream(Wave(2))));
        Assert.Equal("", Problem(Wave(1, format: 3)));
        // The size in it is not believed.
        Assert.Equal(TimeSpan.FromSeconds(1), SoundFile.Look(new MemoryStream(Wave(1, claims: -1))).Length);
        Assert.Equal("There is no sound in it.", Problem(Wave(0)));
        Assert.All([[], [1, 2, 3], Encoding.ASCII.GetBytes("ID3 this is an mp3 with another name"), Wave(1, format: 85), Wave(1)[..30], Wave(1)[..46]], f => Assert.StartsWith("It isn’t a .wav file", Problem(f)));
        using var huge = new Huge();
        Assert.StartsWith("It is larger than 50 MB", SoundFile.Look(huge).Problem);
        Assert.Equal("It isn’t there any more.", SoundFile.Look(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".wav")).Problem);
    }

    private sealed class Huge : MemoryStream { public override long Length => SoundFile.MostBytes + 1; }

    [Fact]
    public Task A_sound_that_can_not_be_played_is_replaced_and_a_long_one_is_cut_off() => InFolder(async folder =>
    {
        var file = Path.Combine(folder, "a.wav");
        List<string?> played = [];
        var works = true;
        var sounds = new Sounds(f => { played.Add(f); return works || f != file; }, () => "usual", TimeSpan.Zero);
        await sounds.Play(file);
        Assert.Equal(["usual", null], played);
        File.WriteAllBytes(file, Wave(1));
        played.Clear();
        await sounds.Play(file);
        Assert.Equal([file, null], played);
        (works, _) = (false, 0);
        played.Clear();
        await sounds.Play(file);
        Assert.Equal([file, "usual", null], played);
        played.Clear();
        await sounds.Play(Settings.Silent);
        Assert.Empty(played);
    });

    [Fact]
    public async Task Muting_stops_what_plays_and_what_is_about_to()
    {
        List<string?> played = [];
        using var looked = new ManualResetEventSlim();
        using var go = new ManualResetEventSlim();
        var sounds = new Sounds(f => { played.Add(f); return true; }, () => { looked.Set(); go.Wait(TimeSpan.FromSeconds(30)); return "usual"; }, TimeSpan.Zero);
        var playing = sounds.Play("");
        Assert.True(looked.Wait(TimeSpan.FromSeconds(30)));
        await sounds.Stop();
        go.Set();
        await playing;
        Assert.Equal([null], played);
        var stopped = 0;
        var model = new MainModel(new DemoBackend()) { StopSound = () => stopped++ };
        model.MuteSounds = true;
        model.MuteSounds = false;
        Assert.Equal(1, stopped);
    }

    [Fact]
    public Task A_file_of_ones_own_is_chosen_kept_and_told_about_when_it_is_gone() => InFolder(async folder =>
    {
        var (good, bad) = (Path.Combine(folder, "mine.wav"), Path.Combine(folder, "bad.wav"));
        File.WriteAllBytes(good, Wave(31));
        File.WriteAllText(bad, "no");
        List<string> played = [];
        var model = new MainModel(new DemoBackend()) { PlaySound = played.Add, LimitSound = "chimes.wav" };
        await model.ChooseSoundFileAsync(bad);
        Assert.Equal("chimes.wav", model.LimitSound);
        Assert.StartsWith("“bad.wav” wasn’t taken. It isn’t a .wav file", model.LimitSoundState);
        await model.ChooseSoundFileAsync(good);
        Assert.Equal((WindowsSounds.Own, good, "It is long. Only its first 30 seconds are played."), (model.LimitSound, model.LimitSoundPath, model.LimitSoundState));
        model.TryLimitSound();
        Assert.Equal(good, Assert.Single(played));
        model.Settings.Save(folder);
        Assert.Equal((WindowsSounds.Own, good), (Settings.Load(folder).LimitSound, Settings.Load(folder).LimitSoundFile));
        File.Delete(good);
        await model.LookAtSoundAsync();
        Assert.StartsWith("“mine.wav” can’t be played. It isn’t there any more. You hear Windows’ notification sound", model.LimitSoundState);
        // Another sound can be chosen, and the file stays in the list.
        model.LimitSound = "";
        Assert.Equal("", model.LimitSoundState);
        Assert.Contains(model.LimitSoundChoices, c => c == new Choice<string>(WindowsSounds.Own, "mine.wav"));
        File.WriteAllText(Path.Combine(folder, "settings.json"), """{ "LimitSound": "own", "LimitSoundFile": null }""");
        Assert.Equal("", Settings.Load(folder).LimitSound);
    });

    /// Play, and opening Settings again, look at the sound chosen before.
    [Theory]
    [InlineData("")]
    [InlineData("It is broken.")]
    public async Task A_file_on_a_slow_drive_is_not_forgotten_when_the_old_one_is_looked_at(string problem)
    {
        using var newRead = new ManualResetEventSlim();
        using var oldRead = new ManualResetEventSlim();
        var model = new MainModel(new DemoBackend()) { LookAtFile = _ => ("", default) };
        await model.ChooseSoundFileAsync("old.wav");
        model.LookAtFile = path =>
        {
            Assert.True((path == "old.wav" ? oldRead : newRead).Wait(TimeSpan.FromSeconds(30)));
            return (path == "old.wav" ? "It isn’t there any more." : problem, default);
        };
        var choosing = model.ChooseSoundFileAsync("new.wav");
        var looking = model.LookAtSoundAsync();
        newRead.Set();
        await choosing;
        var said = model.LimitSoundState;
        Assert.Equal(problem.Length > 0 ? "“new.wav” wasn’t taken. It is broken." : "", said);
        Assert.Equal(problem.Length > 0 ? "old.wav" : "new.wav", model.Settings.LimitSoundFile);
        // What the look at the old one found comes too late to replace that.
        oldRead.Set();
        await looking;
        Assert.Equal(said, model.LimitSoundState);
        // Another choice in the meantime is what the person wants.
        newRead.Reset();
        choosing = model.ChooseSoundFileAsync("late.wav");
        model.LimitSound = "chimes.wav";
        newRead.Set();
        await choosing;
        Assert.Equal(("chimes.wav", ""), (model.LimitSound, model.LimitSoundState));
    }
}
