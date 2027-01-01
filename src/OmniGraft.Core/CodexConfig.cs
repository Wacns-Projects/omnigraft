using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace OmniGraft.Core;

/// <summary>Whether Codex runs our entry. It runs none that the person hasn't trusted there. TrustedInProfile: only in sessions that were started
/// with a profile (codex -p). SwitchedOff: trusted, and then turned off in Codex. Unknown: OmniGraft doesn't understand what Codex wrote.</summary>
public enum HookTrust { Unknown, NeedsReview, TrustedInProfile, SwitchedOff, Trusted }

/// <summary>What config.toml of Codex says that matters for our entry in hooks.json. It is only read, never written.</summary>
internal sealed class CodexConfig
{
    private readonly string home;
    /// Null when it isn't understood.
    private readonly Dictionary<string, object>? all;

    public CodexConfig(string home) => (this.home, all) = (home, Toml.Read(Path.Combine(home, "config.toml")));

    /// Codex runs no entries at all.
    public bool AllOff => Table(all, "features")?.GetValueOrDefault("hooks") is false;
    public bool NeverAsks => all?.GetValueOrDefault("approval_policy") is "never";

    /// Why an entry would do nothing, or harm, or null.
    public string? Blocked =>
        AllOff ? Phrase.Of("Codex runs no entries of this kind for this account (hooks = false in config.toml).")
        : Table(all, "hooks") is { } own && own.Keys.Any(k => k != "state") ? Phrase.Of("Codex warns at every start when both config.toml and hooks.json have entries, and config.toml of this account has some of its own.")
        : all?.GetValueOrDefault("approvals_reviewer") is { } reviewer and not "user" ? Phrase.Of("Codex lets an automatic reviewer decide for this account. An answer from here would skip it, so nothing is asked here.")
        : null;

    /// Place is what comes after the file in Codex's name for the entry.
    public HookTrust TrustOf(string file, string place, string hash)
    {
        var its = In(all, file, place, hash);
        if (its != HookTrust.NeedsReview) return its;
        try
        {
            // Codex keeps what is trusted in a session with a profile in the file of that profile.
            return Directory.EnumerateFiles(home, "*.config.toml").Any(f => In(Toml.Read(f), file, place, hash) == HookTrust.Trusted) ? HookTrust.TrustedInProfile : its;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return its; }
    }

    private static HookTrust In(Dictionary<string, object>? all, string file, string place, string hash)
    {
        if (all is null) return HookTrust.Unknown;
        if (Table(all, "hooks") is not { } hooks) return HookTrust.NeedsReview;
        if (Table(hooks, "state") is not { } state) return hooks.ContainsKey("state") ? HookTrust.Unknown : HookTrust.NeedsReview;
        // Codex writes the path without links, and in letters as they are on the disk.
        var key = state.Keys.FirstOrDefault(k => k.EndsWith(place, StringComparison.Ordinal) && k[..^place.Length] is var path && (Files.Same(path, file) || Files.Same(path, Files.Real(file))));
        if (key is null) return HookTrust.NeedsReview;
        if (Table(state, key) is not { } its) return HookTrust.Unknown;
        if (its.GetValueOrDefault("trusted_hash") is not { } trusted) return HookTrust.NeedsReview;
        // Another version may count in another way.
        if (trusted is not string text || !text.StartsWith("sha256:", StringComparison.Ordinal) || text.Length != 71) return HookTrust.Unknown;
        return text != hash ? HookTrust.NeedsReview : its.GetValueOrDefault("enabled") is null or true ? HookTrust.Trusted : HookTrust.SwitchedOff;
    }

    private static Dictionary<string, object>? Table(Dictionary<string, object>? from, string name) => from?.GetValueOrDefault(name) as Dictionary<string, object>;

    /// As Codex 0.163 does it: over JSON without spaces, with its names in order. Any other text means another one, and that the person has to trust it again.
    public static string HashOf(string matcher, string command, int timeout, string message, string on = "permission_request")
    {
        var json = $$"""{"event_name":"{{on}}","hooks":[{"async":false,"command":{{Quoted(command)}},"statusMessage":{{Quoted(message)}},"timeout":{{timeout}},"type":"command"}],"matcher":{{Quoted(matcher)}}}""";
        return "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
    }

    /// .NET writes some letters as numbers that Codex leaves as they are.
    private static string Quoted(string text)
    {
        var quoted = new StringBuilder("\"");
        foreach (var c in text)
            _ = c switch
            {
                '"' or '\\' => quoted.Append('\\').Append(c), '\n' => quoted.Append("\\n"), '\r' => quoted.Append("\\r"), '\t' => quoted.Append("\\t"), '\b' => quoted.Append("\\b"), '\f' => quoted.Append("\\f"),
                < ' ' => quoted.Append(CultureInfo.InvariantCulture, $"\\u{(int)c:x4}"), _ => quoted.Append(c),
            };
        return quoted.Append('"').ToString();
    }
}

/// <summary>A small reader for TOML. Text, yes and no, lists and tables are what they are, and anything else stays as it is written, as a Raw.</summary>
internal sealed class Toml
{
    internal sealed record Raw(string Text);

    private const int Deepest = 50;
    private readonly string text;
    private int at, depth;

    private Toml(string text) => this.text = text.ReplaceLineEndings("\n");

