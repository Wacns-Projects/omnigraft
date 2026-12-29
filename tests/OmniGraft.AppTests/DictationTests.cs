using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// <summary>Stands in for the keyboard, the windows and the clipboard. No test touches the real ones.</summary>
internal sealed class FakeDesk : IDictationDesk
{
    public event Action? KeyPressed, EscapePressed;
    public int? Key;
    public bool Taken, Elevated, Password, Escape, ClipboardBusy, Disposed;
    public HashSet<int> Down = [];
    public TypingPlace Place = new(1, 2);
    public string Box = "box 1";
    public bool WholeWindow, Silent, Button;
    /// Before each answer about the box.
    public Action? Asked;
    public string Typed = "", Clipboard = "";
    public List<string> Pieces = [];
    /// After each piece.
    public Action<string>? Sent;
    /// How many units Windows takes before it takes no more.
    public int Takes = int.MaxValue;

    public bool TakeKey(int? key) { Key = Taken ? null : key; return !Taken; }
    public void TakeEscape(bool on) => Escape = on;
    public bool IsDown(int key) => Down.Contains(key);
    public TypingPlace Front() => Place;
    public bool MayTypeInto(nint window) => !Elevated;
    public Task<TypingBox?> BoxAsync()
    {
        Asked?.Invoke();
        return Task.FromResult<TypingBox?>(Silent ? null : new(Password, Box, WholeWindow, Button));
    }
    public int Send(string text)
    {
        var part = text[..Math.Min(text.Length, Takes - Typed.Length)];
        Typed += part;
        Pieces.Add(part);
        Sent?.Invoke(part);
        return part.Length;
    }
    public void Copy(string text) => Clipboard = ClipboardBusy ? throw new ExternalException() : text;
    public void Press() => KeyPressed?.Invoke();
    public void PressEscape() => EscapePressed?.Invoke();
    public void Dispose() => Disposed = true;
}

internal sealed class FakeMicrophone : IMicrophone, IRecording
{
    public float[] Sound = Loud(1), Given = [];
    public Exception? Problem;
    public bool Open;
    public int Opened;
    public static float[] Loud(double seconds) => Enumerable.Range(0, (int)(seconds * SpeechText.Rate)).Select(i => 0.2f * MathF.Sin(i / 5f)).ToArray();
    /// A headset that is going away can keep Windows busy here. Set by the test when it lets go.
    public ManualResetEventSlim? StartHangs, StopHangs;
    public readonly ManualResetEventSlim Closed = new();
    public IRecording Start(TimeSpan longest) { StartHangs?.Wait(); if (Problem is not null) throw Problem; Open = true; Opened++; return this; }
    public float[] Stop() { StopHangs?.Wait(); Open = false; Closed.Set(); return Given = [.. Sound]; }
}

internal sealed class FakeRecogniser : IRecogniser
{
    public Func<CancellationToken, Task<string>> Says = _ => Task.FromResult(" Send me the notes.");
    public string Language = "", Model = "";
    public bool ToEnglish;
    public int Reads, Unloads;
    public void Warm(string model) { }
    public Task<string> ReadAsync(string model, float[] samples, string language, bool toEnglish, CancellationToken cancel) { (Model, Language, ToEnglish) = (model, language, toEnglish); Reads++; return Says(cancel); }
    public Task UnloadAsync() { Unloads++; return Task.CompletedTask; }
}

public sealed partial class DictationTests : IDisposable
{
    private const int F9 = 0x78, Ctrl = 0x11;
    private readonly string folder = Directory.CreateTempSubdirectory("og-dictation-").FullName;
    private readonly DictationSettings settings = new() { On = true, Language = "en" };
    private readonly FakeDesk desk = new();
    private readonly FakeMicrophone microphone = new();
    private readonly FakeRecogniser recogniser = new();
    private readonly List<(TimeSpan Time, TaskCompletionSource Done)> long_ = [];
    private static readonly TimeSpan Usual = TimeSpan.FromMinutes(1);
    /// Set when it begins to wait as long as is usual.
    private readonly TaskCompletionSource<TaskCompletionSource> usual = new();
    private TimeSpan time;
    /// What happens at each look at the key. By default it is let go at the tenth.
    private Action<int> look;
    private int looks, saved;
    private readonly List<DictationStage> stages = [];

    public DictationTests()
    {
        SynchronizationContext.SetSynchronizationContext(new OneThread());
        look = n => { if (n == 10) desk.Down.Clear(); };
        // A file of the right length counts as there, because only a checked one gets the name.
        using var file = File.Create(Path.Combine(folder, SpeechModel.All[0].File));
        file.SetLength(SpeechModel.All[0].Bytes);
    }

    public void Dispose() => Directory.Delete(folder, true);

    [Fact]
    public async Task The_list_of_keys_has_the_dictation_key_only_while_it_works()
    {
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        (model.Settings.Dictation.On, model.Settings.Dictation.Model) = (true, SpeechModel.All[0].Id);
        bool IsListed() => KeyList.Of(model).SelectMany(g => g.Lines).Any(l => l.Keys == $"Hold {model.Settings.Dictation.Key}");
        // Chosen, but not started.
        Assert.False(IsListed());
        var dictation = model.Dictation;
        dictation.IsSupported = () => true;
        dictation.Start(desk, microphone, recogniser, new(folder) { Metered = () => false });
        await dictation.Tidied;
        Assert.True(IsListed());
        desk.Taken = true;
        dictation.Renew();
        Assert.False(IsListed());
        dictation.Dispose();
    }

