using System.Text;

namespace OmniGraft.Core;

/// <summary>Reads a .po file, the format of gettext that Crowdin and others who translate use. Only what stands there: the checks are in PhraseBook.</summary>
internal static class LanguageFile
{
    /// <param name="Said">By the numbers of the forms. A plain text has only the first.</param>
    /// <param name="IsUnsure">Marked as fuzzy: a guess that somebody has to look at first.</param>
    internal sealed record Entry(string? Context, string Id, string? Plural, IReadOnlyDictionary<int, string> Said, bool IsUnsure);

    internal static List<Entry> Read(string po)
    {
        var (found, number) = (new List<Entry>(), 0);
        string? context = null, id = null, plural = null;
        var said = new Dictionary<int, string>();
        var isUnsure = false;
        Action<string>? more = null;
        void Close()
        {
            if (id is not null) found.Add(new(context, id, plural, said, isUnsure));
            else if (context is not null) throw Damaged(number);
            (context, id, plural, said, isUnsure, more) = (null, null, null, [], false, null);
        }
        foreach (var each in po.TrimStart('\uFEFF').Split('\n'))
        {
            number++;
            var line = each.Trim();
            if (line.Length == 0) continue;
            if (line[0] == '#')
            {
                // Texts of before, which are kept for whoever translates.
                // The notes stand before their text, so the one above is whole.
                if (said.Count > 0) Close();
                // A guess at one of those says nothing about the next text.
                if (line.StartsWith("#~")) { isUnsure = false; continue; }
                if (line.StartsWith("#,") && line.Split(',').Any(f => f.Trim() == "fuzzy")) isUnsure = true;
                continue;
            }
            if (line[0] == '"') { (more ?? throw Damaged(number))(Text(line, number)); continue; }
            var at = line.IndexOf('"');
            if (at < 1) throw Damaged(number);
            var (word, text) = (line[..at].TrimEnd(), Text(line[at..], number));
            if (word is "msgctxt" or "msgid" && said.Count > 0) Close();
            switch (word)
            {
                case "msgctxt" when context is null && id is null: context = text; more = t => context += t; break;
                case "msgid" when id is null: id = text; more = t => id += t; break;
                case "msgid_plural" when id is not null && plural is null && said.Count == 0: plural = text; more = t => plural += t; break;
                case "msgstr" when id is not null && plural is null && said.Count == 0: Say(0); break;
                case var _ when plural is not null && word.StartsWith("msgstr[") && word[^1] == ']' && int.TryParse(word[7..^1], System.Globalization.NumberStyles.None, null, out var form) && !said.ContainsKey(form): Say(form); break;
                default: throw Damaged(number);
            }
            void Say(int form) { var its = said; its[form] = text; more = t => its[form] += t; }
        }
        if (id is not null && said.Count == 0) throw Damaged(number);
        Close();
        return found;
    }

    private static string Text(string quoted, int number)
    {
        if (quoted.Length < 2 || quoted[^1] != '"') throw Damaged(number);
        var made = new StringBuilder(quoted.Length);
        for (var i = 1; i < quoted.Length - 1; i++)
        {
            if (quoted[i] == '"') throw Damaged(number);
            if (quoted[i] != '\\') { made.Append(quoted[i]); continue; }
            // The last quote belongs to the text then, and none closes it.
            if (++i == quoted.Length - 1) throw Damaged(number);
            made.Append(quoted[i] switch { 'n' => '\n', 't' => '\t', 'r' => '\r', '"' => '"', '\\' => '\\', _ => throw Damaged(number) });
        }
        return made.ToString();
    }

    private static GraftException Damaged(int line) => new($"The language file is damaged. Line {line} isn’t as in a .po file.");
}

/// <summary>Which form of a text a number has, by the line Plural-Forms of the file, such as “nplurals=2; plural=(n != 1);”. The numbers of the forms follow this line only, so no table of our own can stand in for it.
/// It is a sum with n and nothing else, so a file can't run anything.</summary>
internal sealed class PluralRule
{
    private const int Looked = 1000, Longest = 500, Deepest = 60;
    private readonly Func<long, long> rule;
    /// How many forms there are.
    public int Count { get; }

