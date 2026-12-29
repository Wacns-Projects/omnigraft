using System.Runtime.InteropServices;
using OmniGraft.Core;

namespace OmniGraft.App;

internal enum DictationStage { Idle, Starting, Listening, Writing, Told }

/// <summary>Types what the person says while they hold a key. Used from the UI thread only. The sound is never written to a file, and the words only
/// while the person keeps past dictations. Neither gets into a log, and no message of an error has them in it.</summary>
internal sealed partial class Dictation(DictationSettings settings, Action save) : Observable, IDisposable
{
    public static string WrongProcessor => Phrase.Of("This PC’s processor isn’t supported. Recognising speech needs one with AVX2.");
    internal static readonly TimeSpan Longest = TimeSpan.FromMinutes(2), Shortest = TimeSpan.FromSeconds(0.3), Look = TimeSpan.FromMilliseconds(30),
        StaysLoaded = TimeSpan.FromMinutes(5), StaysTold = TimeSpan.FromSeconds(8), KeysMayStay = TimeSpan.FromSeconds(10), MayBeMissing = TimeSpan.FromSeconds(1);
    /// Few enough that little lands in the wrong place when the person changes windows meanwhile.
    internal const int PieceLength = 40;
    /// Shift, Ctrl, Alt and both Windows keys. What is typed while one is held can be a command.
    private static readonly int[] modifiers = [0x10, 0x11, 0x12, 0x5B, 0x5C];

    /// Replaced by tests.
    internal Func<TimeSpan, CancellationToken, Task> Wait { get; init; } = Task.Delay;
    internal Func<TimeSpan> Clock { get; init; } = () => TimeSpan.FromMilliseconds(Environment.TickCount64);
    /// How long the speech model waits in memory for the next use.
    internal Func<TimeSpan> Stays { get; set; } = () => StaysLoaded;
    internal Func<bool> IsSupported { get; set; } = () => Recogniser.IsSupported;
    /// After this the words are shown, and not typed: by then the person may be somewhere else, which not every program tells. Nothing is given up,
    /// because a slow or busy PC needs longer. On a busy one, a short sentence once took 35 seconds, and half a minute of speech 72.
    internal Func<TimeSpan, TimeSpan> Patience { get; init; } = spoken => TimeSpan.FromSeconds(30) + 2 * spoken;

    /// How long opening or closing the microphone may take, and how long closing it is waited for after Escape.
    internal TimeSpan MicrophoneMayTake { get; init; } = TimeSpan.FromSeconds(10);
    internal TimeSpan CancelMayTake { get; init; } = TimeSpan.FromSeconds(2);

    private IDictationDesk? desk;
    private IMicrophone? microphone;
    private IRecogniser? recogniser;
    private SpeechModels? models;
    private CancellationTokenSource? current, downloading;
    private CancellationTokenSource idle = new(), hiding = new();
    private string modelNote = "";
    private bool keyWorks, askedMetered, areCopied, isLate, disposed;
    /// Words of the time before that are nowhere else yet.
    private string left = "";
    private int percent;
    /// Done when what earlier downloads left is gone.
    internal Task Tidied { get; private set; } = Task.CompletedTask;

    /// Without this, as in the demo, nothing is listened to, typed or downloaded.
    public void Start(IDictationDesk desk, IMicrophone microphone, IRecogniser recogniser, SpeechModels models)
    {
        (this.desk, this.microphone, this.recogniser, this.models) = (desk, microphone, recogniser, models);
        desk.KeyPressed += async () => await HoldAsync();
        desk.EscapePressed += Cancel;
        Tidied = Task.Run(models.RemoveParts);
        Renew();
    }

    // What Settings shows.