    private Dictation Make(bool supported = true, TimeSpan? mayTake = null, SpeechModels? models = null, bool start = true)
    {
        var made = new Dictation(settings, () => saved++)
        {
            IsSupported = () => supported, Clock = () => time, Patience = _ => Usual, MicrophoneMayTake = mayTake ?? Usual, CancelMayTake = mayTake ?? Usual,
            Now = () => Today, Past = past, MayKeep = () => mayKeep, MayTrim = () => mayTrim,
            Wait = (t, stop) =>
            {
                if (t >= TimeSpan.FromSeconds(1)) { var one = new TaskCompletionSource(); stop.Register(() => one.TrySetCanceled()); long_.Add((t, one)); if (t == Usual) usual.TrySetResult(one); return one.Task; }
                time += t;
                look(++looks);
                stop.ThrowIfCancellationRequested();
                return Task.CompletedTask;
            },
        };
        made.PropertyChanged += (_, _) => { if (stages.LastOrDefault() != made.Stage) stages.Add(made.Stage); };
        if (start) made.Start(desk, microphone, recogniser, models ?? new(folder) { Metered = () => false });
        // Or it could still be looking when the folder is deleted.
        made.Tidied.Wait();
        return made;
    }

    private async Task<Dictation> Hold(Dictation? made = null)
    {
        made ??= Make();
        desk.Down.Add(F9);
        looks = 0;
        await made.HoldAsync();
        Assert.False(microphone.Open);
        Assert.False(desk.Escape);
        return made;
    }

    [Fact]
    public async Task Hands_free_it_goes_on_until_the_key_is_pressed_again()
    {
        settings.HandsFree = true;
        var made = Make();
        Assert.Equal("Ready. Press F9, speak, then press it again.", made.State);
        // Let go at once, and pressed again at the thirtieth look.
        look = n => { desk.Down.Clear(); if (n == 30) { Assert.Equal(("Press F9 again when you have finished", ""), (made.LetGo, desk.Typed)); desk.Press(); } };
        await Hold(made);
        Assert.Equal(("Send me the notes. ", 1), (desk.Typed, microphone.Opened));
        // One more after the words are typed.
        Assert.Equal(31, looks);
        // The second press ends that one and not the next.
        desk.Typed = "";
        await Hold(made);
        Assert.Equal(("Send me the notes. ", "", 31, 2), (desk.Typed, made.Message, looks, microphone.Opened));
        look = n => { if (n == 5) desk.PressEscape(); };
        desk.Typed = "";
        await Hold(made);
        Assert.Equal("", desk.Typed);
    }

    [Fact]
    public async Task Another_language_can_be_typed_in_English()
    {
        settings.ToEnglish = true;
        var made = Make();
        Assert.False(made.CanTranslate);
        await Hold(made);
        Assert.False(recogniser.ToEnglish);
        made.Language = "de";
        await Hold(made);
        Assert.Equal(("de", true), (recogniser.Language, recogniser.ToEnglish));
        // Japanese has no spaces, but the English that is typed has.
        made.Language = "ja";
        await Hold(made);
        Assert.EndsWith("Send me the notes. ", desk.Typed);
    }

    [Fact]
    public async Task Words_are_typed_when_the_key_is_let_go()
    {
        var made = Make();
        Assert.Equal((F9, "Ready. Hold F9, speak, then let go."), (desk.Key, made.State));
        await Hold(made);
        Assert.Equal("Send me the notes. ", desk.Typed);
        Assert.Equal([DictationStage.Starting, DictationStage.Listening, DictationStage.Writing, DictationStage.Idle], stages.SkipWhile(s => s == DictationStage.Idle));
        Assert.Equal(("en", "", 1), (recogniser.Language, desk.Clipboard, microphone.Opened));
        // The sound is gone from memory.
        Assert.All(microphone.Given, s => Assert.Equal(0, s));
        // The model stays loaded for five minutes.
        Assert.Equal(0, recogniser.Unloads);
        Assert.Equal(Dictation.StaysLoaded, Assert.Single(long_).Time);
        long_[0].Done.SetResult();
        Assert.Equal(1, recogniser.Unloads);
    }

    [Fact]
    public async Task Nothing_works_until_it_is_turned_on_and_the_model_is_there()
    {
        settings.On = false;
        var made = Make();
        Assert.Equal((null, ""), (desk.Key, made.State));
        await Hold(made);
        Assert.Equal(0, microphone.Opened);
        File.Delete(Path.Combine(folder, SpeechModel.All[0].File));
        made.On = true;
        Assert.Equal((null, "Not ready yet. Download the speech model first.", 1), (desk.Key, made.State, saved));
        Assert.Equal("Download", made.ModelButton);
        Assert.Equal("Dictation doesn’t work in the demo.", Make(start: false).State);
    }

    [Fact]
    public void It_says_why_it_cannot_work()
    {
        desk.Taken = true;
        Assert.Equal("F9 is already in use by another program. Choose another key.", Make().State);
        desk.Taken = false;
        var old = Make(supported: false);
        Assert.Equal((null, false, false, "This PC’s processor isn’t supported. Recognising speech needs one with AVX2."), (desk.Key, old.On, old.CanTurnOn, old.State));
    }

    [Fact]
    public async Task Held_keys_are_waited_for_and_typing_stops_when_one_stays_down()
    {
        look = n => { if (n == 10) desk.Down = [Ctrl]; if (n == 20) { Assert.Equal("", desk.Typed); desk.Down.Clear(); } };
        await Hold();
        Assert.Equal("Send me the notes. ", desk.Typed);
        desk.Typed = "";
        look = n => desk.Down = [Ctrl];
        var made = await Hold();
        Assert.Equal(("", "Send me the notes.", "A key was still held down, so OmniGraft stopped typing. These are the words:"), (desk.Typed, made.Words, made.Message));
    }

    [Fact]
    public async Task Words_for_a_window_that_is_no_longer_in_front_are_shown_instead()
    {
        recogniser.Says = _ => { desk.Place = new(1, 3); return Task.FromResult("Send me the notes."); };
        var made = await Hold();
        Assert.Equal(("", "Send me the notes.", "You went to another place, so OmniGraft stopped typing. These are the words:"), (desk.Typed, made.Words, made.Message));
        // They stay until they are closed.
        Assert.DoesNotContain(long_, l => l.Time == Dictation.StaysTold);
        Assert.Equal("You went to another place, so OmniGraft stopped typing. These are the words: Send me the notes. To copy them, open the menu of OmniGraft’s icon by the clock.", made.Spoken);
        made.CopyWords();
        Assert.Equal(("Send me the notes.", "The words are on the clipboard.", "Send me the notes."), (desk.Clipboard, made.Message, made.Words));
        Assert.Equal("The words are on the clipboard. Send me the notes.", made.Spoken);
        // Now they are somewhere else, so nobody has to close them.
        Assert.Contains(long_, l => l.Time == Dictation.StaysTold);
        made.Close();
        Assert.Equal((DictationStage.Idle, ""), (made.Stage, made.Words));
    }

