using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace OmniGraft.App;

/// <summary>Tidies recognised words on this PC, by plain rules: sounds that aren't words, spaces and the first capital. Never guesses what was meant.</summary>
internal static class SpeechTidy
{
    /// Only sounds that are no words of the language. “Um” is one in German, and “er” in Dutch.
    private static readonly Dictionary<string, string> Fillers = new()
    {
        ["en"] = "u+m+|u+h+m*|e+r+m+|h+m+", ["de"] = "ä+h+m*|ö+h+m*|e+h+m+|h+m+", ["fr"] = "e+u+h+|h+e+u+|h+m+", ["nl"] = "u+h+m*|e+h+m*|h+m+", ["es"] = "e+h+m+|h+m+", ["it"] = "e+h+m+|h+m+",
    };
    private static readonly Dictionary<string, Regex> made = [];

    /// “Hm?” is a question, “uh-huh” an answer, and “5 um” a measure.
    private static Regex? FillersOf(string language)
    {
        if (!Fillers.TryGetValue(language, out var sounds)) return null;
        lock (made)
        {
            if (made.TryGetValue(language, out var ready)) return ready;
            var one = $@"(?<![\p{{L}}\p{{N}}\p{{M}}'’@/._-])(?<!\p{{N}}\s)(?:{sounds})(?![\p{{L}}\p{{N}}\p{{M}}'’@/_-]|\.[\p{{L}}\p{{N}}])(?!\s*\?)";
            return made[language] = new($@"\s*(?<before>,?)\s*(?<sounds>{one}(?:\s*,?\s*{one})*)\s*(?<after>\.{{2,}}|…|,)?\s*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }
    }

    /// <param name="language">Of the words, such as "en".</param>
    public static string Tidy(string text, string language)
    {
        text = Regex.Replace(WithoutFillers(text, language), @"\s+", " ").Trim();
        // The French put a space before the others, and .NET has nothing before its point.
        text = Regex.Replace(text, language == "fr" ? @"\s+([,.])(?=\s|$)" : @"\s+([,.;:!?])(?=\s|$)", "$1");
        if (language == "en") text = Regex.Replace(text, @"(?<=^|\s)i(?=['’\s]|$)", "I");
        text = Capital(text, language);
        return text.Any(char.IsLetterOrDigit) ? text : "";
    }

    private static string WithoutFillers(string text, string language)
    {
        if (FillersOf(language) is not { } fillers) return text;
        var (tidy, at, toCapital) = (new StringBuilder(text.Length), 0, false);
        foreach (Match match in fillers.Matches(text))
        {
            var sounds = match.Groups["sounds"].Value;
            // UM and UH are names of something.
            if (Regex.Split(sounds, @"[\s,]+").Any(s => s.Length > 1 && s.All(char.IsUpper))) continue;
            // The spaces before it can be gone already with the full stop of the last one.
            Add(text[at..Math.Max(at, match.Index)]);
            at = Math.Max(at, match.Index + match.Length);
            var isStart = tidy.Length == 0 || tidy[^1] is '.' or '!' or '?';
            if (isStart)
            {
                // “Um. Right.”
                while (at < text.Length && (text[at] is '.' or '!' || char.IsWhiteSpace(text[at]))) at++;
                if (tidy.Length > 0) tidy.Append(' ');
                toCapital = char.IsUpper(sounds[0]);
            }
            else if (at < text.Length && text[at] is not ('.' or '!' or '?')) tidy.Append(match.Groups["before"].Length > 0 || match.Groups["after"].Value == "," ? ", " : " ");
        }
        Add(text[at..]);
        return tidy.ToString();

        void Add(string part)
        {
            tidy.Append(toCapital ? Capital(part, language) : part);
            if (part.Length > 0) toCapital = false;
        }
    }

    /// Not of a word such as iPhone or example.com.
    private static string Capital(string text, string language)
    {
        var word = text.Split(' ', 2)[0];
        return word.Length == 0 || !char.IsLower(word[0]) || word.Any(char.IsUpper) || word.TrimEnd('.').AsSpan().IndexOfAny('.', '@', '/') >= 0 ? text : char.ToUpper(text[0], CultureInfo.GetCultureInfo(language)) + text[1..];
    }
}

/// <summary>The person's own words: how names are written, and what is typed in place of something that is said. Both are lists of lines. A line is a name, or what is heard, an equals sign and what is typed for it.</summary>
internal sealed class OwnWords
{
    public const int Longest = 10_000;
    private sealed record Entry(string Pattern, string Written, bool IsShortcut, int Length);
    private readonly List<Entry> entries = [];
    private readonly Regex? all;

    /// The numbers of the lines that can't be used.
    public IReadOnlyList<int> BadNames { get; }
    public IReadOnlyList<int> BadShortcuts { get; }

    public OwnWords(string names, string shortcuts)
    {
        // The same words can be in both, and then the shortcut counts.
        BadShortcuts = Read(shortcuts, true);
        BadNames = Read(names, false);
        if (entries.Count == 0) return;
        // The longest first, or a part of it would be taken for all of it. The order of equals stays.
        entries = [.. entries.OrderByDescending(e => e.Length)];
        all = new(string.Join('|', entries.Select((e, i) => $"(?<e{i}>{e.Pattern})")), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private List<int> Read(string lines, bool areShortcuts)
    {
        var bad = new List<int>();
        foreach (var (line, i) in lines.ReplaceLineEndings("\n").Split('\n').Select((l, i) => (OneLine(l), i)))
        {
            if (line.Length == 0) continue;
            var at = line.IndexOf('=');
            var (heard, written) = at < 0 ? (line, line) : (line[..at].Trim(), line[(at + 1)..].Trim());
            if (written.Length == 0 || !heard.Any(char.IsLetterOrDigit) || areShortcuts && at < 0) { bad.Add(i + 1); continue; }
            entries.Add(new(PatternOf(heard, isName: at < 0), written, areShortcuts, heard.Length));
        }
        return bad;
    }

    /// A line break that is typed would send a message or run a command.
    private static string OneLine(string line) => new string([.. line.Select(c => char.IsWhiteSpace(c) ? ' ' : c).Where(c => !char.IsControl(c))]).Trim();

    /// A name with capitals inside, such as OmniGraft, is also found when it was written as two words.
    private static string PatternOf(string heard, bool isName)
    {
        var words = heard.Split([' ', '-'], StringSplitOptions.RemoveEmptyEntries).Select(w => isName ? Parted(w) : Plain(w));
        return Edge(heard[0], "(?<!") + string.Join(@"[\s-]+", words) + Edge(heard[^1], "(?!");

        // Words of these scripts stand side by side without anything between them.
        static string Edge(char sign, string look) => char.IsLetterOrDigit(sign) && !Core.PastDictation.IsWithoutSpaces(new(sign)) ? look + @"[\p{L}\p{N}\p{M}])" : "";
        static string Plain(string word) => string.Concat(word.Select(c => c is '\'' or '’' ? "['’]" : Regex.Escape($"{c}")));
        static string Parted(string word)
        {
            var parts = Regex.Split(word, @"(?<=\p{Ll})(?=\p{Lu})");
            // Or iPhone would be found in “should I phone her”.
            return parts.All(p => p.Length > 1) ? string.Join(@"[\s-]*", parts.Select(Plain)) : Plain(word);
        }
    }

    /// What was put in place of something isn't looked at again.
    public string In(string text)
    {
        if (all is null) return text;
        // Alone, a shortcut is typed as it is: nobody wants a full stop behind an address.
        var alone = text.Trim().TrimEnd('.', ',', '!', '?', '…', '。', '！', '？', ' ');
        if (all.Match(alone) is { Success: true, Index: 0 } whole && whole.Length == alone.Length && alone.Length > 0 && Of(whole) is { IsShortcut: true } its) return its.Written;
        return all.Replace(text, m => Of(m).Written);
    }

    private Entry Of(Match match)
    {
        for (var i = 0; ; i++) if (match.Groups[$"e{i}"].Success) return entries[i];
    }
}
