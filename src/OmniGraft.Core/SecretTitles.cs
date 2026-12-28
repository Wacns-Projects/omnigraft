using System.Text;

namespace OmniGraft.Core;

/// <summary>Titles beside a find. The rules for finds leave out what may be harmless, and here it is the other way round: a title is shown only as far as nothing in it
/// can be a key or a password, and not at all when hardly anything would be left. Dots too many do no harm there.</summary>
internal static class SecretTitles
{
    /// A piece of a secret as long as this helps somebody. At the end of a title that was cut, a shorter one may go on.
    internal const int Piece = 6;
    private const int LeastLetters = 3;

    /// After one of these comes something that nobody can tell from other words.
    private static readonly string[] Passwords = ["password", "passwort", "passwd", "passphrase", "passcode", "passwoerter", "passwörter", "kennwort", "kennwörter", "pwd", "credential", "zugangsdaten", "contraseña", "mot de passe", "wachtwoord", "parola"];
    /// The same, but only as a whole word.
    private static readonly string[] ShortPasswords = ["pass", "pw", "pin", "psk"], Signs = ["login", "user", "username"];
    /// What comes after these is long and looks like it, unless a sign says that it comes next.
    private static readonly string[] Keys = ["secret", "token", "bearer", "key", "auth", "cookie", "session", "webhook", "certificate", "signature"];

    private static readonly string[] Beginnings = [.. SecretRules.Beginnings, "AKIA", "ASIA"];

    /// <summary>Values are the secrets that were found in the conversation, in those of its helpers and in any with the same title.</summary>
    public static string Clean(string title, IReadOnlyCollection<string> values)
    {
        title = string.Concat(title.Where(c => char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format));
        // A key goes on over several words there, and what is written with escapes can't be judged.
        if (title.Contains("-----") || title.Contains("\\/") || title.Contains("\\u")) return "";
        var isCut = title.TrimEnd().EndsWith('…');
        var words = title.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var (care, clean, hidesRest) = (Names(title, Passwords) >= 0 || words.Any(w => IsOneOf(ShortPasswords, w)) ? Care.Password : Names(title, Keys) >= 0 || words.Any(w => IsOneOf(Signs, w)) ? Care.Key : Care.Usual, new List<string>(), false);
        // “… is the password” says it before.
        if (care == Care.Password && Array.FindIndex(words, w => w.ToLowerInvariant() is "is" or "was" or "as" or "ist" or "war" or "als") is >= 0 and var said
            && Array.FindIndex(words, w => Names(w, Passwords) >= 0 || IsOneOf(ShortPasswords, w)) > said) return "";
        for (var i = 0; i < words.Length && !hidesRest; i++)
        {
            var (shown, stops) = Shown(words, i, care);
            var word = words[i];
            if (shown == word && (HasPiece(word, values) || isCut && i == words.Length - 1 && (care > Care.Usual || MayGoOn(word, values)))) shown = SecretRules.Dots;
            clean.Add(shown);
            hidesRest = stops;
        }
        if (hidesRest && clean.Count < words.Length && !clean[^1].EndsWith(SecretRules.Dots)) clean.Add(SecretRules.Dots);
        var text = new StringBuilder();
        foreach (var word in clean)
        {
            if (word == SecretRules.Dots && text.ToString().EndsWith(SecretRules.Dots)) continue;
            text.Append(text.Length > 0 ? " " : "").Append(word);
        }
        var its = text.ToString();
        return its.Count(char.IsLetter) < LeastLetters || HasPiece(its, values) || SecretRules.In(its).Count > 0 ? "" : its;
    }

    /// The name of a folder, which is shown whole or not at all.
    public static bool IsPlain(string folder, IReadOnlyCollection<string> values) => $"Look at {folder}" is var said && Clean(said, values) == said;