    [Fact]
    public async Task Only_the_rest_is_shown_when_the_window_changes_while_typing()
    {
        recogniser.Says = _ => Task.FromResult(string.Join(' ', Enumerable.Repeat("word", 30)));
        desk.Sent = _ => { if (desk.Pieces.Count == 2) desk.Place = new(9, 9); };
        var made = await Hold();
        Assert.Equal(80, desk.Typed.Length);
        Assert.EndsWith("These words are missing there:", made.Message);
        Assert.Equal(string.Join(' ', Enumerable.Repeat("word", 30)), desk.Typed + made.Words);
    }

    [Fact]
    public async Task Windows_that_take_no_typing_are_left_alone()
    {
        desk.Elevated = true;
        var made = await Hold();
        Assert.Equal((0, "", ""), (microphone.Opened, desk.Typed, made.Words));
        Assert.StartsWith("This program has more rights than OmniGraft", made.Message);
        desk.Elevated = false;
        desk.Password = true;
        made = await Hold();
        Assert.Equal(("This is a box for a password, so nothing is typed into it.", 0, ""), (made.Message, recogniser.Reads, desk.Typed));
        // One that turned up meanwhile.
        desk.Password = false;
        recogniser.Says = _ => { desk.Password = true; return Task.FromResult("Hello there"); };
        made = await Hold();
        Assert.Equal(("", "Hello there"), (desk.Typed, made.Words));
        desk.Password = false;
        recogniser.Says = _ => Task.FromResult("Hello there");
        desk.Takes = 5;
        made = await Hold();
        Assert.Equal(("Hello", "there", "Windows didn’t let OmniGraft type here. These words are missing there:"), (desk.Typed, made.Words, made.Message));
        desk.Place = default;
        Assert.Equal("There is no window to type into.", (await Hold()).Message);
    }

    [Fact]
    public async Task Silence_and_short_presses_are_not_read()
    {
        microphone.Sound = new float[32_000];
        var made = await Hold();
        Assert.StartsWith("Nothing was heard.", made.Message);
        Assert.Contains(long_, l => l.Time == Dictation.StaysTold);
        long_.Single(l => l.Time == Dictation.StaysTold).Done.SetResult();
        Assert.Equal(DictationStage.Idle, made.Stage);
        microphone.Sound = FakeMicrophone.Loud(0.2);
        Assert.Equal("Hold F9 while you speak, and let go when you have finished.", (await Hold()).Message);
        Assert.Equal(0, recogniser.Reads);
        microphone.Sound = FakeMicrophone.Loud(1);
        recogniser.Says = _ => Task.FromResult(" [BLANK_AUDIO] (water running)");
        Assert.Equal(("No words were recognised.", ""), ((await Hold()).Message, desk.Typed));
    }

    [Fact]
    public async Task Escape_cancels_while_listening_and_while_writing()
    {
        look = n => { if (n == 3) { Assert.True(desk.Escape && microphone.Open); desk.PressEscape(); } };
        var made = await Hold();
        Assert.Equal((0, "", DictationStage.Idle), (recogniser.Reads, desk.Typed, made.Stage));
        look = n => desk.Down.Clear();
        // One that doesn't stop at once isn't waited for.
        recogniser.Says = _ => { desk.PressEscape(); return new TaskCompletionSource<string>().Task; };
        made = await Hold();
        Assert.Equal((1, "", "", DictationStage.Idle), (recogniser.Reads, desk.Typed, made.Message, made.Stage));
    }

    [Fact]
    public async Task What_goes_wrong_is_said()
    {
        // What an unknown error says could have words of the person in it.
        recogniser.Says = _ => throw new InvalidOperationException("secret words");
        Assert.Equal("Something went wrong, so nothing was typed. Try again.", (await Hold()).Message);
        microphone.Problem = new GraftException("No microphone was found.");
        Assert.Equal("No microphone was found.", (await Hold()).Message);
        Assert.Equal("", desk.Typed);
    }

    /// Holds the key, lets go, and waits as long as is usual. The words come when the test hands them over.
    private async Task<(Dictation Made, Task Held, TaskCompletionSource<string> Words)> HoldUntilLate(Dictation? made = null)
    {
        made ??= Make();
        var words = new TaskCompletionSource<string>();
        recogniser.Says = _ => words.Task;
        desk.Down.Add(F9);
        looks = 0;
        var held = made.HoldAsync();
        var over = await usual.Task.WaitAsync(Usual);
        Assert.True(desk.Escape);
        var told = new TaskCompletionSource();
        made.Told += () => told.TrySetResult();
        over.SetResult();
        await told.Task.WaitAsync(Usual);
        return (made, held, words);
    }

    [Fact]
    public async Task On_a_slow_PC_the_words_are_shown_later_and_nothing_is_lost()
    {
        var told = new List<string>();
        var first = Make();
        first.Told += () => told.Add(first.Message);
        var (made, held, words) = await HoldUntilLate(first);
        const string late = "This takes longer than usual. The PC may be busy. You can go on with something else: the words will be shown here, and not typed.";
        Assert.Equal((DictationStage.Writing, late, true), (made.Stage, made.Message, made.CanCancel));
        Assert.Equal([late], told);
        // The microphone is off, and Escape works in other programs again.
        Assert.Equal((false, false, false), (microphone.Open, desk.Escape, held.IsCompleted));
        // Another press doesn't start a second one or hide what is going on.
        await made.HoldAsync();
        Assert.Equal((late, 1), (made.Message, microphone.Opened));
        words.SetResult("Send me the notes.");
        await held;
        Assert.Equal(("", "Send me the notes.", "This took so long that you may have gone to another place, so nothing was typed. These are the words:"), (desk.Typed, made.Words, made.Message));
        Assert.Equal("Cancel (Esc)", made.CancelText);
        // The next one works as always.
        made.CopyWords();
        recogniser.Says = _ => Task.FromResult("Thank you.");
        await Hold(made);
        Assert.Equal(("Thank you. ", DictationStage.Idle), (desk.Typed, made.Stage));
    }