    public bool CanTurnOn => IsSupported();
    public bool On { get => settings.On && CanTurnOn; set { settings.On = value; Chosen(); } }
    public IReadOnlyList<KeyValuePair<string, string>> Keys => [.. DictationSettings.Keys.Select(k => new KeyValuePair<string, string>(k.Name, KeyCombination.InWords(k.Name)))];
    public string KeyShown => KeyCombination.InWords(settings.Key);
    /// A list without the saved choice hands back null.
    public string? Key { get => settings.Key; set { if (value is null) return; settings.Key = value; Chosen(); } }
    public IReadOnlyList<KeyValuePair<string, string>> Languages => DictationSettings.Languages;
    public string? Language { get => settings.Language; set { if (value is null) return; settings.Language = value; Chosen(); } }
    public IReadOnlyList<SpeechModel> Models => SpeechModel.All;
    public string? ModelId { get => settings.Model; set { if (value is null) return; settings.Model = value; (modelNote, askedMetered) = ("", false); Chosen(); } }
    public bool AlsoCopy { get => settings.AlsoCopy; set { settings.AlsoCopy = value; Chosen(); } }
    public bool ToEnglish { get => settings.ToEnglish && CanTranslate; set { settings.ToEnglish = value; Chosen(); } }
    /// The one of the words that are typed, which can be another than the one that is spoken.
    private string TypedLanguage => ToEnglish ? "en" : settings.Language;
    /// English stays as it is.
    public bool CanTranslate => settings.Language != "en";
    public bool HandsFree { get => settings.HandsFree; set { settings.HandsFree = value; Chosen(); } }
    /// Set by the second press.
    private bool isEnded;

    private SpeechModel Model => SpeechModel.All.First(m => m.Id == settings.Model);
    private bool HasModel => models?.IsThere(Model) == true;
    public bool IsDownloading => downloading is not null;
    public bool CanChooseModel => !IsDownloading;
    public string ModelButton => IsDownloading ? Phrase.Of("Cancel") : HasModel ? Phrase.Of("Remove") : askedMetered ? Phrase.Of("Download anyway") : Phrase.Of("Download", "a button");
    public string ModelButtonSpoken => IsDownloading ? Phrase.Of("Cancel the download") : HasModel ? Phrase.Of("Remove the speech model from this PC") : askedMetered ? Phrase.Of($"Download anyway the speech model, {Model.Size}") : Phrase.Of($"Download the speech model, {Model.Size}");
    public int Percent => percent;
    /// Whether it is here, in the words that stand beside the button.
    public string ModelTitle => IsDownloading ? Phrase.Of("Downloading", "a state") : HasModel ? Phrase.Of("On this PC") : Phrase.Of("Not on this PC");
    public string ModelState => IsDownloading ? Phrase.Of($"{percent}% of {Model.Size} from huggingface.co") : modelNote.Length > 0 ? modelNote
        : HasModel ? Phrase.Of($"It takes {Model.Size}.") : WhyOffline() is { Length: > 0 } why ? Phrase.Of("It can’t be downloaded now.") + " " + why : Phrase.Of($"Download gets {Model.Size} from huggingface.co.");
    public bool ModelSaysAgain => IsDownloading || modelNote.Length == 0;
    /// The key was given to it, so everything is there.
    public bool Works => keyWorks;
    private bool IsReady => CanTurnOn && settings.On && !IsDownloading && desk is not null && HasModel && !IsKeyUsed && keyWorks;
    /// Beside the switch: whether it works now, and if not, why.
    public string State => !CanTurnOn ? WrongProcessor : !settings.On ? "" : IsDownloading ? Phrase.Of("Not ready yet. The speech model is being downloaded.")
        : desk is null ? Phrase.Of("Dictation doesn’t work in the demo.")
        : !HasModel ? Phrase.Of("Not ready yet. Download the speech model first.")
        : IsKeyUsed ? $"{Phrase.Of("Not ready yet.")} {KeyProblem}"
        : !keyWorks ? Phrase.Of($"{KeyShown} is already in use by another program. Choose another key.")
        : settings.HandsFree ? Phrase.Of($"Ready. Press {KeyShown}, speak, then press it again.") : Phrase.Of($"Ready. Hold {KeyShown}, speak, then let go.");
    /// A check mark when it is ready, and a sign for a notice when something is missing.
    public string StateSign => IsReady ? "\uE73E" : "\uE946";

