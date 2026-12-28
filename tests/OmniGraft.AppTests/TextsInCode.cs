using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace OmniGraft.AppTests;

/// <summary>Reads the texts for people out of the source files, as a language file has to name them. Known are those that go through Phrase or Dress, and loose are those that nobody can translate.</summary>
internal static partial class TextsInCode
{
    /// <param name="Counts">Whether it is for a number of things.</param>
    /// <param name="Holes">The code of its parts.</param>
    /// <param name="Kind">What it stands on in XAML: a heading, a name of something, or something to press.</param>
    /// <param name="One">The text for one thing, with its parts under the numbers they have in the text for several.</param>
    /// <param name="About">The meaning, which stands in brackets behind the text too.</param>
    /// <param name="IsForSearch">Words that find a setting, and that nobody sees.</param>
    internal sealed record Text(string File, string Its, bool Counts = false, IReadOnlyList<string>? Holes = null, string Kind = "", string One = "", string About = "", bool IsForSearch = false)
    {
        /// Without the meaning.
        public string English => About.Length > 0 ? Its[..^(About.Length + 3)] : Its;
    }
    private sealed record Literal(string Its, List<string> Holes, int Start, int End);

    internal static string Source([CallerFilePath] string here = "") => Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src");

    /// Each text between quotes, in the order of the code. Comments and single letters are no texts.
    private static List<Literal> Literals(string code, bool onlyFirst = false)
    {
        var found = new List<Literal>();
        for (var i = 0; i < code.Length;)
        {
            if (Skipped().Match(code, i) is { Success: true } skipped) { i += skipped.Length; continue; }
            var quote = Quote().Match(code, i);
            if (!quote.Success) { i++; continue; }
            var (sign, quotes) = (quote.Groups[1].Value, quote.Groups[2].Value);
            var (at, text, holes) = (i + quote.Length, new StringBuilder(), new List<string>());
            if (quotes.Length >= 3)
            {
                var end = code.IndexOf(quotes, at, StringComparison.Ordinal);
                text.Append(code, at, end - at);
                at = end + quotes.Length;
            }
            else if (quotes.Length == 1)
            {
                while (code[at] != '"')
                {
                    if (code[at] == '\\' && !sign.Contains('@'))
                    {
                        if (code[at + 1] == 'u') { text.Append((char)Convert.ToInt32(code.Substring(at + 2, 4), 16)); at += 6; continue; }
                        text.Append(code[at + 1] switch { 'n' => '\n', 't' => '\t', 'r' => '\r', '0' => '\0', var c => c });
                        at += 2;
                    }
                    else if (sign.Contains('$') && code[at] == '{' && code[at + 1] != '{')
                    {
                        var from = ++at;
                        for (var depth = 1; depth > 0;)
                        {
                            if (Skipped().Match(code, at) is { Success: true } letter) { at += letter.Length; continue; }
                            if (Quote().Match(code, at) is { Success: true } inner) { at += Literals(code[at..], true)[0].End; continue; }
                            depth += code[at] is '{' or '(' ? 1 : code[at] is '}' or ')' ? -1 : 0;
                            at++;
                        }
                        var hole = code[from..(at - 1)];
                        text.Append(hole.EndsWith(":count") ? "{count}" : $"{{{holes.Count(h => !h.EndsWith(":count"))}}}");
                        holes.Add(hole);
                    }
                    else
                    {
                        // A brace or a quote that stands there twice is one.
                        text.Append(code[at]);
                        at += sign.Contains('$') && code[at] is '{' or '}' ? 2 : 1;
                    }
                }
                at++;
            }
            found.Add(new(text.ToString(), holes, i, at));
            if (onlyFirst) break;
            i = at;
        }
        return found;
    }

