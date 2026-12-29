using OmniGraft.Core;

namespace OmniGraft.App;

/// What is done to the recognised words before they are typed. All of it on this PC.
internal sealed partial class Dictation
{
    private OwnWords? own;
    private OwnWords Own => own ??= new(settings.Names, settings.Shortcuts);

    public bool Tidies { get => settings.Tidy; set { settings.Tidy = value; Saved(); } }
    public string Names { get => settings.Names; set { settings.Names = DictationSettings.Cut(value.Trim()); own = null; Saved(); } }
    public string Shortcuts { get => settings.Shortcuts; set { settings.Shortcuts = DictationSettings.Cut(value.Trim()); own = null; Saved(); } }
    public string NamesProblem => Unused(Own.BadNames);
    public string ShortcutsProblem => Unused(Own.BadShortcuts);
    private static string Unused(IReadOnlyList<int> lines) => lines.Count == 0 ? "" : string.Join(Phrase.Comma, lines) is var numbers
        ? Phrase.Count(lines.Count, $"Line {numbers} isn’t used. It needs words on both sides of the = sign.", $"{Numbers.Count(lines.Count):count} lines aren’t used: {numbers}. Each needs words on both sides of the = sign.") : "";

    /// The lists can have names and addresses of people in them.
    public bool HidesWords => HiddenNames.Hides;
    public bool ShowsWords => !HidesWords;
    public void NamesChanged() { tried = ""; Changed(""); }

    private string tried = "";
    /// To see what the choices do without speaking.
    public string Tried { get => tried; set { tried = value; Changed(nameof(Tried)); Changed(nameof(TriedAs)); } }
    public string TriedAs => SpeechText.Clean(tried) is not { Length: > 0 } text ? "" : Worded(text) is { Length: > 0 } worded ? Phrase.Of($"Typed as: {worded}") : Phrase.Of("Nothing is typed for this.");

    /// Tidied first, so that what the person wrote themselves is typed as they wrote it.
    private string Worded(string text) => text.Length == 0 ? "" : Own.In(settings.Tidy ? SpeechTidy.Tidy(text, TypedLanguage) : text);

    /// For what has nothing to do with the key, which another program may take just now.
    private void Saved()
    {
        save();
        Changed("");
    }

    /// For a picture: with lists of its own.
    internal Dictation ExampleWords()
    {
        (settings.Tidy, settings.Names, settings.Shortcuts) = (true, "OmniGraft\r\ncloud code = Claude Code", "my address = 12 Example Street, Springfield\r\nmy greeting = Kind regards, Jane");
        own = null;
        Tried = "Um, i opened omni graft at my address.";
        Changed("");
        return this;
    }
}
