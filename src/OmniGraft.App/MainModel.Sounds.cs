using System.IO;
using OmniGraft.Core;

namespace OmniGraft.App;

/// The sound of notifications about limits, and a file of the person's own for it.
internal sealed partial class MainModel
{
    /// Set by the running app only, so that a picture or a test is never heard. Takes what Sounds.Play does.
    public Action<string> PlaySound { get; set; } = _ => { };
    public Action StopSound { get; set; } = () => { };

    /// A test puts a slow drive here.
    internal Func<string, (string Problem, TimeSpan Length)> LookAtFile { get; set; } = SoundFile.Look;

    private Func<string> soundProblem = () => "";
    /// Goes up with every choice, so that what a slow look finds about an earlier one is left out.
    private int soundChoices;
    /// The state answers something the person just did, and should be read out.
    public event Action? SoundAnswered;

    /// A list without the saved choice hands back null.
    public string? LimitSound
    {
        get => Settings.LimitSound;
        set
        {
            if (value is null || value == Settings.LimitSound) return;
            soundProblem = () => "";
            soundChoices++;
            Choose(() => Settings.LimitSound = value);
            _ = LookAtSoundAsync(asked: true);
        }
    }
    public IReadOnlyList<Choice<string>> LimitSoundChoices =>
    [
        .. WindowsSounds.Choices(Settings.LimitSound),
        .. Settings.LimitSoundFile.Length > 0 ? [new Choice<string>(WindowsSounds.Own, SoundName(Settings.LimitSoundFile))] : Array.Empty<Choice<string>>(),
    ];
    public bool HasLimitSound => Settings.LimitSound != Settings.Silent;
    /// As Sounds takes it.
    public string LimitSoundPath => Settings.LimitSound == WindowsSounds.Own ? Settings.LimitSoundFile : WindowsSounds.PathOf(Settings.LimitSound);
    public void TryLimitSound()
    {
        PlaySound(Settings.LimitSound == WindowsSounds.Own ? Settings.LimitSoundFile : WindowsSounds.ToTry(Settings.LimitSound));
        _ = LookAtSoundAsync(asked: true);
    }
    public bool MuteSounds { get => Settings.MuteSounds; set { Choose(() => Settings.MuteSounds = value); if (value) StopSound(); } }

    /// What is to know about the file, beside the choice.
    public string LimitSoundState => soundProblem();
    /// Unless it says why a file wasn't taken.
    public bool LimitSoundSaysAgain { get; private set; } = true;
    private void SaySound(Func<string> its, bool saysAgain = true) { (soundProblem, LimitSoundSaysAgain) = (its, saysAgain); Changed(nameof(LimitSoundSaysAgain)); Changed(nameof(LimitSoundState)); }
    /// Its name can be that of an account.
    private static string SoundName(string path) => HiddenNames.Folder(Path.GetFileName(path));

    /// Takes a file only if it can be played. Otherwise the choice stays as it was, and the state says why.
    public async Task ChooseSoundFileAsync(string path)
    {
        var mine = ++soundChoices;
        var (problem, length) = await Task.Run(() => LookAtFile(path));
        if (mine != soundChoices) return;
        // A look at the old one that began in the meantime would replace what is said now.
        soundChoices++;
        if (problem.Length > 0) { SaySound(() => Phrase.Of($"“{SoundName(path)}” wasn’t taken. {problem}"), saysAgain: false); return; }
        Choose(() => (Settings.LimitSoundFile, Settings.LimitSound) = (path, WindowsSounds.Own));
        SaySound(() => Cut(length));
    }

    /// Whether the chosen file is still there and can be played.
    public async Task LookAtSoundAsync(bool asked = false)
    {
        var mine = soundChoices;
        if (Settings.LimitSound != WindowsSounds.Own) { SaySound(() => ""); return; }
        var path = Settings.LimitSoundFile;
        var (problem, length) = await Task.Run(() => LookAtFile(path));
        if (mine != soundChoices) return;
        SaySound(() => problem.Length > 0 ? Phrase.Of($"“{SoundName(path)}” can’t be played. {problem} You hear Windows’ notification sound instead.") : Cut(length));
        if (asked && LimitSoundState.Length > 0) SoundAnswered?.Invoke();
    }

    private static string Cut(TimeSpan length) => length <= SoundFile.Longest ? "" : Phrase.Of($"It is long. Only its first {SoundFile.Longest.TotalSeconds:0} seconds are played.");
}
