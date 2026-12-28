using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>Every text for people goes through here. The English text itself is the key, so code stays readable and a text that no language file knows is shown in English.
/// Phrase.Of("Text"), Phrase.Of($"Move {name} up") for a whole sentence with parts, and Phrase.Count(n, $"1 setting", $"{n:count} settings") for a number of things.
/// A sentence is never put together from pieces, as other languages have another order of words. A part must not be a constant text, as C# then makes one plain text of the sentence.</summary>
public static class Phrase
{
    /// The language that was chosen. Null is English, which costs nothing. It is set once, before the first window.
    public static PhraseBook? Book { get; set; }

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

/// <summary>The kinds of numbers that languages tell apart, by the names that Unicode has for them.</summary>
public enum Plural { Other, Zero, One, Two, Few, Many }

/// <summary>One language: a file of texts and nothing else. It can’t run anything, and what is wrong in it is left out, so that English stands there.</summary>
public sealed partial class PhraseBook
{
    private readonly Dictionary<string, Dictionary<Plural, string>> texts = [];
    private Func<string, string>? change;
    /// The part that is the number of things.
    internal const string Counted = "{count}";

    /// As the language calls itself.
    public string Name { get; private init; } = "";
    /// Such as "ar" or "pt-BR".
    public string Code { get; private init; } = "";
    public bool IsRightToLeft { get; private init; }
    /// Somebody who grew up with the language has read all of it.
    public bool IsReadByNative { get; private init; }
    public IReadOnlyCollection<string> Texts => texts.Keys;
    /// Those that came after the last look of such a person, by their English.
    public IReadOnlyCollection<string> Unread { get; private init; } = [];
    /// Whether a text has a form of its own for this kind of number.
    public bool Has(string text, Plural form) => texts.TryGetValue(text, out var forms) && forms.ContainsKey(form);
    /// What was left out of the file, and why.
    public IReadOnlyList<string> Problems { get; private set; } = [];

    /// For tests and pictures: a language that changes every text by a rule.
    public static PhraseBook Made(string code, bool isRightToLeft, Func<string, string> change) => new() { Name = code, Code = code, IsRightToLeft = isRightToLeft, change = change };

