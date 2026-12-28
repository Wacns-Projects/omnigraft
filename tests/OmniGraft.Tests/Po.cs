using System.Text;

namespace OmniGraft.Tests;

/// <summary>Writes a language file for a test, as Crowdin gives it back.</summary>
internal static class Po
{
    /// As Unicode's tables have them. Each is what a file of that language says, and nothing in OmniGraft knows it.
    internal static string Rule(string code) => code switch
    {
        "ar" => "nplurals=6; plural=(n==0 ? 0 : n==1 ? 1 : n==2 ? 2 : n%100>=3 && n%100<=10 ? 3 : n%100>=11 ? 4 : 5);",
        "ru" => "nplurals=3; plural=(n%10==1 && n%100!=11 ? 0 : n%10>=2 && n%10<=4 && (n%100<12 || n%100>14) ? 1 : 2);",
        "hr" => "nplurals=3; plural=(n%10==1 && n%100!=11 ? 0 : n%10>=2 && n%10<=4 && (n%100<10 || n%100>=20) ? 1 : 2);",
        "pl" => "nplurals=3; plural=(n==1 ? 0 : n%10>=2 && n%10<=4 && (n%100<12 || n%100>14) ? 1 : 2);",
        "cs" => "nplurals=3; plural=(n==1) ? 0 : (n>=2 && n<=4) ? 1 : 2;",
        "sl" => "nplurals=4; plural=(n%100==1 ? 0 : n%100==2 ? 1 : n%100==3 || n%100==4 ? 2 : 3);",
        "lv" => "nplurals=3; plural=(n%10==0 || (n%100>=11 && n%100<=19) ? 0 : n%10==1 && n%100!=11 ? 1 : 2);",
        "lt" => "nplurals=3; plural=(n%10==1 && (n%100<11 || n%100>19) ? 0 : n%10>=2 && (n%100<11 || n%100>19) ? 1 : 2);",
        "he" => "nplurals=3; plural=(n==1 ? 0 : n==2 ? 1 : 2);",
        "fr" or "pt" or "pt-BR" => "nplurals=2; plural=(n > 1);",
        "ja" => "nplurals=1; plural=0;",
        _ => "nplurals=2; plural=(n != 1);",
    };

    internal static string Quoted(string text) => $"\"{text.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\t", "\\t").Replace("\r", "\\r")}\"";

    internal static string Head(string code) => $"msgid \"\"\nmsgstr \"\"\n\"Language: {code.Replace('-', '_')}\\n\"\n\"Plural-Forms: {Rule(code)}\\n\"\n";

    /// <param name="texts">The English with its meaning behind it in square brackets, and one text, or the forms in their order for a number of things.</param>
    internal static string Of(string code, params (string English, object Its)[] texts)
    {
        var made = new StringBuilder(Head(code));
        foreach (var (english, its) in texts)
        {
            var (id, about) = english.EndsWith(']') && english.LastIndexOf(" [") is > 0 and var at ? (english[..at], english[(at + 2)..^1]) : (english, "");
            made.Append('\n');
            if (about.Length > 0) made.Append($"msgctxt {Quoted(about)}\n");
            made.Append($"msgid {Quoted(its is string ? id : "One of " + id)}\n");
            if (its is string text) made.Append($"msgstr {Quoted(text)}\n");
            else made.Append($"msgid_plural {Quoted(id)}\n").AppendJoin("", ((string[])its).Select((f, i) => $"msgstr[{i}] {Quoted(f)}\n"));
        }
        return made.ToString();
    }
}