    /// Empty when there is no file, and null when it can't be read or isn't understood.
    public static Dictionary<string, object>? Read(string file)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, new UTF8Encoding(false, true));
            return Parse(reader.ReadToEnd());
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or DecoderFallbackException) { return null; }
    }

    internal static Dictionary<string, object>? Parse(string text)
    {
        try { return new Toml(text).All(); }
        catch (FormatException) { return null; }
    }

    private Dictionary<string, object> All()
    {
        var root = new Dictionary<string, object>();
        var table = root;
        while (true)
        {
            Blank(true);
            if (at == text.Length) return root;
            if (Take("[["))
            {
                var name = Name();
                Need("]]");
                var above = Into(root, name[..^1]);
                if (!above.TryGetValue(name[^1], out var known)) above[name[^1]] = known = new List<object>();
                (known as List<object> ?? throw new FormatException()).Add(table = []);
            }
            else if (Take("["))
            {
                table = Into(root, Name());
                Need("]");
            }
            else Pair(table);
            Blank(false);
            if (at < text.Length) Need("\n");
        }
    }

    private static Dictionary<string, object> Into(Dictionary<string, object> table, IEnumerable<string> name)
    {
        foreach (var part in name)
        {
            if (!table.TryGetValue(part, out var next)) table[part] = next = new Dictionary<string, object>();
            table = (next is List<object> { Count: > 0 } list ? list[^1] : next) as Dictionary<string, object> ?? throw new FormatException();
        }
        return table;
    }

    private void Pair(Dictionary<string, object> table)
    {
        var name = Name();
        Need("=");
        Blank(false);
        if (!Into(table, name[..^1]).TryAdd(name[^1], Value())) throw new FormatException();
    }

    /// With dots between its parts.
    private List<string> Name()
    {
        var parts = new List<string>();
        do
        {
            Blank(false);
            var from = at;
            if (Next is '"' or '\'') parts.Add(Text(text[at++], false));
            else
            {
                while (char.IsAsciiLetterOrDigit(Next) || Next is '_' or '-') at++;
                parts.Add(at > from ? text[from..at] : throw new FormatException());
            }
            Blank(false);
        }
        while (Take("."));
        return parts;
    }

    private object Value()
    {
        if (++depth > Deepest) throw new FormatException();
        try
        {
            if (Take("\"\"\"")) return Text('"', true);
            if (Take("'''")) return Text('\'', true);
            if (Next is '"' or '\'') return Text(text[at++], false);
            if (Take("["))
            {
                var list = new List<object>();
                for (Blank(true); !Take("]"); Blank(true))
                {
                    list.Add(Value());
                    Blank(true);
                    if (!Take(",") && Next != ']') throw new FormatException();
                }
                return list;
            }
            if (Take("{"))
            {
                var table = new Dictionary<string, object>();
                for (Blank(true); !Take("}"); Blank(true))
                {
                    Pair(table);
                    Blank(true);
                    if (!Take(",") && Next != '}') throw new FormatException();
                }
                return table;
            }
            var from = at;
            while (at < text.Length && Next is not (',' or ']' or '}' or '#' or '\n')) at++;
            return text[from..at].Trim() switch { "true" => true, "false" => false, var other when other.Length > 0 && other.All(c => char.IsAsciiLetterOrDigit(c) || c is '+' or '-' or '_' or '.' or ':' or ' ') => new Raw(other), _ => throw new FormatException() };
        }
        finally { depth--; }
    }

    /// From behind the first quote to behind the last.
    private string Text(char quote, bool isLong)
    {
        var said = new StringBuilder();
        if (isLong) Take("\n");
        while (at < text.Length)
        {
            var c = text[at++];
            if (c == quote)
            {
                if (!isLong) return said.ToString();
                // One or two more can stand just before the end.
                if (Next == quote && at + 1 < text.Length && text[at + 1] == quote && !(at + 2 < text.Length && text[at + 2] == quote)) { at += 2; return said.ToString(); }
                said.Append(c);
            }
            else if (c == '\n' && !isLong) break;
            else if (c == '\\' && quote == '"') Escaped(said, isLong);
            else said.Append(c);
        }
        throw new FormatException();
    }

    private void Escaped(StringBuilder said, bool isLong)
    {
        var c = Next;
        at++;
        switch (c)
        {
            case '"' or '\\': said.Append(c); break;
            case 'n': said.Append('\n'); break;
            case 'r': said.Append('\r'); break;
            case 't': said.Append('\t'); break;
            case 'b': said.Append('\b'); break;
            case 'f': said.Append('\f'); break;
            case 'e': said.Append('\e'); break;
            case 'x' or 'u' or 'U':
                var size = c switch { 'x' => 2, 'u' => 4, _ => 8 };
                if (at + size > text.Length || !int.TryParse(text.AsSpan(at, size), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var letter) || !Rune.IsValid(letter)) throw new FormatException();
                said.Append(new Rune(letter).ToString());
                at += size;
                break;
            // The line goes on with the next word.
            case ' ' or '\t' or '\n' when isLong && text.AsSpan(at - 1).TrimStart(" \t").StartsWith("\n"):
                while (Next is ' ' or '\t' or '\n') at++;
                break;
            default: throw new FormatException();
        }
    }

    private char Next => at < text.Length ? text[at] : '\0';

    private bool Take(string part)
    {
        if (string.CompareOrdinal(text, at, part, 0, part.Length) != 0) return false;
        at += part.Length;
        return true;
    }

    private void Need(string part) { if (!Take(part)) throw new FormatException(); }

    /// Passes over spaces and what is only a note.
    private void Blank(bool lines)
    {
        while (at < text.Length)
            if (Next is ' ' or '\t' || lines && Next == '\n') at++;
            else if (Next == '#') while (at < text.Length && Next != '\n') at++;
            else return;
    }
}