    [Fact]
    public async Task What_takes_long_can_be_cancelled()
    {
        var (made, held, _) = await HoldUntilLate();
        made.Cancel();
        await held;
        Assert.Equal((DictationStage.Idle, "", "", "Cancel (Esc)"), (made.Stage, made.Words, desk.Typed, made.CancelText));
    }

    [Fact]
    public async Task Words_that_nobody_copied_outlast_the_next_dictation()
    {
        recogniser.Says = _ => { desk.Place = new(1, 3); return Task.FromResult("First words."); };
        var made = await Hold();
        Assert.Equal("First words.", made.Words);
        recogniser.Says = _ => Task.FromResult("Typed words.");
        await Hold(made);
        Assert.Equal(("Typed words. ", "First words.", "These words from before aren’t copied yet:"), (desk.Typed, made.Words, made.Message));
        // Together with others that couldn't be typed.
        recogniser.Says = _ => { desk.Place = new(1, 4); return Task.FromResult("Second words."); };
        await Hold(made);
        Assert.Equal(("First words. Second words.", "You went to another place, so OmniGraft stopped typing. These are the words:"), (made.Words, made.Message));
        // Also when the next one is cancelled.
        look = n => { if (n == 3) desk.PressEscape(); };
        await Hold(made);
        Assert.Equal("First words. Second words.", made.Words);
        look = n => { if (n == 10) desk.Down.Clear(); };
        made.CopyWords();
        recogniser.Says = _ => Task.FromResult("Last.");
        await Hold(made);
        Assert.Equal((DictationStage.Idle, ""), (made.Stage, made.Words));
        made.Close();
        Assert.Equal(DictationStage.Idle, made.Stage);
    }

    /// Waits for the state, because the microphone is opened beside this thread.
    private static async Task Until(Dictation made, DictationStage stage)
    {
        var there = new TaskCompletionSource();
        made.PropertyChanged += (_, _) => { if (made.Stage == stage) there.TrySetResult(); };
        if (made.Stage != stage) await there.Task.WaitAsync(Usual);
    }

    [Fact]
    public async Task A_microphone_that_hangs_while_it_opens_can_be_cancelled_and_is_closed_when_it_opens()
    {
        using var hangs = microphone.StartHangs = new();
        var made = Make();
        desk.Down.Add(F9);
        var held = made.HoldAsync();
        await Until(made, DictationStage.Starting);
        desk.PressEscape();
        await held.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal((DictationStage.Idle, false, 0), (made.Stage, desk.Escape, microphone.Opened));
        hangs.Set();
        Assert.True(microphone.Closed.Wait(Usual));
        Assert.Equal((false, 1), (microphone.Open, microphone.Opened));
        // The key works again.
        microphone.StartHangs = null;
        await Hold(made);
        Assert.Equal("Send me the notes. ", desk.Typed);
    }