    /// <summary>What Phrase is asked for is a text or a sentence that stands there as it is, or a choice of plain texts. Anything else is another text each time, which no language file can have:
    /// then the whole call goes to the loose ones.</summary>
    internal static void Read(string code, string file, List<Text> known, List<Text> loose)
    {
        var literals = Literals(code);
        var bare = new StringBuilder(code);
        foreach (var its in literals) for (var i = its.Start; i < its.End; i++) bare[i] = InText;
        var plain = Comment().Replace(bare.ToString(), m => new(' ', m.Length));
        var calls = Call().Matches(plain).Select(m =>
        {
            var end = m.Index + m.Length;
            for (var depth = 1; depth > 0; end++) depth += plain[end] == '(' ? 1 : plain[end] == ')' ? -1 : 0;
            return (m.Index, Start: m.Index + m.Length, End: end, Counts: m.Value.Contains("Count"));
        }).ToList();
        foreach (var call in calls)
        {
            var parts = Split(plain, call.Start, call.End - 1);
            var texts = call.Counts ? 2 : 0;
            var its = parts.Count > texts ? Leaves(plain, literals, parts[texts]) : null;
            var about = parts.Count > texts + 1 ? Leaves(plain, literals, parts[texts + 1]) is [{ Holes.Count: 0 } only] ? only.Its : null : "";
            var one = call.Counts && Leaves(plain, literals, parts[1]) is [var single] && its is [var several] ? Renumbered(single, several) : "";
            var isRight = its is not null && about is not null && parts.Count <= texts + 2 && (call.Counts
                ? its.Count == 1 && Leaves(plain, literals, parts[1]) is { Count: 1 } && its[0].Its.Split("{count}").Length <= 2 && !its[0].Holes.Any(h => IsNumber(h, code[parts[0].From..parts[0].To].Trim()))
                : its.All(l => !l.Its.Contains("{count}")));
            if (!isRight) loose.Add(new(file, code[call.Index..call.End], Kind: Misused));
            else known.AddRange(its!.Select(l => new Text(file, l.Its + Behind(about!), call.Counts, l.Holes, One: one, About: about!)));
        }
        foreach (var its in literals)
        {
            if ((Prose().IsMatch(its.Its) && Hole().Replace(its.Its, "").Any(char.IsLetter) || Word().IsMatch(its.Its)) && !calls.Any(c => c.Start <= its.Start && its.Start < c.End)) loose.Add(new(file, its.Its));
            foreach (var hole in its.Holes) Read(hole, file, known, loose);
        }
    }

    private static string Behind(string about) => about.Length > 0 ? $" [{about}]" : "";

    /// “{name} of 1” and “{count} of {name}” have the name at different places. A part that only the text for one has keeps its braces with its own words, and the template refuses it.
    private static string Renumbered(Literal one, Literal several)
    {
        List<string> Named(Literal its) => [.. its.Holes.Where(h => !h.EndsWith(":count"))];
        var (own, all) = (Named(one), Named(several));
        return Hole().Replace(one.Its, m => m.Value == "{count}" ? m.Value : all.IndexOf(own[int.Parse(m.Value[1..^1])]) is >= 0 and var at ? $"{{{at}}}" : $"{{{own[int.Parse(m.Value[1..^1])]}}}");
    }

    internal const string Misused = "a call of Phrase";
    /// Stands for each letter of a text while the code around it is read.
    private const char InText = '\u0001';

    /// The number of things, without the word that tells the file that it is.
    private static bool IsNumber(string hole, string number) => hole.Trim() == number || hole.Trim() == $"Numbers.Count({number})";

    private static List<(int From, int To)> Split(string plain, int from, int to)
    {
        var (found, depth, begin) = (new List<(int, int)>(), 0, from);
        for (var i = from; i < to; i++)
        {
            if (plain[i] is '(' or '[' or '{') depth++;
            else if (plain[i] is ')' or ']' or '}') depth--;
            else if (plain[i] == ',' && depth == 0) { found.Add((begin, i)); begin = i + 1; }
        }
        found.Add((begin, to));
        return found;
    }

    /// The text that stands there alone, or all that a condition chooses from. Null for anything else.
    private static List<Literal>? Leaves(string plain, List<Literal> literals, (int From, int To) part)
    {
        var (from, to) = part;
        while (from < to && char.IsWhiteSpace(plain[from])) from++;
        while (to > from && char.IsWhiteSpace(plain[to - 1])) to--;
        if (literals.FirstOrDefault(l => l.Start == from && l.End == to) is { } alone) return [alone];
        var (depth, open, first, second) = (0, 0, -1, -1);
        for (var i = from; i < to && second < 0; i++)
        {
            if (plain[i] is '(' or '[' or '{') depth++;
            else if (plain[i] is ')' or ']' or '}') depth--;
            else if (depth > 0) continue;
            // Neither a?.b nor a?[b] nor a ?? b.
            else if (plain[i] == '?' && plain[i + 1] == '?') i++;
            else if (plain[i] == '?' && plain[i + 1] is not ('.' or '[')) { if (first < 0) first = i; else open++; }
            else if (plain[i] == ':' && first >= 0 && open-- == 0) second = i;
        }
        // C# makes a plain text of a sentence with parts here, before Phrase sees it.
        return second > 0 && Leaves(plain, literals, (first + 1, second)) is { } yes && Leaves(plain, literals, (second + 1, to)) is { } no && yes.Concat(no).All(l => l.Holes.Count == 0) ? [.. yes, .. no] : null;
    }

    private static readonly HashSet<string> Shown =
        ["Text", "Content", "Header", "Title", "ToolTip", "AutomationProperties.Name", "AutomationProperties.HelpText", "KeyTip.Text", "Note", "Info", "Heading", "Words",
            // Of UsageKeyBox, which translates them itself.
            "Label", "OffName"];
    /// Never words for people.
    private static readonly HashSet<string> NotShown = ["Data", "Points", "Name", "Style", "FontFamily", "Source", "Languages.About"];