    public static PhraseBook Read(string json)
    {
        try
        {
            using var file = JsonDocument.Parse(json);
            var its = file.RootElement;
            string Text(string name) => its.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
            bool Is(string name) => its.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
            if (its.ValueKind != JsonValueKind.Object || Text("language").Length == 0 || Text("code").Length == 0 || !its.TryGetProperty("texts", out var all) || all.ValueKind != JsonValueKind.Object)
                throw new GraftException("It is no language file of OmniGraft. It needs language, code and texts.");
            var book = new PhraseBook { Name = Text("language"), Code = Text("code"), IsRightToLeft = Is("rightToLeft"), IsReadByNative = Is("readByNative"),
                Unread = its.TryGetProperty("unread", out var unread) && unread.ValueKind == JsonValueKind.Array ? [.. unread.EnumerateArray().Select(u => Plain(u.GetString() ?? ""))] : [] };
            var problems = new List<string>();
            foreach (var text in all.EnumerateObject())
            {
                if (Wrong(text, book.Code) is { } why) { problems.Add($"{text.Name}: {why}"); continue; }
                if (!book.texts.TryAdd(Plain(text.Name), Forms(text.Value).ToDictionary(f => f.Kind!.Value, f => f.Text!))) problems.Add($"{text.Name}: it is there twice");
            }
            book.Problems = problems;
            return book;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { throw new GraftException("The language file is damaged. It is no JSON."); }
    }

    private static IEnumerable<(Plural? Kind, string? Text)> Forms(JsonElement its) => its.ValueKind == JsonValueKind.String ? [(Plural.Other, its.GetString())]
        : its.ValueKind != JsonValueKind.Object ? [(null, null)]
        : its.EnumerateObject().Select(f => (Enum.GetNames<Plural>().FirstOrDefault(n => n.ToLowerInvariant() == f.Name) is { } name ? Enum.Parse<Plural>(name) : (Plural?)null, f.Value.ValueKind == JsonValueKind.String ? f.Value.GetString() : null));

    private static string? Wrong(JsonProperty text, string code)
    {
        var forms = Forms(text.Value).ToList();
        if (forms.Any(f => f.Kind is null || f.Text is null)) return "it is neither a text nor forms named zero, one, two, few, many and other";
        if (forms.DistinctBy(f => f.Kind).Count() < forms.Count) return "a form is there twice";
        if (forms.All(f => f.Kind != Plural.Other)) return "the form named other is missing";
        if (forms.Any(f => f.Text!.Trim().Length == 0 && text.Name.Trim().Length > 0)) return "it is empty";
        var parts = Holes(text.Name);
        foreach (var (kind, its) in forms)
        {
            var own = Holes(its!);
            if (own.Except(parts).Any()) return "it has a part in braces that the English text doesn’t have";
            // “One setting” can be said without the number, but only where nobody says it of 21 settings too. A name is always needed.
            var missing = parts.Except(own).ToList();
            if (missing.Count > 0 && !(missing is [Counted] && IsOfOneNumber(code, kind!.Value))) return $"{missing[0]} is missing{(forms.Count > 1 ? $" in the form “{kind.ToString()!.ToLowerInvariant()}”" : "")}";
        }
        return null;
    }

    /// The forms come again within the first hundreds, or never.
    private static bool IsOfOneNumber(string code, Plural form) => Enumerable.Range(0, 1000).Count(n => PluralOf(code, n) == form) == 1;

    private static HashSet<string> Holes(string text)
    {
        var found = new HashSet<string>();
        for (var at = text.IndexOf('{'); at >= 0 && text.IndexOf('}', at) is > 0 and var end; at = text.IndexOf('{', end)) found.Add(text[at..(end + 1)]);
        return found;
    }

    /// The letters that go with Alt are others in each language, so they don’t count.
    private static string Plain(string text) => text.Replace("_", "");

    internal string? Find(string key, long? count, string counted, IReadOnlyList<string> parts)
    {
        string? said;
        if (change is not null) said = change(key);
        else
        {
            if (!texts.TryGetValue(Plain(key), out var forms)) return null;
            if (!forms.TryGetValue(count is { } n ? PluralOf(Code, n) : Plural.Other, out said)) said = forms[Plural.Other];
        }
        // A name for a screen reader has no letter for Alt, also where the button has the same text.
        if (!key.Contains('_')) said = Plain(said);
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

    /// As Unicode's tables have it, for whole numbers. A language that isn’t named here tells one from all others.
    public static Plural PluralOf(string code, long count)
    {
        var n = Math.Abs(count);
        var (last, two) = (n % 10, n % 100);
        switch (code.Split('-')[0])
        {
            case "ar": return n switch { 0 => Plural.Zero, 1 => Plural.One, 2 => Plural.Two, _ => two is >= 3 and <= 10 ? Plural.Few : two >= 11 ? Plural.Many : Plural.Other };
            case "he": return n switch { 1 => Plural.One, 2 => Plural.Two, _ => Plural.Other };
            case "ja" or "ko" or "zh" or "vi" or "th" or "id" or "ms": return Plural.Other;
            case "fr" or "fa" or "hi" or "bn": return n <= 1 ? Plural.One : Plural.Other;
            // In Portugal only one is one.
            case "pt": return n == 1 || n == 0 && code != "pt-PT" ? Plural.One : Plural.Other;
            case "ru" or "uk" or "be": return last == 1 && two != 11 ? Plural.One : last is >= 2 and <= 4 && two is not (>= 12 and <= 14) ? Plural.Few : Plural.Many;
            case "sr" or "hr" or "bs": return last == 1 && two != 11 ? Plural.One : last is >= 2 and <= 4 && two is not (>= 12 and <= 14) ? Plural.Few : Plural.Other;
            case "pl": return n == 1 ? Plural.One : last is >= 2 and <= 4 && two is not (>= 12 and <= 14) ? Plural.Few : Plural.Many;
            case "cs" or "sk": return n == 1 ? Plural.One : n is >= 2 and <= 4 ? Plural.Few : Plural.Other;
            case "ro": return n == 1 ? Plural.One : n == 0 || two is >= 1 and <= 19 ? Plural.Few : Plural.Other;
            case "lt": return two is >= 11 and <= 19 || last == 0 ? Plural.Other : last == 1 ? Plural.One : Plural.Few;
            case "lv": return last == 0 || two is >= 11 and <= 19 ? Plural.Zero : last == 1 ? Plural.One : Plural.Other;
            case "sl": return two switch { 1 => Plural.One, 2 => Plural.Two, 3 or 4 => Plural.Few, _ => Plural.Other };
            default: return n == 1 ? Plural.One : Plural.Other;
        }
    }
}
