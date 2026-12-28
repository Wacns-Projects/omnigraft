using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Two languages that nobody speaks, for tests and pictures only. The long one makes every text longer and puts accents on it, so that a text that isn't translated, or has no room, can be seen.
/// The one from right to left has the letters of Hebrew in place of the English ones, so that every page can be looked at before anybody translates it.</summary>
internal static class MadeUpLanguages
{
    private const string Plain = "aeiouyAEIOUY", Accented = "áéíóúýÁÉÍÓÚÝ", Hebrew = "אבגדהוזחטיכלמנסעפצקרשתאבגדהו";

    public static PhraseBook Long { get; } = PhraseBook.Made("en", false, text => text.Any(char.IsLetter) ? $"[{Changed(text, c => Plain.IndexOf(c) is >= 0 and var at ? Accented[at] : c)}{Longer(text.Length)}]" : text);
    public static PhraseBook Right { get; } = PhraseBook.Made("he", true, text => Changed(text.Replace("_", ""), c => char.ToLowerInvariant(c) is >= 'a' and <= 'z' and var its ? Hebrew[its - 'a'] : c));

    /// Two fifths more, in words that can go to the next line.
    private static string Longer(int length) => string.Concat(Enumerable.Repeat(" ·óóó·", (length * 2 + 24) / 30 + 1));

    /// All but what stands in braces.
    private static string Changed(string text, Func<char, char> change)
    {
        var (made, depth) = (text.ToCharArray(), 0);
        for (var i = 0; i < made.Length; i++)
        {
            if (made[i] == '{') depth++;
            else if (made[i] == '}') depth--;
            else if (depth == 0) made[i] = change(made[i]);
        }
        return new(made);
    }
}