    /// Says what in OmniGraft's windows has a key, or null, and takes it from there.
    public Func<string, string?> UsedFor { get; set; } = _ => null;
    public Action<string> GiveUp { get; set; } = _ => { };
    /// What becomes of it then.
    public Func<string, string> AfterGivingUp { get; set; } = _ => "";
    /// The keys of the windows were changed.
    public void LookAtKeys() { if (!IsKeyUsed) return; if (UsedFor(settings.Key) is null) Renew(); else Changed(nameof(KeyWays)); }
    /// Why dictation doesn't have its key, beside the choice, or "". It never takes one by itself that the person gave to something else.
    public string KeyProblem { get; private set; } = "";
    public bool IsKeyUsed => KeyProblem.Length > 0;
    public string KeyWays => isTakenTwice ? $"{KeyProblem} {Phrase.Of("Choose another key above.")}" : $"{KeyProblem} {Phrase.Of($"Choose another key above, or use {KeyShown} for dictation.")} {AfterGivingUp(settings.Key)}";
    public string TakeKeyText => Phrase.Of($"Use {KeyShown} for dictation");
    /// Windows is asked first, so that the action keeps its key when dictation can't have it either. False then.
    public bool TakeKey()
    {
        if (desk?.TakeKey(Number) != true)
        {
            KeyProblem = $"{UsedFor(settings.Key)} {Phrase.Of($"Another program uses {KeyShown} too, so dictation can’t have it.")}";
            isTakenTwice = true;
            Changed("");
            return false;
        }
        GiveUp(settings.Key);
        Renew();
        return true;
    }
    private bool isTakenTwice;
    /// The key that was asked for last.
    private string? held;
    private int Number => DictationSettings.Keys.First(k => k.Name == settings.Key).Key;

    private void Chosen()
    {
        save();
        Renew();
    }

    /// Takes the key when everything is there for it. Another program may have given it back meanwhile.
    public void Renew()
    {
        // In the demo there is nothing to take it with.
        if (desk is null) { Changed(""); return; }
        // What it works with stays its own. Or the key that was just chosen would count as that already.
        var isIts = keyWorks && held == settings.Key;
        (keyWorks, isTakenTwice) = (false, false);
        var wanted = On && HasModel && !disposed;
        KeyProblem = wanted && !isIts && UsedFor(settings.Key) is { } used ? used : "";
        var on = wanted && !IsKeyUsed;
        keyWorks = desk?.TakeKey(on ? Number : null) == true && on;
        held = settings.Key;
        if (!on)
        {
            Cancel();
            _ = recogniser?.UnloadAsync();
        }
        Changed("");
    }