    public PluralRule(string line)
    {
        var parts = line.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        string? Of(string name) => parts.Select(p => p.Split('=', 2)).FirstOrDefault(p => p.Length == 2 && p[0].Trim() == name)?[1].Trim();
        if (line.Length > Longest || !int.TryParse(Of("nplurals"), System.Globalization.NumberStyles.None, null, out var count) || count is < 1 or > 10 || Of("plural") is not { Length: > 0 } its) throw Wrong();
        Count = count;
        rule = new Reader(its).Whole();
        try { if (Enumerable.Range(0, Looked).Any(n => rule(n) is var form && (form < 0 || form >= count))) throw Wrong(); }
        catch (ArithmeticException) { throw Wrong(); }
    }

    /// The last one for a number that the rule fails for, which can only be one that is higher than those that were tried.
    public int Of(long number)
    {
        try { return rule(Math.Abs(number)) is >= 0 and var form && form < Count ? (int)form : Count - 1; }
        catch (ArithmeticException) { return Count - 1; }
    }

    /// Whether a form is said of a single number, as “one setting” is. The forms come again within the first hundreds, or never.
    public bool IsOfOneNumber(int form) => Enumerable.Range(0, Looked).Count(n => Of(n) == form) == 1;

    private static GraftException Wrong() => new("The language file is damaged. Its line Plural-Forms can’t be used.");

    /// As in C, from the weakest sign to the strongest. True is 1.
    private sealed class Reader(string text)
    {
        private static readonly string[][] Signs = [["||"], ["&&"], ["==", "!="], ["<=", ">=", "<", ">"], ["+", "-"], ["*", "/", "%"]];
        private int at, depth;

        public Func<long, long> Whole()
        {
            var its = Choice();
            return Next() == '\0' ? its : throw Wrong();
        }

        private char Next()
        {
            while (at < text.Length && char.IsWhiteSpace(text[at])) at++;
            return at < text.Length ? text[at] : '\0';
        }
        private bool Takes(string sign)
        {
            Next();
            if (string.CompareOrdinal(text, at, sign, 0, sign.Length) != 0) return false;
            at += sign.Length;
            return true;
        }

        private Func<long, long> Choice()
        {
            if (++depth > Deepest) throw Wrong();
            var asked = Joined(0);
            if (Takes("?"))
            {
                var yes = Choice();
                if (!Takes(":")) throw Wrong();
                var (test, no) = (asked, Choice());
                asked = n => test(n) != 0 ? yes(n) : no(n);
            }
            depth--;
            return asked;
        }

        private Func<long, long> Joined(int level)
        {
            if (level == Signs.Length) return Single();
            var its = Joined(level + 1);
            while (Signs[level].FirstOrDefault(Takes) is { } sign)
            {
                var (left, right) = (its, Joined(level + 1));
                its = sign switch
                {
                    "||" => n => left(n) != 0 || right(n) != 0 ? 1 : 0,
                    "&&" => n => left(n) != 0 && right(n) != 0 ? 1 : 0,
                    "==" => n => left(n) == right(n) ? 1 : 0,
                    "!=" => n => left(n) != right(n) ? 1 : 0,
                    "<=" => n => left(n) <= right(n) ? 1 : 0,
                    ">=" => n => left(n) >= right(n) ? 1 : 0,
                    "<" => n => left(n) < right(n) ? 1 : 0,
                    ">" => n => left(n) > right(n) ? 1 : 0,
                    "+" => n => left(n) + right(n),
                    "-" => n => left(n) - right(n),
                    "*" => n => left(n) * right(n),
                    "/" => n => left(n) / right(n),
                    _ => n => left(n) % right(n),
                };
            }
            return its;
        }

        private Func<long, long> Single()
        {
            if (Takes("!"))
            {
                if (++depth > Deepest) throw Wrong();
                var its = Single();
                depth--;
                return n => its(n) == 0 ? 1 : 0;
            }
            if (Takes("("))
            {
                var its = Choice();
                return Takes(")") ? its : throw Wrong();
            }
            if (Takes("n")) return n => n;
            var from = at;
            while (at < text.Length && char.IsAsciiDigit(text[at])) at++;
            if (!long.TryParse(text[from..at], System.Globalization.NumberStyles.None, null, out var number)) throw Wrong();
            return _ => number;
        }
    }
}