    /// The same for a whole path. Every folder in it is looked at, as each of them is shown.
    public static bool IsPlainPath(string path, IReadOnlyCollection<string> values) =>
        path.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries).All(folder => folder is [_, ':'] || IsPlain(folder, values));

    /// What may be seen of a word, and whether all that follows is hidden.
    private static (string Shown, bool Stops) Shown(string[] words, int i, Care care)
    {
        var word = words[i];
        // The first name in it, as another one behind it could stand after a value.
        var isPassword = Names(word, Passwords) is >= 0 and var first && (Names(word, Keys) is var other && (other < 0 || first <= other));
        if ((isPassword ? Names(word, Passwords) : Names(word, Keys)) is >= 0 and var name)
        {
            var end = name;
            while (end < word.Length && char.IsLetter(word[end])) end++;
            if (IsOdd(word[..end], care)) return (SecretRules.Dots, true);
            if (end < word.Length && !IsEnd(word[end..])) return (word[..end] + SecretRules.Dots, true);
            return (word, isPassword || word.StartsWith('-') || word.Contains("bearer", StringComparison.OrdinalIgnoreCase) || SaysNext(words, i + 1));
        }
        // “mot de passe” is three words.
        if (word.Equals("mot", StringComparison.OrdinalIgnoreCase) && i + 2 < words.Length && words[i + 1] == "de") return (word, true);
        if (IsOneOf(ShortPasswords, word)) return (IsOdd(word, care) || word.IndexOfAny([':', '=']) >= 0 ? SecretRules.Dots : word, true);
        if (IsOneOf(Signs, word)) return (IsOdd(word, care) || word.IndexOfAny([':', '=']) >= 0 ? SecretRules.Dots : word, word.IndexOfAny([':', '=']) >= 0 || SaysNext(words, i + 1));
        // Such as mysql -pword.
        if (word.Length > 2 && word[0] == '-' && word[1] is 'p' or 'u') return (word[..2] + SecretRules.Dots, false);
        foreach (var start in Beginnings)
            for (var from = 0; from < word.Length && word.IndexOf(start, from, StringComparison.Ordinal) is >= 0 and var at; from = at + 1)
                if (at == 0 || !char.IsLetterOrDigit(word[at - 1]) || start.Contains('/') || start.EndsWith('='))
                    // The secret of AWS is a word of its own, behind the ID.
                    return (SecretRules.Dots, start is "AKIA" or "ASIA");
        if (word.IndexOf("://") is >= 0 and var address)
        {
            var rest = word[(address + 3)..].TrimEnd('…', '.', ',', ')', ';');
            return rest.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '.' or '/' or '-') && !IsOdd(rest, care) ? (word, false) : (word[..(address + 3)] + SecretRules.Dots, false);
        }
        return (IsOdd(word, care) ? SecretRules.Dots : word, false);
    }

    /// How much has to be plain to be shown. Usual is for a title that names nothing of the sort.
    private enum Care { Usual, Key, Password }

    private static int Names(string text, string[] names) => names.Select(n => text.IndexOf(n, StringComparison.OrdinalIgnoreCase)).Where(at => at >= 0).DefaultIfEmpty(-1).Min();
    /// By the first letters of the word, as a value can come right behind them.
    private static bool IsOneOf(string[] names, string word)
    {
        var from = 0;
        while (from < word.Length && !char.IsLetter(word[from])) from++;
        var to = from;
        while (to < word.Length && char.IsLetter(word[to])) to++;
        return names.Contains(word[from..to], StringComparer.OrdinalIgnoreCase) && (to == word.Length || IsPunctuation(word[to]) || char.IsDigit(word[to]));
    }
    private static bool IsPunctuation(char c) => c is '.' or ',' or ';' or ':' or '!' or '?' or '(' or ')' or '"' or '\'' or '“' or '”' or '’' or '…' or '=';
    private static bool IsEnd(string rest) => rest.All(c => IsPunctuation(c) && c is not (':' or '=' or '"' or '\'')) || rest is "’s" or "'s";
    private static bool SaysNext(string[] words, int i) => i < words.Length && (words[i].ToLowerInvariant() is "is" or "was" or "ist" or "war" or "to" or "be" or "=" or ":" or ":=" or "=>" or "->" or "-" or "–" || words[i][0] is '"' or '\'' or '`' or '“' or '=' or ':');

    /// Not a word that somebody would write in a sentence. Where a password is spoken of, that is most of what isn't a plain word.
    private static bool IsOdd(string word, Care care)
    {
        var (upper, lower, digits, signs, run, longest) = (0, 0, 0, 0, 0, 0);
        foreach (var c in word)
        {
            if (char.IsDigit(c)) digits++;
            else if (char.IsUpper(c)) upper++;
            else if (char.IsLetter(c)) lower++;
            else if (!IsPunctuation(c) && c is not ('-' or '/' or '_' or '\\')) signs++;
            longest = Math.Max(longest, run = char.IsLetterOrDigit(c) ? run + 1 : 0);
        }
        var (letters, all) = (upper + lower, upper + lower + digits);
        if (longest >= 20 || word.IndexOf(':') is > 0 and var colon && word.IndexOf('@') > colon) return true;
        if (digits > 0 && letters > 0 && (all >= 16 || upper > 0 && lower > 0 && all >= 8 || signs > 0 && all + signs >= Piece)) return true;
        if (signs > 1 && all + signs >= 8) return true;
        return care > Care.Usual && digits > 0 && (letters > 0 || digits >= Piece) || care == Care.Password && (signs > 0 && all + signs >= Piece || upper > 1 && lower > 0 && all >= Piece);
    }

    private static bool HasPiece(string word, IReadOnlyCollection<string> values)
    {
        foreach (var value in values)
            for (var i = 0; i + Piece <= word.Length; i++)
                if (value.AsSpan().Contains(word.AsSpan(i, Piece), StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// A title is cut after some 200 characters, which can be within a secret.
    private static bool MayGoOn(string word, IReadOnlyCollection<string> values)
    {
        word = word.TrimEnd('…');
        for (var length = 2; length < Piece && length <= word.Length; length++)
            if (values.Any(v => v.StartsWith(word[^length..], StringComparison.Ordinal))) return true;
        return false;
    }
}