    /// The button beside the model: downloads it, stops that, or removes the model.
    public async Task ChangeModelAsync()
    {
        if (downloading is not null) { downloading.Cancel(); return; }
        if (!HasModel && WhyOffline() is { Length: > 0 } why) { modelNote = Phrase.Of("It can’t be downloaded now.") + " " + why; Changed(""); return; }
        if (models is null) { modelNote = Phrase.Of("Nothing is downloaded in the demo."); Changed(""); return; }
        var model = Model;
        if (HasModel)
        {
            Cancel();
            if (recogniser is not null) await recogniser.UnloadAsync();
            try { models.Remove(model); modelNote = Phrase.Of("It was removed from this PC."); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { modelNote = Problem.Describe(e, Phrase.Of("It couldn’t be removed.")); }
            Renew();
            return;
        }
        if (!askedMetered && models.Metered())
        {
            (askedMetered, modelNote) = (true, Phrase.Of($"Your connection is metered, so {model.Size} may cost money."));
            Changed("");
            return;
        }
        using var stop = downloading = new();
        (percent, modelNote, askedMetered) = (0, "", false);
        Changed("");
        try
        {
            await models.DownloadAsync(model, new Progress<int>(p => { if (p == percent) return; percent = p; Changed(nameof(ModelState)); Changed(nameof(Percent)); }), stop.Token);
        }
        catch (OperationCanceledException) { modelNote = Phrase.Of("The download was cancelled."); }
        catch (Exception e) when (e is not OutOfMemoryException) { modelNote = Problem.Describe(e, Phrase.Of("The download didn’t work.")); }
        downloading = null;
        Renew();
    }

    /// Why nothing may be downloaded, or "".
    public Func<string> WhyOffline { get; set; } = () => "";
    public void StopDownload() => downloading?.Cancel();
    /// That may have changed.
    public void LookAgain() { if (!IsDownloading) modelNote = ""; Changed(""); }

    /// Whether the icon by the clock is there, whose menu has the words too.
    public Func<bool> HasIcon { get; set; } = () => true;

    // What the bar shows.

    public DictationStage Stage { get; private set; }
    /// While it listens.
    public string LetGo => settings.HandsFree ? Phrase.Of($"Press {KeyShown} again when you have finished") : Phrase.Of($"Let go of {KeyShown} when you have finished");
    /// Above the words, if there are any left.
    public string Message { get; private set; } = "";
    /// What couldn't be typed.
    public string Words { get; private set; } = "";
    public bool CanCancel => Stage is DictationStage.Starting or DictationStage.Listening or DictationStage.Writing;
    /// Escape belongs to the other programs again when it takes long.
    public string CancelText => isLate ? Phrase.Of("Cancel") : Phrase.Of("Cancel (Esc)");
    public bool HasWords => Words.Length > 0;
    /// All of it for a screen reader, with a way to copy that needs no mouse.
    public string Spoken => $"{Message} {Words}" + (HasWords && !areCopied ? " " + Phrase.Of(HasIcon() ? "To copy them, open the menu of OmniGraft’s icon by the clock." : "To copy them, open OmniGraft and choose Copy dictated words in its settings, under Dictation.") : "");
    /// What came of copying them, for the line in the settings.
    public string CopyState { get; private set; } = "";
    /// Raised when there is something to read out. Not while it listens, or the microphone would hear it.
    public event Action? Told;

    private static string Joined(params string[] sentences) => string.Join(" ", sentences.Where(s => s.Length > 0));

    private void Show(DictationStage stage, string message = "", string words = "", bool copied = false)
    {
        hiding.Cancel();
        if (left.Length > 0 && (stage is DictationStage.Told or DictationStage.Idle))
        {
            message = words.Length > 0 ? message : Joined(message, Phrase.Of("These words from before aren’t copied yet:"));
            (stage, words, copied, left) = (DictationStage.Told, $"{left} {words}".TrimEnd(), false, "");
        }
        (Stage, Message, Words, areCopied, CopyState) = (stage, message, words, copied, "");
        Changed("");
        if (stage != DictationStage.Told) return;
        Told?.Invoke();
        // Words that aren't anywhere else stay until the person closes them.
        if (words.Length == 0 || copied) _ = HideAsync((hiding = new()).Token);
    }

    private async Task HideAsync(CancellationToken stop)
    {
        try { await Wait(StaysTold, stop); }
        catch (OperationCanceledException) { return; }
        if (!stop.IsCancellationRequested) Close();
    }

    public void Cancel() => current?.Cancel();
    public void Close() { if (Stage == DictationStage.Told) Show(DictationStage.Idle); }

    public void CopyWords()
    {
        if (!HasWords) return;
        var words = Words;
        var copied = TryCopy(words);
        Show(DictationStage.Told, copied ? Phrase.Of("The words are on the clipboard.") : Phrase.Of("Another program is using the clipboard. Try again."), words, copied);
        CopyState = Message;
        Changed(nameof(CopyState));
    }

    private bool TryCopy(string words)
    {
        try { desk!.Copy(words); return true; }
        catch (ExternalException) { return false; }
    }

    /// Told of the key at each press. True when it is being chosen for something else at that moment, so that nobody dictates.
    public Func<string, bool> IsForAnother { get; set; } = _ => false;

    /// From the press of the key until the words are typed.
    internal async Task HoldAsync()
    {
        if (disposed || !keyWorks || desk is null) return;
        if (current is null && IsForAnother(settings.Key)) return;
        if (current is not null)
        {
            if (Stage != DictationStage.Writing) { isEnded = true; return; }
            Show(DictationStage.Writing, isLate ? Late : settings.HandsFree ? Phrase.Of("Still writing the last words. Press the key again when they are there.") : Phrase.Of($"Still writing the last words. Let go of {KeyShown}, and hold it again when they are there."));
            Told?.Invoke();
            return;
        }
        using var cancel = current = new();
        idle.Cancel();
        left = HasWords && !areCopied ? Words : "";
        try { await HoldAsync(desk, cancel.Token); }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        // What the error says could come from anywhere, so only our own words are shown.
        catch (Exception e) when (e is not OutOfMemoryException) { Show(DictationStage.Told, e is GraftException ? e.Message : Phrase.Of("Something went wrong, so nothing was typed. Try again.")); }
        finally
        {
            current = null;
            isLate = false;
            desk.TakeEscape(false);
            if (Stage != DictationStage.Told) Show(DictationStage.Idle);
            if (!disposed) _ = UnloadLaterAsync((idle = new()).Token);
        }
    }

    private async Task UnloadLaterAsync(CancellationToken stop)
    {
        try { await Wait(Stays(), stop); }
        catch (OperationCanceledException) { return; }
        if (!stop.IsCancellationRequested) await recogniser!.UnloadAsync();
    }

    private static string AsAdministrator => Phrase.Of("This program has more rights than OmniGraft, for example because it runs as administrator. Windows doesn’t let OmniGraft type into it.");
    private static string InPassword => Phrase.Of("This is a box for a password, so nothing is typed into it.");
    private static string NoText => Phrase.Of("The cursor isn’t in a box for text. Click into one first.");
    private static string NoAnswer => Phrase.Of("This program didn’t say in time whether this is a box for a password, so OmniGraft stopped typing.");
    private static string Late => Phrase.Of("This takes longer than usual. The PC may be busy. You can go on with something else: the words will be shown here, and not typed.");
    private static string TookLong => Phrase.Of("This took so long that you may have gone to another place, so nothing was typed.");
    /// Also true for a headset that takes a while to start.
    private static string Missing => Phrase.Of("The microphone wasn’t on the whole time, so some words may be missing.");

    private async Task HoldAsync(IDictationDesk desk, CancellationToken cancel)
    {
        var place = desk.Front();
        if (place.Window == 0) throw new GraftException(Phrase.Of("There is no window to type into."));
        if (!desk.MayTypeInto(place.Window)) throw new GraftException(AsAdministrator);
        desk.TakeEscape(true);
        Show(DictationStage.Starting);
        var model = models!.PathOf(Model);
        recogniser!.Warm(model);
        // Beside the rest, or the first words would be missed while the other program thinks about it.
        var asked = desk.BoxAsync();
        var (samples, held, isFull) = await ListenAsync(desk, asked, cancel);
        try
        {
            cancel.ThrowIfCancellationRequested();
            var spoken = TimeSpan.FromSeconds((double)samples.Length / SpeechText.Rate);
            var isMissing = held - spoken > MayBeMissing;
            if (spoken < Shortest && isMissing) throw new GraftException(Phrase.Of("The microphone stopped before it heard anything. Check that it is connected, then try again."));
            if (spoken < Shortest) throw new GraftException(settings.HandsFree ? Phrase.Of($"Press {KeyShown}, speak, and press it again when you have finished.") : Phrase.Of($"Hold {KeyShown} while you speak, and let go when you have finished."));
            if (SpeechText.IsSilent(samples)) throw new GraftException(Phrase.Of("Nothing was heard. Check in Windows’ settings that the right microphone is chosen, that it isn’t muted, and that desktop apps may use it."));
            Show(DictationStage.Writing, isFull ? settings.HandsFree ? Phrase.Of("2 minutes are over. Writing…") : Phrase.Of($"2 minutes are over. Let go of {KeyShown}. Writing…") : Phrase.Of("Writing…"));
            var text = Worded(SpeechText.Clean(await ReadAsync(desk, model, samples, spoken, cancel)));
            if (text.Length == 0) throw new GraftException(Phrase.Of("No words were recognised."));
            await WriteAsync(desk, place, await asked, text, spoken, isMissing, cancel);
        }
        finally { Array.Clear(samples); }
    }

    /// Why nothing may be typed into this one, or null.
    private static string? Refusal(TypingBox box) => box.IsPassword ? InPassword : box.TakesNoText ? NoText : null;

    /// Hands back the sound, how long the key was held, and whether that was as long as it can be.
    private async Task<(float[] Samples, TimeSpan Held, bool IsFull)> ListenAsync(IDictationDesk desk, Task<TypingBox?> asked, CancellationToken cancel)
    {
        var (key, handsFree) = (Number, settings.HandsFree);
        isEnded = false;
        var recording = await OpenAsync(cancel);
        float[]? samples = null;
        var held = TimeSpan.Zero;
        var began = Clock();
        try
        {
            Show(DictationStage.Listening);
            while ((handsFree ? !isEnded : desk.IsDown(key)) && !cancel.IsCancellationRequested && (held = Clock() - began) < Longest)
            {
                if (asked is { IsCompletedSuccessfully: true, Result: { } box } && Refusal(box) is not null) break;
                await Wait(Look, CancellationToken.None);
            }
        }
        finally { samples = await CloseAsync(recording, cancel); }
        var isFull = held >= Longest;
        if (cancel.IsCancellationRequested || await asked is not { } at || Refusal(at) is not { } refusal) return (samples, isFull ? Longest : held, isFull);
        Array.Clear(samples);
        throw new GraftException(refusal);
    }

    /// Opening it can take a moment, or hang with a headset that is going away. One that opens after nobody waits any more is closed at once.
    private async Task<IRecording> OpenAsync(CancellationToken cancel)
    {
        var opening = Task.Run(() => microphone!.Start(Longest), CancellationToken.None);
        try { return await opening.WaitAsync(MicrophoneMayTake, cancel); }
        catch (Exception e) when (!opening.IsFaulted && e is (OperationCanceledException or TimeoutException))
        {
            _ = opening.ContinueWith(o => Array.Clear(o.Result.Stop()), CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
            if (e is OperationCanceledException) throw;
            throw new GraftException(Phrase.Of("The microphone didn’t start in time. Check that it is connected, then try again."));
        }
    }

    /// Goes on closing it, also when nobody waits for that any more.
    private async Task<float[]> CloseAsync(IRecording recording, CancellationToken cancel)
    {
        var closing = Task.Run(recording.Stop, CancellationToken.None);
        try { return await (cancel.IsCancellationRequested ? closing.WaitAsync(CancelMayTake) : closing.WaitAsync(MicrophoneMayTake, cancel)); }
        catch (Exception e) when (!closing.IsFaulted && e is (OperationCanceledException or TimeoutException))
        {
            _ = closing.ContinueWith(c => Array.Clear(c.Result), CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
            cancel.ThrowIfCancellationRequested();
            throw new GraftException(Phrase.Of("The microphone didn’t stop in time, so what you said was lost. Check that it is connected, then try again."));
        }
    }

    private async Task<string> ReadAsync(IDictationDesk desk, string model, float[] samples, TimeSpan spoken, CancellationToken cancel)
    {
        using var read = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var reading = recogniser!.ReadAsync(model, samples, settings.Language, ToEnglish, cancel);
        try
        {
            if (!reading.IsCompleted && await Task.WhenAny(reading, Wait(Patience(spoken), read.Token)) != reading && !cancel.IsCancellationRequested)
            {
                isLate = true;
                desk.TakeEscape(false);
                Show(DictationStage.Writing, Late);
                Told?.Invoke();
            }
            // It may need a moment to stop, which nobody has to wait for.
            return await reading.WaitAsync(cancel);
        }
        finally { read.Cancel(); }
    }

    private async Task WriteAsync(IDictationDesk desk, TypingPlace place, TypingBox? box, string text, TimeSpan spoken, bool isMissing, CancellationToken cancel)
    {
        var whole = text + SpeechText.After(TypedLanguage);
        var (done, problem) = isLate ? (0, Joined(TookLong, Model == SpeechModel.All[0] ? "" : Phrase.Of("The fast speech model in Settings needs less time."))) : await TypeAsync(desk, place, box, whole, cancel);
        var copied = settings.AlsoCopy ? TryCopy(text) : (bool?)null;
        var missing = isMissing ? Missing : "";
        // Before it is over, so that nothing closes OmniGraft meanwhile.
        if (MayBeKept(box, done, problem)) await KeepAsync(text, spoken);
        if (problem.Length > 0)
        {
            var some = Phrase.Of(done > 0 ? "These words are missing there:" : "These are the words:");
            Show(DictationStage.Told, Joined(problem, missing, some), whole[done..].Trim());
        }
        else if (copied == false || isMissing) Show(DictationStage.Told, Joined(Phrase.Of("The words were typed."), copied == false ? Phrase.Of("They aren’t on the clipboard, because another program is using it.") : "", missing));
    }

    /// Hands back how much was typed, and why no more.
    private async Task<(int Done, string Problem)> TypeAsync(IDictationDesk desk, TypingPlace place, TypingBox? box, string text, CancellationToken cancel)
    {
        var moved = Phrase.Of("You went to another place, so OmniGraft stopped typing.");
        if (desk.Front() != place) return (0, moved);
        var key = DictationSettings.Keys.First(k => k.Name == settings.Key).Key;
        var done = 0;
        var looked = false;
        while (done < text.Length)
        {
            for (var since = Clock(); desk.IsDown(key) || modifiers.Any(desk.IsDown); await Wait(Look, cancel))
            {
                if (Clock() - since >= KeysMayStay) return (done, Phrase.Of("A key was still held down, so OmniGraft stopped typing."));
                looked = false;
            }
            cancel.ThrowIfCancellationRequested();
            if (desk.Front() != place) return (done, moved);
            if (!desk.MayTypeInto(place.Window)) return (done, AsAdministrator);
            if (!looked)
            {
                // There was time to go to another box of the same window.
                if (await desk.BoxAsync() is not { } now) return (done, NoAnswer);
                if (Refusal(now) is { } refusal) return (done, refusal);
                if (box?.WasLeftFor(now) == true) return (done, moved);
                // The first answer may have told nothing yet.
                if (box is not { IsWhole: false, Id.Length: > 0 }) box = now;
                // The answer took time too, so the keys and the window are looked at again. Nothing is waited for between that and the typing.
                looked = true;
                continue;
            }
            var piece = SpeechText.Piece(text, done, PieceLength);
            var sent = desk.Send(piece);
            done += sent;
            if (sent < piece.Length) return (done, Phrase.Of("Windows didn’t let OmniGraft type here."));
            await Wait(TimeSpan.FromMilliseconds(10), cancel);
            // Meanwhile a click can have gone to another box of the same window, also to one for a password.
            looked = false;
        }
        return (done, "");
    }

    /// For a picture: while the speech model is being downloaded.
    internal Dictation ExampleSetup()
    {
        (settings.On, downloading, percent) = (true, new(), 40);
        return this;
    }

    internal void ExampleKeyUsed() => (settings.On, KeyProblem) = (true, UsedFor(settings.Key) ?? "");

    /// For a picture: when it takes long.
    internal Dictation ExampleLate()
    {
        (Stage, Message, isLate) = (DictationStage.Writing, Late, true);
        return this;
    }

    /// For a picture: listening, or with words that couldn't be typed.
    internal Dictation Example(string words)
    {
        (Stage, Message, Words) = words.Length == 0 ? (DictationStage.Listening, "", "") : (DictationStage.Told, Joined(AsAdministrator, Phrase.Of("These are the words:")), words);
        Changed("");
        return this;
    }

    public void Dispose()
    {
        disposed = true;
        downloading?.Cancel();
        Cancel();
        idle.Cancel();
        hiding.Cancel();
        desk?.Dispose();
    }
}