    /// <param name="leftOut">True for a part whose inside belongs to an area that isn't done yet.</param>
    internal static void ReadXaml(XElement part, string file, List<Text> known, List<Text> loose, Func<XElement, bool> leftOut, bool inTemplate = false)
    {
        // Dress goes neither into a template nor into what is kept beside the page.
        inTemplate |= part.Name.LocalName is "DataTemplate" or "ControlTemplate" or "Style" || part.Name.LocalName.EndsWith(".Resources");
        var about = part.Attributes().FirstOrDefault(a => a.Name.LocalName == "Languages.About") is { } its ? its.Value : "";
        // A property of a control of our own is a word for people until somebody says otherwise.
        var isOwn = part.Name.NamespaceName.StartsWith("clr-namespace") || part.Name.NamespaceName == "app";
        foreach (var at in part.Attributes().Where(a => !a.IsNamespaceDeclaration && a.Name.NamespaceName != "http://schemas.microsoft.com/winfx/2006/xaml"))
        {
            var name = at.Name.LocalName;
            if (Said().Match(at.Value) is { Success: true } said) { known.Add(new(file, said.Groups[1].Value + said.Groups[2].Value + Behind(said.Groups[3].Value), Kind: KindOf(part, name), About: said.Groups[3].Value)); continue; }
            if (at.Value.StartsWith('{') || !at.Value.Any(char.IsLetter) || at.Value is "True" or "False") continue;
            if (Shown.Contains(name) || part.Name.LocalName == "Setter" && name == "Value" && Shown.Contains((string?)part.Attribute("Property") ?? "")) (inTemplate ? loose : known).Add(new(file, at.Value + (inTemplate || name == "Words" ? "" : Behind(about)), Kind: KindOf(part, name), About: inTemplate || name == "Words" ? "" : about, IsForSearch: name == "Words"));
            else if (!NotShown.Contains(name) && (Prose().IsMatch(at.Value) || isOwn && Word().IsMatch(at.Value) && !Layout.Contains(name) && !IsHandler(name))) loose.Add(new(file, at.Value));
        }
        if (leftOut(part)) return;
        foreach (var text in part.Nodes().OfType<XText>().Where(t => t.Value.Any(char.IsLetter))) (inTemplate ? loose : known).Add(new(file, text.Value.Trim() + (inTemplate ? "" : Behind(about)), Kind: KindOf(part, "Text"), About: inTemplate ? "" : about));
        foreach (var child in part.Elements()) ReadXaml(child, file, known, loose, leftOut, inTemplate);
    }

    /// Of WPF itself, with names that are no texts.
    private static readonly HashSet<string> Layout = ["HorizontalAlignment", "VerticalAlignment", "HorizontalContentAlignment", "VerticalContentAlignment", "Visibility", "DockPanel.Dock", "Cursor", "FlowDirection", "Background", "Focusable", "IsEnabled", "IsTabStop",
        "AutomationProperties.LiveSetting", "KeyboardNavigation.TabNavigation", "KeyboardNavigation.DirectionalNavigation"];
    private static bool IsHandler(string name) => typeof(System.Windows.Controls.Primitives.Selector).GetEvent(name) is not null || name is "Click" or "Checked" or "Unchecked";

    /// Where one English word is often two in another language. A tip or what a screen reader says belongs to what it is on.
    private static string KindOf(XElement part, string name) => (part.Name.LocalName, name) switch
    {
        (_, "Heading" or "Title") => "a heading",
        ("SettingLine" or "TextBlock" or "Run" or "Label", "Text" or "Content") => "a name",
        ("Button" or "MenuItem" or "ToggleButton" or "RepeatButton" or "Hyperlink", "Content" or "Header" or "Text") => "a button",
        ("ComboBoxItem" or "RadioButton" or "ListBoxItem", "Content") => "a choice",
        _ => "",
    };

    [GeneratedRegex("""\G(?://[^\n]*|/\*[\s\S]*?\*/|'(?:\\u[0-9a-fA-F]{4}|\\.|[^\\'])')""")] private static partial Regex Skipped();
    [GeneratedRegex("""\G([$@]*)("+)""")] private static partial Regex Quote();
    [GeneratedRegex(@"//[^\n]*")] private static partial Regex Comment();
    [GeneratedRegex(@"\bPhrase\.(?:Of|Count)\(")] private static partial Regex Call();
    /// One word that begins as a text does.
    [GeneratedRegex("^[A-Z][a-z’]+[….]?$")] private static partial Regex Word();
    [GeneratedRegex(@"\{(?:\d+|count)\}")] private static partial Regex Hole();
    /// Two words with a space between them.
    [GeneratedRegex(@"[a-z’,.}] [A-Za-z“{]")] private static partial Regex Prose();
    [GeneratedRegex(@"^\{local:Said (?:'([^']*)'|([^,'}]+))(?:, *(?:About=)?'?([^'}]*)'?)?\}$")] private static partial Regex Said();
}
