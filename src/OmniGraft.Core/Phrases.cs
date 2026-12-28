using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>Every text for people goes through here. The English text itself is the key, so code stays readable and a text that no language file knows is shown in English.
/// Phrase.Of("Text"), Phrase.Of($"Move {name} up") for a whole sentence with parts, and Phrase.Count(n, $"1 setting", $"{n:count} settings") for a number of things.
/// A sentence is never put together from pieces, as other languages have another order of words. A part must not be a constant text, as C# then makes one plain text of the sentence.</summary>
public static class Phrase
{
    /// The language that was chosen. Null is English, which costs nothing. It is set once, before the first window.
    public static PhraseBook? Book { get => book is null || isEnglish.Value ? null : book; set => book = value; }
    private static PhraseBook? book;
    private static readonly AsyncLocal<bool> isEnglish = new();

    /// What is made here has the English texts, whatever the language is. For a file that stays English although its words are those of the window.
    public static T InEnglish<T>(Func<T> make)
    {
        if (Book is null) return make();
        isEnglish.Value = true;
        try { return make(); }
        finally { isEnglish.Value = false; }
    }
    public static bool IsInEnglish => isEnglish.Value;

    /// <param name="about">Tells two meanings of one English text apart, such as "a state" for “Open”. The file then has “Open [a state]”.</param>
    public static string Of(string text, string about = "") => Book is { } book ? book.Find(about.Length > 0 ? $"{text} [{about}]" : text, null, "", []) ?? text : text;
    public static string Of(PhraseText text, string about = "")
    {
        var english = text.English();
        return text.Find(null, about) ?? english;
    }

    /// For a number with a sign, a code or a price that stands alone: “72%” keeps its order in a window from right to left. A part of a sentence has this already.
    public static string Apart(string part) => Book is { } book ? book.Apart(part) : part;

    /// The file has the second text, with a form for each kind of number that its language knows. The number stands in it as {n:count}, so that the file knows which part it is: “{count} settings”.
    /// Two numbers of things in one sentence are a sentence with two of these in it, each with its own about.
    public static string Count(long count, PhraseText one, PhraseText many, string about = "")
    {
        var (single, several) = (one.English(), many.English());
        return many.Find(count, about) ?? (count == 1 ? single : several);
    }

    /// Without the hidden marks that keep parts in order on screen. For whatever leaves the window as text: the clipboard, a file, a command.
    public static string Bare(string text) => Book is null ? text : text.Replace("\u200E", "").Replace("\u200F", "");

    /// Between the parts of a list, or of what a screen reader says one after the other.
    public static string Comma => Of(", ");
}

/// <summary>A sentence with parts. The compiler fills it, as it does any text that begins with $.</summary>
[InterpolatedStringHandler]
public ref struct PhraseText
{
    private DefaultInterpolatedStringHandler english;
    private readonly StringBuilder? key;
    private readonly List<string>? parts;
    private string counted = "";

    public PhraseText(int literalLength, int formattedCount)
    {
        english = new(literalLength, formattedCount);
        if (Phrase.Book is not null) (key, parts) = (new(literalLength), new(formattedCount));
    }

    public void AppendLiteral(string text)
    {
        english.AppendLiteral(text);
        key?.Append(text);
    }
    public void AppendFormatted<T>(T part) { english.AppendFormatted(part); if (key is not null) Keep($"{part}"); }
    public void AppendFormatted<T>(T part, string? format)
    {
        if (format == "count")
        {
            english.AppendFormatted(part);
            key?.Append(PhraseBook.Counted);
            counted = $"{part}";
            return;
        }
        english.AppendFormatted(part, format);
        if (key is not null) Keep(part is IFormattable its ? its.ToString(format, CultureInfo.CurrentCulture) : $"{part}");
    }
    private readonly void Keep(string part)
    {
        key!.Append('{').Append(parts!.Count).Append('}');
        parts.Add(part);
    }

    /// To be called once, whether it is used or not, as it gives back what the text borrowed.
    internal string English() => english.ToStringAndClear();
    internal readonly string? Find(long? count, string about) => key is null ? null : Phrase.Book?.Find(about.Length > 0 ? $"{key} [{about}]" : $"{key}", count, counted, parts!);
}

/// <summary>One language: a file of texts and nothing else. It can’t run anything, and what is wrong in it is left out, so that English stands there.</summary>
public sealed partial class PhraseBook
{
    private readonly Dictionary<string, string?[]> texts = [];
    private PluralRule? plurals;
    private Func<string, string>? change;
    /// The part that is the number of things.
    internal const string Counted = "{count}";

