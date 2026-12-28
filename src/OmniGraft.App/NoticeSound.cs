using System.IO;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>The sound of notifications about limits, and a file of the person's own for it. Used from the UI thread only.</summary>
internal sealed class NoticeSound(Settings settings, Action<Action> choose) : Observable
{
    /// Set by the running app only, so that a picture or a test is never heard. Takes what Sounds.Play does.
    public Action<string> Play { get; set; } = _ => { };
    public Action Stop { get; set; } = () => { };

    /// A test puts a slow drive here.
    internal Func<string, (string Problem, TimeSpan Length)> LookAtFile { get; set; } = SoundFile.Look;

    private Func<string> problemNow = () => "";
    /// Goes up with every choice, so that what a slow look finds about an earlier one is left out.
    private int turn;
    /// The state answers something the person just did, and should be read out.
    public event Action? Answered;

    /// A list without the saved choice hands back null.
    public string? Choice
    {
        get => settings.LimitSound;
        set
        {
            if (value is null || value == settings.LimitSound) return;
            problemNow = () => "";
            turn++;
            choose(() => settings.LimitSound = value);
            _ = LookAsync(asked: true);
        }
    }
    public IReadOnlyList<Choice<string>> Choices =>
    [
        .. WindowsSounds.Choices(settings.LimitSound),
        .. settings.LimitSoundFile.Length > 0 ? [new Choice<string>(WindowsSounds.Own, NameOf(settings.LimitSoundFile))] : Array.Empty<Choice<string>>(),
    ];
    public bool IsOn => settings.LimitSound != Settings.Silent;
    /// As Sounds takes it.
    public string FullPath => settings.LimitSound == WindowsSounds.Own ? settings.LimitSoundFile : WindowsSounds.PathOf(settings.LimitSound);
    public void Try()
    {
        Play(settings.LimitSound == WindowsSounds.Own ? settings.LimitSoundFile : WindowsSounds.ToTry(settings.LimitSound));
        _ = LookAsync(asked: true);
    }
    public bool IsMuted { get => settings.MuteSounds; set { choose(() => settings.MuteSounds = value); if (value) Stop(); } }

    /// The choices can have come from elsewhere, or a text can be written in another way now.
    public void Again() => Changed("");

    /// What is to know about the file, beside the choice.
    public string State => problemNow();
    /// Unless it says why a file wasn't taken.
    public bool SaysAgain { get; private set; } = true;
    private void Say(Func<string> its, bool saysAgain = true) { (problemNow, SaysAgain) = (its, saysAgain); Changed(nameof(SaysAgain)); Changed(nameof(State)); }
    /// Its name can be that of an account.
    private static string NameOf(string path) => HiddenNames.Folder(Path.GetFileName(path));

    /// Takes a file only if it can be played. Otherwise the choice stays as it was, and the state says why.
    public async Task TakeAsync(string path)
    {
        var mine = ++turn;
        var (problem, length) = await Task.Run(() => LookAtFile(path));
        if (mine != turn) return;
        // A look at the old one that began in the meantime would replace what is said now.
        turn++;
        if (problem.Length > 0) { Say(() => Phrase.Of($"“{NameOf(path)}” wasn’t taken. {problem}"), saysAgain: false); return; }
        choose(() => (settings.LimitSoundFile, settings.LimitSound) = (path, WindowsSounds.Own));
        Say(() => Cut(length));
    }

    /// Whether the chosen file is still there and can be played.
    public async Task LookAsync(bool asked = false)
    {
        var mine = turn;
        if (settings.LimitSound != WindowsSounds.Own) { Say(() => ""); return; }
        var path = settings.LimitSoundFile;
        var (problem, length) = await Task.Run(() => LookAtFile(path));
        if (mine != turn) return;
        Say(() => problem.Length > 0 ? Phrase.Of($"“{NameOf(path)}” can’t be played. {problem} You hear Windows’ notification sound instead.") : Cut(length));
        if (asked && State.Length > 0) Answered?.Invoke();
    }

    private static string Cut(TimeSpan length) => length <= SoundFile.Longest ? "" : Phrase.Of($"It is long. Only its first {SoundFile.Longest.TotalSeconds:0} seconds are played.");
}