    [Fact]
    public async Task A_microphone_that_never_opens_or_closes_is_given_up()
    {
        using var hangs = microphone.StartHangs = new();
        var made = Make(mayTake: TimeSpan.FromMilliseconds(200));
        desk.Down.Add(F9);
        await made.HoldAsync().WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(("The microphone didn’t start in time. Check that it is connected, then try again.", false), (made.Message, desk.Escape));
        hangs.Set();
        Assert.True(microphone.Closed.Wait(Usual));
        microphone.StartHangs = null;
        microphone.Closed.Reset();
        using var stays = microphone.StopHangs = new();
        // Opening it is quick, but the PC may be busy.
        made = Make(mayTake: TimeSpan.FromSeconds(3));
        desk.Down.Add(F9);
        looks = 0;
        await made.HoldAsync().WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(("The microphone didn’t stop in time, so what you said was lost. Check that it is connected, then try again.", false, 0), (made.Message, desk.Escape, recogniser.Reads));
        stays.Set();
        Assert.True(microphone.Closed.Wait(Usual));
        Assert.False(microphone.Open);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Cancel_works_while_the_microphone_hangs_when_it_closes(bool before)
    {
        using var hangs = microphone.StopHangs = new();
        var made = new Dictation(settings, () => { }) { IsSupported = () => true, CancelMayTake = TimeSpan.FromMilliseconds(200), Wait = (_, _) => Task.Delay(5) };
        made.Start(desk, microphone, recogniser, new(folder) { Metered = () => false });
        await made.Tidied;
        desk.Down.Add(F9);
        var held = made.HoldAsync();
        await Until(made, DictationStage.Listening);
        if (before) made.Cancel();
        desk.Down.Clear();
        await Task.Delay(100);
        made.Cancel();
        await held.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal((DictationStage.Idle, false, 0), (made.Stage, desk.Escape, recogniser.Reads));
        hangs.Set();
        Assert.True(microphone.Closed.Wait(Usual));
        Assert.False(microphone.Open);
        made.Dispose();
    }

    [Fact]
    public async Task Two_minutes_are_the_most()
    {
        look = _ => { };
        microphone.Sound = FakeMicrophone.Loud(120);
        var made = Make();
        made.PropertyChanged += (_, _) => { if (made.Stage == DictationStage.Writing) { Assert.Equal("2 minutes are over. Let go of F9. Writing…", made.Message); desk.Down.Clear(); } };
        await Hold(made);
        Assert.InRange(time, Dictation.Longest, Dictation.Longest + TimeSpan.FromSeconds(1));
        Assert.Equal("Send me the notes. ", desk.Typed);
    }

    [Fact]
    public async Task Another_box_of_the_same_window_gets_no_words()
    {
        const string moved = "You went to another place, so OmniGraft stopped typing. These are the words:";
        recogniser.Says = _ => { desk.Box = "box 2"; return Task.FromResult("Send me the notes."); };
        var made = await Hold();
        Assert.Equal(("", "Send me the notes.", moved), (desk.Typed, made.Words, made.Message));
        // One that tells its boxes apart only after the first question can't be compared.
        desk.WholeWindow = true;
        recogniser.Says = _ => { (desk.Box, desk.WholeWindow) = ("box 3", false); return Task.FromResult("Send me the notes."); };
        await Hold();
        Assert.Equal("Send me the notes. ", desk.Typed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_box_is_looked_at_again_after_waiting_for_a_key(bool password)
    {
        // The key is let go only after the words are there, and the person has gone to another box by then.
        look = n =>
        {
            if (n == 10) desk.Down = [Ctrl];
            if (n == 20) { if (password) desk.Password = true; else desk.Box = "box 2"; desk.Down.Clear(); }
        };
        Assert.StartsWith(password ? "This is a box for a password" : "You went to another place", (await Hold()).Message);
        Assert.Equal("", desk.Typed);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task Another_box_between_two_pieces_gets_none_of_the_rest(bool password, bool firstWasUnknown)
    {
        var said = string.Join(' ', Enumerable.Repeat("Send me the notes.", 10));
        recogniser.Says = _ => Task.FromResult(said);
        // Then only the look before the first piece tells which box it is.
        if (firstWasUnknown) { desk.WholeWindow = true; recogniser.Says = _ => { desk.WholeWindow = false; return Task.FromResult(said); }; }
        desk.Sent = _ => { if (password) desk.Password = true; else desk.Box = "box 2"; };
        var made = await Hold();
        Assert.Single(desk.Pieces);
        Assert.StartsWith(password ? "This is a box for a password" : "You went to another place", made.Message);
        Assert.Equal(said.Replace(" ", ""), (desk.Typed + made.Words).Replace(" ", ""));
    }

    [Fact]
    public async Task A_key_pressed_while_the_box_is_looked_at_is_waited_for_too()
    {
        var asked = 0;
        desk.Asked = () => { if (++asked == 2) desk.Down = [Ctrl]; };
        look = n =>
        {
            if (n == 10) desk.Down.Clear();
            if (n == 20) { Assert.Equal("", desk.Typed); desk.Password = true; desk.Down.Clear(); }
        };
        await Hold();
        Assert.Equal(("", 3), (desk.Typed, asked));
    }

    [Fact]
    public async Task Without_an_answer_about_the_box_nothing_is_typed()
    {
        desk.Silent = true;
        var made = await Hold();
        Assert.Equal(("", "Send me the notes.", "This program didn’t say in time whether this is a box for a password, so OmniGraft stopped typing. These are the words:"), (desk.Typed, made.Words, made.Message));
    }

    [Fact]
    public async Task An_old_answer_about_the_box_is_not_used()
    {
        // Without an answer in time, this PC was too slow for the limit. The first two always wait for all of it, so it begins short.
        var limit = TimeSpan.FromMilliseconds(300);
        TypingBox? answer;
        while ((answer = await Next()) is null) Assert.True((limit *= 5) < TimeSpan.FromSeconds(10), "The new answer never came.");
        Assert.Equal(new TypingBox(true, "new"), answer);

        async Task<TypingBox?> Next()
        {
            using var first = new ManualResetEventSlim();
            var asked = 0;
            var question = new BoxQuestion(() =>
            {
                if (Interlocked.Increment(ref asked) > 1) return new(true, "new");
                first.Wait();
                return new(false, "old");
            }, limit);
            Assert.Null(await question.AskAsync());
            // It still hangs, so it isn't asked again.
            Assert.Null(await question.AskAsync());
            Assert.Equal(1, asked);
            var next = question.AskAsync();
            first.Set();
            return await next;
        }
    }

    [Fact]
    public async Task The_limit_is_told_when_the_microphone_was_a_little_late()
    {
        look = _ => { };
        microphone.Sound = FakeMicrophone.Loud(119.9);
        var made = Make();
        var told = "";
        made.PropertyChanged += (_, _) => { if (made.Stage == DictationStage.Writing) { told = made.Message; desk.Down.Clear(); } };
        await Hold(made);
        Assert.Equal(("2 minutes are over. Let go of F9. Writing…", "Send me the notes. ", ""), (told, desk.Typed, made.Message));
    }

    [Fact]
    public async Task A_microphone_that_goes_away_is_told()
    {
        const string missing = "The microphone wasn’t on the whole time, so some words may be missing.";
        look = n => { if (n == 200) desk.Down.Clear(); };
        var made = await Hold();
        Assert.Equal(("Send me the notes. ", "The words were typed. " + missing), (desk.Typed, made.Message));
        recogniser.Says = _ => { desk.Place = new(1, 3); return Task.FromResult("Send me the notes."); };
        Assert.Equal($"You went to another place, so OmniGraft stopped typing. {missing} These are the words:", (await Hold()).Message);
        microphone.Sound = [];
        Assert.Equal("The microphone stopped before it heard anything. Check that it is connected, then try again.", (await Hold()).Message);
        // Everything is there.
        (microphone.Sound, desk.Typed) = (FakeMicrophone.Loud(5.5), "");
        recogniser.Says = _ => Task.FromResult("Send me the notes.");
        Assert.Equal(("", "Send me the notes. "), ((await Hold()).Message, desk.Typed));
    }

    [Fact]
    public async Task Pressing_the_key_again_too_early_is_answered()
    {
        var made = Make();
        var told = new List<string>();
        made.Told += () => told.Add(made.Message);
        recogniser.Says = _ => { desk.Press(); return Task.FromResult("Send me the notes."); };
        await Hold(made);
        Assert.Equal(["Still writing the last words. Let go of F9, and hold it again when they are there."], told);
        Assert.Equal(("Send me the notes. ", 1, DictationStage.Idle), (desk.Typed, microphone.Opened, made.Stage));
    }

    [Fact]
    public void What_downloads_left_behind_is_removed_at_the_start()
    {
        string Left(string name) { var file = Path.Combine(folder, name); File.WriteAllText(file, "half"); return file; }
        var (old, used) = (Left("ggml-small-q5_1.bin.part"), Left("ggml-test.bin.part"));
        using (File.Open(used, FileMode.Open, FileAccess.Write, FileShare.None)) Make();
        Assert.Equal((false, true, true), (File.Exists(old), File.Exists(used), File.Exists(Path.Combine(folder, SpeechModel.All[0].File))));
        new SpeechModels(Path.Combine(folder, "none")).RemoveParts();
    }

    [Fact]
    public async Task The_clipboard_is_used_only_when_that_was_chosen()
    {
        settings.AlsoCopy = true;
        await Hold();
        Assert.Equal(("Send me the notes. ", "Send me the notes."), (desk.Typed, desk.Clipboard));
        desk.ClipboardBusy = true;
        Assert.Equal("The words were typed. They aren’t on the clipboard, because another program is using it.", (await Hold()).Message);
    }

    [Fact]
    public async Task Turning_it_off_or_quitting_stops_what_runs()
    {
        var made = Make();
        look = n => { if (n == 2) made.On = false; };
        await Hold(made);
        Assert.Equal((null, "", DictationStage.Idle), (desk.Key, desk.Typed, made.Stage));
        made.On = true;
        look = n => { if (n == 2) made.Dispose(); };
        await Hold(made);
        Assert.Equal((true, "", 0), (desk.Disposed, desk.Typed, recogniser.Reads));
    }

    [Theory]
    [InlineData(" One.\r\nTwo\tthree\u2028four\u0007 ", "One. Two three four")]
    [InlineData("[Music] Hello (laughs) you ♪ la la ♪", "Hello you")]
    [InlineData("[BLANK_AUDIO", "")]
    [InlineData("Hello there. [BLANK_AUDIO", "Hello there.")]
    [InlineData("Meet me on Friday (the 14th) at noon", "Meet me on Friday (the 14th) at noon")]
    [InlineData("Call the function print (and then save the file. Send it to Anna.", "Call the function print (and then save the file. Send it to Anna.")]
    [InlineData("(and then save the file.", "(and then save the file.")]
    [InlineData("Open the list [then choose the first one.", "Open the list [then choose the first one.")]
    [InlineData("会议在周五（十四号）", "会议在周五（十四号）")]
    [InlineData("Hello (water running) you（笑）", "Hello you")]
    [InlineData("(someone is hammering) [Music]", "")]
    [InlineData(" . ", "")]
    [InlineData("مرحبا", "مرحبا")]
    public void Only_words_on_one_line_are_left(string said, string typed) => Assert.Equal(typed, SpeechText.Clean(said));

    [Fact]
    public void A_sign_of_two_units_stays_whole()
    {
        Assert.Equal("ab", SpeechText.Piece("ab😀c", 0, 3));
        Assert.Equal("😀c", SpeechText.Piece("ab😀c", 2, 3));
        Assert.Equal("😀", SpeechText.Piece("😀", 0, 1) + SpeechText.Piece("😀", 1, 1));
        var inputs = DictationDesk.Inputs("😀");
        Assert.Equal([(0xD83D, 4u), (0xD83D, 6u), (0xDE00, 4u), (0xDE00, 6u)], inputs.Select(i => ((int)i.Scan, i.Flags)));
        Assert.All(inputs, i => Assert.Equal((1u, 0), (i.Kind, (int)i.Key)));
        Assert.Equal(40, Marshal.SizeOf<DictationDesk.Input>());
    }

    [Theory]
    [InlineData(6, 3, 0)]
    [InlineData(4, 2, 0)]
    [InlineData(3, 2, 1)]
    [InlineData(0, 0, 0)]
    public void A_sign_that_only_went_down_comes_up_again(int taken, int typed, int more)
    {
        var sent = new List<DictationDesk.Input[]>();
        Assert.Equal(typed, DictationDesk.Send("abc", inputs => { sent.Add(inputs); return sent.Count == 1 ? taken : 1; }));
        Assert.Equal(6, sent[0].Length);
        Assert.Equal(more, sent.Count - 1);
        // The b that is still down.
        if (more > 0) Assert.Equal(('b', 6u), ((char)Assert.Single(sent[1]).Scan, sent[1][0].Flags));
    }

    [Fact]
    public void A_click_is_not_speech()
    {
        var click = FakeMicrophone.Loud(0.09);
        var quiet = new float[16_000];
        // The key is pressed, and let go at the end.
        Assert.True(SpeechText.IsSilent([.. new float[700], .. click, .. quiet]));
        Assert.True(SpeechText.IsSilent([.. quiet, .. click]));
        Assert.True(SpeechText.IsSilent([.. click, .. quiet, .. click]));
        // A short word is longer than that.
        Assert.False(SpeechText.IsSilent([.. quiet, .. FakeMicrophone.Loud(0.25), .. quiet]));
    }

    [Fact]
    public async Task A_model_that_cannot_be_loaded_is_told_and_tried_again()
    {
        if (!Recogniser.IsSupported) return;
        var file = Path.Combine(folder, "damaged.bin");
        File.WriteAllBytes(file, new byte[100_000]);
        var real = new Recogniser();
        for (var i = 0; i < 2; i++)
            Assert.StartsWith("The speech model couldn’t be loaded.", (await Assert.ThrowsAsync<GraftException>(() => real.ReadAsync(file, FakeMicrophone.Loud(1), "en", false, default))).Message);
        await real.UnloadAsync();
    }

    [Fact]
    public void Soft_speech_is_not_silence()
    {
        float[] Noise(double decibels) => Enumerable.Range(0, 16_000).Select(i => (float)(Math.Pow(10, decibels / 20) * (i % 2 == 0 ? 1 : -1))).ToArray();
        Assert.True(SpeechText.IsSilent([]) && SpeechText.IsSilent(new float[16_000]) && SpeechText.IsSilent(Noise(-60)));
        Assert.False(SpeechText.IsSilent(Noise(-50)));
        // A short word in a long silence.
        Assert.False(SpeechText.IsSilent([.. new float[160_000], .. Noise(-40)[..3200], .. new float[16_000]]));
    }

    [Fact]
    public void Long_speech_is_cut_where_it_is_quiet()
    {
        Assert.Equal([(0, 28 * 16_000)], SpeechText.Parts(new float[28 * 16_000]));
        var sound = FakeMicrophone.Loud(60);
        Array.Clear(sound, 20 * 16_000, 8_000);
        Array.Clear(sound, 40 * 16_000, 8_000);
        var parts = SpeechText.Parts(sound).ToList();
        Assert.Equal(3, parts.Count);
        Assert.InRange(parts[1].Start, 20 * 16_000, 20.5 * 16_000);
        Assert.InRange(parts[2].Start, 40 * 16_000, 40.5 * 16_000);
        Assert.Equal(sound.Length, parts[2].Start + parts[2].Length);
        // Without a quiet moment nothing is lost either.
        Assert.Equal(120 * 16_000, SpeechText.Parts(FakeMicrophone.Loud(120)).Sum(p => p.Length));
    }

    /// Only asks Windows about this process.
    [Fact]
    public void Its_own_rights_and_cores_can_be_read()
    {
        Assert.NotNull(DictationDesk.Level((uint)Environment.ProcessId));
        Assert.InRange(Recogniser.Cores(), 1, Environment.ProcessorCount);
    }

    [Fact]
    public void Saved_choices_that_mean_nothing_are_replaced()
    {
        var read = DictationSettings.Checked(new() { Key = "F12", Model = "huge", Language = "xx" });
        Assert.Equal(("F9", "base-q5_1", false, false), (read.Key, read.Model, read.On, read.AlsoCopy));
        Assert.Contains(DictationSettings.Languages, l => l.Key == read.Language);
        // Keyboards don't tell how long it is held.
        Assert.Equal("F9", DictationSettings.Checked(new() { Key = "Pause" }).Key);
        Assert.Contains(DictationSettings.Languages, l => l.Key == DictationSettings.Checked(null).Language);
    }

    // The microphone.

    private sealed class FakeWave : IWaveCalls
    {
        public short[] Heard = [16384, -32768, 0];
        public int OpenError, StartError, StillInUse;
        public List<string> Calls = [];
        public nint Sound;
        public int Open(out nint device) { device = 7; Calls.Add("open"); return OpenError; }
        public int Prepare(nint device, nint header) => 0;
        public int Add(nint device, nint header)
        {
            var it = Marshal.PtrToStructure<WaveHeader>(header);
            Sound = it.Data;
            Marshal.Copy(Heard, 0, it.Data, Heard.Length);
            Marshal.StructureToPtr(it with { Recorded = Heard.Length * 2 }, header, false);
            return 0;
        }
        public int Start(nint device) { Calls.Add("start"); return StartError; }
        public int Reset(nint device) { Calls.Add("reset"); return 0; }
        public int Unprepare(nint device, nint header) { Calls.Add("unprepare"); return StillInUse; }
        public int Close(nint device) { Calls.Add("close"); return 0; }
    }

    [Fact]
    public void The_microphone_is_open_only_between_start_and_stop()
    {
        var wave = new FakeWave();
        var recording = new Microphone(wave).Start(TimeSpan.FromSeconds(1));
        Assert.Equal(["open", "start"], wave.Calls);
        Assert.Equal([0.5f, -1f, 0f], recording.Stop());
        Assert.Equal(["open", "start", "reset", "unprepare", "close"], wave.Calls);
        Assert.Empty(recording.Stop());
        Assert.Equal(48, Marshal.SizeOf<WaveHeader>());
        // Windows still has the buffer, which stays for that reason.
        var used = new FakeWave { StillInUse = 33 };
        Assert.Equal([0.5f, -1f, 0f], new Microphone(used).Start(TimeSpan.FromSeconds(1)).Stop());
        // But without the sound.
        var stays = new byte[6];
        Marshal.Copy(used.Sound, stays, 0, 6);
        Assert.Equal(new byte[6], stays);
    }

    [Theory]
    [InlineData(2, "No microphone was found.")]
    [InlineData(4, "Another program is using the microphone.")]
    [InlineData(1, "Windows didn’t let OmniGraft use the microphone (error 1).")]
    public void A_microphone_that_cannot_be_used_says_why(int error, string says)
    {
        Assert.StartsWith(says, Assert.Throws<GraftException>(() => new Microphone(new FakeWave { OpenError = error }).Start(TimeSpan.FromSeconds(1))).Message);
        var wave = new FakeWave { StartError = error };
        Assert.StartsWith(says, Assert.Throws<GraftException>(() => new Microphone(wave).Start(TimeSpan.FromSeconds(1))).Message);
        Assert.Equal("close", wave.Calls[^1]);
    }

    // The download.

    private sealed class Web(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<string> Asked = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) { Asked.Add($"{request.RequestUri}"); return Task.FromResult(answer(request)); }
    }

    private static readonly byte[] content = [.. Enumerable.Range(0, 300_000).Select(i => (byte)i)];
    private static readonly SpeechModel small = new("test", content.Length, Convert.ToHexString(SHA256.HashData(content)));

    private async Task<(string Problem, int Percent)> Download(HttpMessageHandler web, CancellationToken cancel = default, TimeSpan? silence = null, bool room = true)
    {
        var seen = new Seen();
        try { await new SpeechModels(folder, web) { HasRoom = (_, _) => room, Silence = silence ?? TimeSpan.FromSeconds(30) }.DownloadAsync(small, seen, cancel); return ("", seen.Percent); }
        catch (GraftException e) { return (e.Message, seen.Percent); }
        finally { Assert.Empty(Directory.GetFiles(folder, "*.part")); }
    }
    private sealed class Seen : IProgress<int> { public int Percent; public void Report(int value) => Percent = value; }

    private static HttpResponseMessage Ok(byte[] bytes) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };

    [Fact]
    public void Writing_the_file_to_the_disk_does_not_hold_up_the_window()
    {
        // Everything else of this download is ready at once, so it stays on this thread, as it would on that of the window.
        var (here, there) = (0, 0);
        var web = new Web(_ => { here = Environment.CurrentManagedThreadId; return Ok(content); });
        var models = new SpeechModels(folder, web) { HasRoom = (_, _) => true, ToDisk = file => { there = Environment.CurrentManagedThreadId; file.Flush(true); } };
        TokensWindowTests.OnWindowThread(async () => { await models.DownloadAsync(small, new Seen(), default); Assert.Equal(here, Environment.CurrentManagedThreadId); });
        Assert.True(there != 0 && there != here);
        Assert.True(File.Exists(Path.Combine(folder, small.File)));
    }

    [Fact]
    public async Task Only_the_expected_file_is_kept()
    {
        var file = Path.Combine(folder, small.File);
        byte[] other = [.. content[..^1], 0xEE];
        const string wrong = "This wasn’t the file that OmniGraft expects, so it was deleted. Try again later.", lost = "The download stopped. Check your connection, then try again.";
        Assert.Equal(wrong, (await Download(new Web(_ => Ok(other)))).Problem);
        Assert.Equal(wrong, (await Download(new Web(_ => Ok([.. content, 1])))).Problem);
        Assert.Equal(lost, (await Download(new Web(_ => Ok(content[..1000])))).Problem);
        Assert.Equal("huggingface.co answered with error 503. Try again later.", (await Download(new Web(_ => new(HttpStatusCode.ServiceUnavailable)))).Problem);
        Assert.Equal(lost, (await Download(new Web(_ => throw new HttpRequestException("no such host")))).Problem);
        Assert.Equal(lost, (await Download(new Web(_ => new(HttpStatusCode.OK) { Content = new StreamContent(new Stuck()) }), silence: TimeSpan.FromMilliseconds(50))).Problem);
        Assert.StartsWith("There isn’t enough room on the disk.", (await Download(new Web(_ => throw new InvalidOperationException()), room: false)).Problem);
        Assert.False(File.Exists(file));
        using var cancelled = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Download(new Web(_ => { cancelled.Cancel(); return Ok(content); }), cancelled.Token));
        Assert.False(File.Exists(file));
        var web = new Web(_ => Ok(content));
        Assert.Equal(("", 100), await Download(web));
        Assert.Equal(content, File.ReadAllBytes(file));
        Assert.Equal("https://huggingface.co/ggerganov/whisper.cpp/resolve/5359861c739e955e79d9a303bcbc70fb988958b1/ggml-test.bin", Assert.Single(web.Asked));
    }

    /// Never answers, but can be cancelled.
    private sealed class Stuck : MemoryStream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel = default) { await Task.Delay(Timeout.Infinite, cancel); return 0; }
        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancel) { await Task.Delay(Timeout.Infinite, cancel); return 0; }
    }

    [Fact]
    public async Task Nothing_is_typed_while_a_button_has_the_keyboard()
    {
        var made = Make();
        desk.Down.Add(F9);
        desk.Button = true;
        await made.HoldAsync();
        Assert.Equal(("The cursor isn’t in a box for text. Click into one first.", "", 0, false), (made.Message, desk.Typed, recogniser.Reads, microphone.Open));
        // One that got it while the person spoke: the words are kept.
        desk.Button = false;
        recogniser.Says = _ => { desk.Button = true; return Task.FromResult("Send me the notes."); };
        desk.Down.Clear();
        await made.HoldAsync();
        Assert.Equal(("", "Send me the notes."), (desk.Typed, made.Words));
        Assert.StartsWith("The cursor isn’t in a box for text.", made.Message);
    }

    [Fact]
    public async Task A_metered_connection_is_asked_about_and_nothing_is_fetched_before_the_click()
    {
        settings.Model = "small-q5_1";
        var web = new Web(_ => new(HttpStatusCode.NotFound));
        var made = Make(models: new(folder, web) { Metered = () => true, HasRoom = (_, _) => true });
        Assert.Equal(("Not on this PC", "Download gets 190 MB from huggingface.co."), (made.ModelTitle, made.ModelState));
        await made.ChangeModelAsync();
        Assert.Equal(("Your connection is metered, so 190 MB may cost money.", "Download anyway", 0), (made.ModelState, made.ModelButton, web.Asked.Count));
        await made.ChangeModelAsync();
        Assert.Equal(("huggingface.co answered with error 404. Try again later.", "Download", 1), (made.ModelState, made.ModelButton, web.Asked.Count));
        // The other model is there, and can be removed.
        made.ModelId = "base-q5_1";
        Assert.Equal(("On this PC", "It takes 60 MB.", "Remove", (int?)F9), (made.ModelTitle, made.ModelState, made.ModelButton, desk.Key));
        File.WriteAllText(Path.Combine(folder, "ggml-base-q5_1.bin.part"), "half");
        await made.ChangeModelAsync();
        Assert.Equal(("It was removed from this PC.", "Download", null), (made.ModelState, made.ModelButton, desk.Key));
        Assert.Empty(Directory.GetFiles(folder));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_download_can_be_cancelled(bool byGoingOffline)
    {
        settings.Model = "small-q5_1";
        var made = Make(models: new(folder, new Web(_ => new(HttpStatusCode.OK) { Content = new StreamContent(new Stuck()) })) { Metered = () => false, HasRoom = (_, _) => true });
        var download = made.ChangeModelAsync();
        Assert.Equal(("Cancel", false, "Downloading", "Not ready yet. The speech model is being downloaded."), (made.ModelButton, made.CanChooseModel, made.ModelTitle, made.State));
        if (byGoingOffline) made.StopDownload(); else await made.ChangeModelAsync();
        await download;
        Assert.Equal(("The download was cancelled.", "Download", true), (made.ModelState, made.ModelButton, made.CanChooseModel));
    }
}