    /// As the language calls itself.
    public string Name { get; private init; } = "";
    /// Such as "ar" or "pt-BR".
    public string Code { get; private init; } = "";
    public bool IsRightToLeft { get; private init; }
    public IReadOnlyCollection<string> Texts => texts.Keys;
    /// How much of the file is translated, from 0 to 1. Texts that nobody has translated yet stand in it too, without a word.
    public double Share { get; private set; }
    /// How many forms a text for a number of things has, and which of them a number takes. None without the line Plural-Forms.
    public int Forms => plurals?.Count ?? 0;
    public int FormOf(long count) => plurals?.Of(count) ?? 0;
    /// Whether a text has this form itself.
    public bool Has(string text, int form) => texts.TryGetValue(text, out var forms) && form < forms.Length && forms[form] is not null;
    /// What was left out of the file, and why.
    public IReadOnlyList<string> Problems { get; private set; } = [];

    /// For tests and pictures: a language that changes every text by a rule.
    public static PhraseBook Made(string code, bool isRightToLeft, Func<string, string> change) => new() { Name = code, Code = code, IsRightToLeft = isRightToLeft, change = change };

    /// <param name="code">The language, where the name of the file says it. Else the file's own line Language does.</param>
    public static PhraseBook Read(string po, string? code = null)
    {
        var entries = LanguageFile.Read(po);
        var lines = (entries.FirstOrDefault(e => e is { Id: "", Context: null })?.Said.GetValueOrDefault(0) ?? "").Split('\n');
        string? Line(string name) => lines.FirstOrDefault(l => l.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase))?[(name.Length + 1)..].Trim() is { Length: > 0 } its ? its : null;
        code ??= Line("Language")?.Replace('_', '-') ?? throw new GraftException("It is no language file of OmniGraft. It needs a line Language, as every .po file has.");
        CultureInfo? its = null;
        try { its = CultureInfo.GetCultureInfo(code, predefinedOnly: true); }
        // Its name is the short one then.
        catch (CultureNotFoundException) { }
        var book = new PhraseBook { Name = its?.NativeName ?? code, Code = code, IsRightToLeft = its?.TextInfo.IsRightToLeft ?? false, plurals = Line("Plural-Forms") is { } rule ? new(rule) : null };
        var (problems, all) = (new List<string>(), 0);
        foreach (var entry in entries.Where(e => e.Id.Length > 0))
        {
            all++;
            var name = (entry.Plural ?? entry.Id) + (entry.Context is { Length: > 0 } about ? $" [{about}]" : "");
            // English is shown until somebody has translated it, or looked at the guess.
            if (entry.IsUnsure || entry.Said.Values.All(t => t.Length == 0)) continue;
            if (book.Wrong(name, entry) is { } why) { problems.Add($"{name}: {why}"); continue; }
            if (!book.texts.TryAdd(Plain(name), [.. Enumerable.Range(0, entry.Said.Keys.Max() + 1).Select(f => entry.Said.GetValueOrDefault(f) is { Length: > 0 } text ? text : null)])) problems.Add($"{name}: it is there twice");
        }
        (book.Problems, book.Share) = (problems, all == 0 ? 0 : (double)book.texts.Count / all);
        return book;
    }

    private string? Wrong(string name, LanguageFile.Entry entry)
    {
        if (entry.Plural is not null)
        {
            if (plurals is null) return "it has forms for numbers, and the file has no line Plural-Forms";
            if (entry.Said.Keys.Any(f => f >= plurals.Count)) return "it has more forms than the line Plural-Forms says";
            if (entry.Said.GetValueOrDefault(plurals.Count - 1) is not { Length: > 0 }) return $"the last form, msgstr[{plurals.Count - 1}], is missing";
            // In some languages it is only for none or for one, so it can’t stand for another.
            if (plurals.IsOfOneNumber(plurals.Count - 1) && Enumerable.Range(0, plurals.Count).Where(f => entry.Said.GetValueOrDefault(f) is not { Length: > 0 }).ToList() is [var open, ..]) return $"msgstr[{open}] is missing";
        }
        var parts = Holes(entry.Plural ?? entry.Id);
        foreach (var (form, text) in entry.Said.Where(t => t.Value.Length > 0))
        {
            if (text.Trim().Length == 0 && name.Trim().Length > 0) return "it is empty";
            var own = Holes(text);
            if (own.Except(parts).Any()) return "it has a part in braces that the English text doesn’t have";
            // “One setting” can be said without the number, but only where nobody says it of 21 settings too. A name is always needed.
            var missing = parts.Except(own).ToList();
            if (missing.Count > 0 && !(missing is [Counted] && entry.Plural is not null && plurals!.IsOfOneNumber(form))) return $"{missing[0]} is missing{(entry.Said.Count > 1 ? $" in msgstr[{form}]" : "")}";
        }
        return null;
    }

    private static HashSet<string> Holes(string text)
    {
        var found = new HashSet<string>();
        // Between other braces stands a piece of the sentence, as in “between the first { and the last }”.
        for (var at = text.IndexOf('{'); at >= 0 && text.IndexOf('}', at) is > 0 and var end; at = text.IndexOf('{', at + 1))
            if (end > at + 1 && text[(at + 1)..end].All(char.IsLetterOrDigit)) found.Add(text[at..(end + 1)]);
        return found;
    }

    /// The letters that go with Alt are others in each language, so they don’t count. In a sentence only the first letter can be one, and any other _ stands for itself, as in HTTP_PROXY.
    public static string Plain(string text) => text.EndsWith('.') ? text.TrimStart('_') : text.Replace("_", "");

    internal string? Find(string key, long? count, string counted, IReadOnlyList<string> parts)
    {
        string? said;
        if (change is not null) said = change(key);
        else
        {
            if (!texts.TryGetValue(Plain(key), out var forms)) return null;
            // The last form stands for one that is missing.
            var form = count is { } n ? FormOf(n) : 0;
            said = (form < forms.Length ? forms[form] : null) ?? forms[^1]!;
        }
        // A name for a screen reader has no letter for Alt, also where the button has the same text.
        if (!key.Contains('_')) said = said.Replace("_", "");
        return parts.Count == 0 && count is null ? said : Fill(said, counted, parts);
    }

    /// Not string.Format, which fails on a brace too many and lets a file choose a form.
    private string Fill(string text, string counted, IReadOnlyList<string> parts)
    {
        var made = new StringBuilder(text.Length + 32);
        for (var i = 0; i < text.Length; i++)
        {
            if (string.CompareOrdinal(text, i, Counted, 0, Counted.Length) == 0)
            {
                made.Append(Apart(counted));
                i += Counted.Length - 1;
            }
            else if (text[i] == '{' && text.IndexOf('}', i) is > 0 and var end && int.TryParse(text.AsSpan(i + 1, end - i - 1), NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number < parts.Count)
            {
                made.Append(Apart(parts[number]));
                i = end;
            }
            else made.Append(text[i]);
        }
        return made.ToString();
    }

    /// Keeps a part in its own order, and what stands beside it out of it: a path, “72%” or a name may not change how the rest of the sentence reads.
    /// WPF knows only the two marks for this, U+200E and U+200F. The signs that Unicode has for whole passages do nothing there, and would turn a sentence round where it is shown by Windows, so they are taken out of names.
    internal string Apart(string part)
    {
        part = Passages().Replace(part, "");
        if (part.Length == 0) return part;
        // A mark in it says nothing: it can be of another Phrase or of the name itself. One mark too many does no harm.
        var isRight = Right().IsMatch(part);
        if (!IsRightToLeft)
        {
            if (!isRight && !RightMark().IsMatch(part)) return part;
            // The folders of a path stay in their order, also those with an Arabic name.
            if (FirstLetter().Match(part) is { Success: true } first && !Right().IsMatch(first.Value)) part = Separator().Replace(part, $"$0{ToRight}");
            return $"{ToRight}{part}{ToRight}";
        }
        return isRight ? $"{ToLeft}{LeftWord().Replace(part, $"{ToRight}$0{ToRight}")}{ToLeft}" : $"{ToLeft}{ToRight}{part}{ToRight}{ToLeft}";
    }
    private const char ToRight = '\u200E', ToLeft = '\u200F';
    private const string RightLetters = @"\u0590-\u08FF\uFB1D-\uFDFF\uFE70-\uFEFE";
    [GeneratedRegex(@"[\u202A-\u202E\u2066-\u2069]")] private static partial Regex Passages();
    [GeneratedRegex($"[{RightLetters}]")] private static partial Regex Right();
    /// These turn what follows as an Arabic letter does.
    [GeneratedRegex(@"[\u200F\u061C]")] private static partial Regex RightMark();
    [GeneratedRegex(@"\p{L}")] private static partial Regex FirstLetter();
    [GeneratedRegex(@"[\\/]")] private static partial Regex Separator();
    /// A word or a figure among Arabic ones, with the signs that belong to it, but not with the full stop or the bracket behind it.
    [GeneratedRegex($@"[-+<>#@~$€£.\\/]*[\p{{L}}\p{{N}}-[{RightLetters}]](?:[^\s{RightLetters}]*[\p{{L}}\p{{N}}%€$£\\/-[{RightLetters}]])?")] private static partial Regex LeftWord();
}
