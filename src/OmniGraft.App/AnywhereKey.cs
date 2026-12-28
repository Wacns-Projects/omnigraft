using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A key combination that does something from any program, and what there is to say about it.</summary>
internal abstract class AnywhereKey(Func<string> read, Action<string> write, Action save) : Observable
{
    /// As in "Ctrl+Shift+U is your shortcut key for usage."
    public abstract string Name { get; }
    protected abstract string Off { get; }
    protected abstract string On { get; }
    private string Saved { get => read(); set => write(value); }
    /// Says what in OmniGraft has a combination already, or null. Windows would only say that another program has it.
    public Func<KeyCombination, string?> IsUsed { get; set; } = _ => null;
    /// Asks Windows for a combination in place of the last one, or gives it back for null. Says what is wrong, or null.
    /// When something is, the last one stays.
    private Func<KeyCombination?, string?> take = _ => null;
    private bool works;
    /// Reads State out. Set while the box for the combination has the keyboard.
    public Action? Choosing { get; set; }

    public string Text => IsOn ? KeyCombination.InWords(Saved) : Phrase.Of("None");
    public bool Is(KeyCombination key) => Saved == key.ToString();
    public bool IsOn => Saved.Length > 0;
    /// Windows has it, and no other program does.
    public bool Works => IsOn && works;
    public string State { get => field ?? (IsOn ? On : Off); private set { (field, SaysAgain) = (value, true); Changed(""); } }
    /// Unless it says why a combination wasn't taken.
    public bool SaysAgain { get; private set; } = true;
    private void Refuse(string why) { State = why; SaysAgain = false; Changed(""); }

    public void Start(Func<KeyCombination?, string?> from)
    {
        take = from;
        TryAgain();
    }

    /// The other program may have given it back meanwhile.
    public void TryAgain()
    {
        if (works || KeyCombination.Parse(Saved) is not { } key) return;
        var problem = take(key);
        works = problem is null;
        var state = works ? On : Phrase.Of($"{key.Shown} doesn’t work now. {problem} OmniGraft keeps trying.");
        if (state != State) State = state;
    }

    public void Choose(KeyCombination key)
    {
        if (works && key.ToString() == Saved) { State = On; return; }
        if ((key.Problem ?? IsUsed(key) ?? take(key)) is { } problem)
        {
            Refuse(problem + (key.Problem is null ? " " + Phrase.Of("Press another combination.") : "") + (works ? " " + Phrase.Of($"{Text} still works.") : ""));
            return;
        }
        (Saved, works) = (key.ToString(), true);
        save();
        State = On;
    }

    /// One of our own combinations for every program was pressed, which the box doesn't see. False when none is being chosen here.
    public bool Take(KeyCombination key)
    {
        if (Choosing is not { } tell) return false;
        Choose(key);
        tell();
        return true;
    }

    /// Windows gives the key for dictation to nobody else, so the box doesn't see it. False when no combination is being chosen.
    public bool IsDictationKey(string name)
    {
        if (Choosing is not { } tell) return false;
        Refuse(Phrase.Of($"{KeyCombination.InWords(name)} is your key for dictation. Hold two of Ctrl, Alt and Shift with a key.") + (works ? " " + Phrase.Of($"{Text} still works.") : ""));
        tell();
        return true;
    }

    public void TurnOff()
    {
        take(null);
        (Saved, works) = ("", false);
        save();
        State = Off;
    }
}

/// <summary>The one that shows OmniGraft's window, and hides it when it is in front.</summary>
internal sealed class OpenKey(Settings settings, Action save) : AnywhereKey(() => settings.OpenKey, key => settings.OpenKey = key, save)
{
    public override string Name => Phrase.Of("your shortcut key to show OmniGraft");
    protected override string Off => Phrase.Of("Off. Click the box and press a key with two of Ctrl, Alt and Shift. From any program, it then shows this window, and hides it when it is in front.");
    protected override string On => Phrase.Of($"{Text} shows this window from any program, and hides it when it is in front. A program that uses it only in its own window doesn’t get it any more.");
}
