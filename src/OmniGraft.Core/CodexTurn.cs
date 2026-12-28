using System.Globalization;
using System.Text;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>What the record of a session of Codex says about the turn a request comes from. A command in the session can call our program too, and
/// make up a request. And an automatic reviewer can be turned on at any time, whom an answer from here would skip.</summary>
public static class CodexTurn
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(1), Between = TimeSpan.FromMilliseconds(100);
    /// Most turns begin within the first of these.
    private static readonly int[] Tails = [256 << 10, 4 << 20, 64 << 20];

    /// <summary>IsForPerson: no automatic reviewer decides, in this turn or since. IsOpen: a call for just that is at work.</summary>
    private sealed record Seen(bool IsForPerson, bool IsOpen);

    /// Why a request can't be shown, or null. Codex writes the call down before it asks, but another program may be slow to see it.
    public static Task<string?> WhyNotAsync(string home, HookRequest request, CancellationToken stop) => WhyNotAsync(home, request, Patience, stop);

    internal static async Task<string?> WhyNotAsync(string home, HookRequest request, TimeSpan patience, CancellationToken stop)
    {
        for (var until = DateTime.UtcNow + patience; ; await Task.Delay(Between, stop))
        {
            var seen = Look(home, request);
            if (seen is { IsForPerson: false }) return Phrase.Of("An automatic reviewer decides in this session.");
            if (seen is { IsOpen: true }) return null;
            if (DateTime.UtcNow >= until) return seen is null ? Phrase.Of("OmniGraft couldn't read what Codex writes down about this session.") : Phrase.Of("OmniGraft didn't find this request in what Codex writes down about the session.");
        }
    }

    /// To be asked again right before an answer is sent. False also when it can't be told.
    public static bool IsForPerson(string home, HookRequest request) => Look(home, request) is { IsForPerson: true };

    /// Null when the turn isn't found.
    private static Seen? Look(string home, HookRequest request)
    {
        Seen? last = null;
        try
        {
            if (!IsRecord(home, request)) return null;
            foreach (var tail in Tails)
            {
                using var stream = ChatFiles.Open(request.Record, out _);
                var isWhole = stream.Length <= tail;
                if (!isWhole) stream.Seek(-tail, SeekOrigin.End);
                last = Read(stream, !isWhole, request) ?? last;
                // The call can be from before the part that was read, when the turn is written down again after it.
                if (isWhole || last is { IsOpen: true } or { IsForPerson: false }) break;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
        return last;
    }

    /// A helper has a record of its own.
    private static bool IsRecord(string home, HookRequest request)
    {
        var (file, folder) = (request.Record, Path.Combine(home, "sessions"));
        if (!Path.IsPathFullyQualified(file) || !file.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase)
            || !Path.GetFileName(file).Contains($"-{(request.HelperId.Length > 0 ? request.HelperId : request.Session)}", StringComparison.OrdinalIgnoreCase)) return false;
        file = Files.Full(file);
        // Codex writes the path without links, and the usual folder can be one.
        if (!Files.IsInside(file, folder) && !Files.IsInside(file, folder = Files.Real(folder))) return false;
        for (var at = file; at is not null && !Files.Same(at, home) && at.Length >= folder.Length; at = Path.GetDirectoryName(at))
            if (File.GetAttributes(at).HasFlag(FileAttributes.ReparsePoint)) return false;
        return true;
    }

    private static Seen? Read(Stream stream, bool isCut, HookRequest request)
    {
        var (isFound, isIn, isForPerson, calls) = (false, false, true, new Calls());
        TokenRecords.EachLine(stream, (line, _) =>
        {
            // The first one begins somewhere in its middle.
            if (isCut) { isCut = false; return true; }
            if ((line.IsEmpty ? null : TokenRecords.Parse(line)) is not { } parsed) { isForPerson &= !isFound; return true; }
            using (parsed)
            {
                var what = parsed.RootElement.Field("payload");
                var (type, turn) = (what.Field("type").Text(), what.Field("turn_id").Text());
                switch (parsed.RootElement.Field("type").Text())
                {
                    case "turn_context":
                        isIn = turn == request.Turn;
                        isFound |= isIn;
                        if (isFound) isForPerson &= what.Field("approvals_reviewer").Text() == "user";
                        break;
                    case "event_msg" when isFound && type == "thread_settings_applied": isForPerson &= what.Field("thread_settings").Field("approvals_reviewer").Text() == "user"; break;
                    case "event_msg" when type is "task_complete" or "turn_complete" or "turn_aborted" && (turn ?? request.Turn) == request.Turn: isIn = false; break;
                    case "response_item" when isIn: calls.Add(type ?? "", what); break;
                }
            }
            return true;
        }, default);
        return isFound ? new(isForPerson, isIn && calls.Has(request)) : null;
    }

    /// <summary>The calls of a turn that are at work. Newer models write a small program, whose calls aren't written down one by one.</summary>
    private sealed class Calls
    {
        private const string Program = "exec", Running = "Script running with cell ID ";
        private readonly Dictionary<string, (string Tool, string Input)> open = [];
        /// A program that takes long is handed back as still running, with a number, and the model waits for it with calls of another kind.
        private readonly Dictionary<string, string> running = [], waits = [];

        public void Add(string type, JsonElement? what)
        {
            if (what.Field("call_id").Text() is not { } id) return;
            switch (type)
            {
                case "custom_tool_call" when what.Field("name").Text() is (Program or "apply_patch") and var tool: open[id] = (tool, what.Field("input").Text() ?? ""); break;
                case "function_call" when what.Field("name").Text() == "exec_command": open[id] = ("exec_command", Argument("cmd")); break;
                case "function_call" when what.Field("name").Text() == "wait": waits[id] = Argument("cell_id"); break;
                case "custom_tool_call_output" or "function_call_output":
                    var said = what.Field("output") is { ValueKind: JsonValueKind.Array } parts ? parts.EnumerateArray().Select(p => p.Field("text").Text()).FirstOrDefault() : what.Field("output").Text();
                    var cell = said?.StartsWith(Running, StringComparison.Ordinal) == true ? said[Running.Length..].Split('\n')[0].Trim() : null;
                    if (waits.TryGetValue(id, out var waited)) { if (cell != waited && running.TryGetValue(waited, out var its)) open.Remove(its); }
                    else if (cell is { Length: > 0 } && open.TryGetValue(id, out var call) && call.Tool == Program) running[cell] = id;
                    else open.Remove(id);
                    break;
            }

            string Argument(string name) => JsonFields.Parse(what.Field("arguments").Text() ?? "").Field(name).Text() ?? "";
        }

        public bool Has(HookRequest request)
        {
            var (tool, wanted) = (request.Tool == "Bash" ? "exec_command" : request.Tool, request.Input.Field("command").Text());
            // Codex leaves out what is around a patch.
            string Plain(string text) => request.Tool == "Bash" ? text : text.ReplaceLineEndings("\n").Trim();
            return wanted is not null && open.Values.Any(c => c.Tool == tool && Plain(c.Input) == Plain(wanted)
                || c.Tool == Program && c.Input.Contains(tool, StringComparison.Ordinal) && TextsIn(c.Input).Any(t => Plain(t) == Plain(wanted)));
        }
    }

    /// The texts that are written out in a program in JavaScript. One that is put together while it runs isn't known, and then Codex asks by itself.
    internal static List<string> TextsIn(string code)
    {
        var found = new List<string>();
        for (var at = 0; at < code.Length;)
            if (code[at] == '/' && at + 1 < code.Length && code[at + 1] is '/' or '*')
            {
                var isLine = code[at + 1] == '/';
                at = code.IndexOf(isLine ? "\n" : "*/", at + 2, StringComparison.Ordinal) is >= 0 and var end ? end + (isLine ? 1 : 2) : code.Length;
            }
            else if (code[at] is '"' or '\'' or '`') { if (TextAt(code, ref at) is { } text) found.Add(text); }
            else at++;
        return found;
    }

    /// Goes to behind the last quote. Null when something is filled in, or it isn't right.
    private static string? TextAt(string code, ref int at)
    {
        var (quote, said, isKnown) = (code[at], new StringBuilder(), true);
        var isRaw = quote == '`' && code.AsSpan(0, at).TrimEnd().EndsWith("String.raw");
        for (at++; at < code.Length;)
        {
            var c = code[at++];
            if (c == quote) return isKnown ? said.ToString() : null;
            if (c == '\n' && quote != '`') return null;
            if (c == '$' && quote == '`' && at < code.Length && code[at] == '{')
            {
                isKnown = false;
                for (var depth = 0; at < code.Length;)
                    if (code[at] is '"' or '\'' or '`') TextAt(code, ref at);
                    else if (code[at] == '{') { depth++; at++; }
                    else if (code[at++] == '}' && --depth == 0) break;
            }
            else if (c == '\\' && isRaw) { said.Append(c); if (at < code.Length) said.Append(code[at++]); }
            else if (c == '\\') isKnown &= Escaped(code, ref at, said);
            // JavaScript reads every end of a line in such a text as one letter.
            else if (c == '\r' && quote == '`') { said.Append('\n'); if (at < code.Length && code[at] == '\n') at++; }
            else said.Append(c);
        }
        return null;
    }

    private static bool Escaped(string code, ref int at, StringBuilder said)
    {
        if (at == code.Length) return false;
        var c = code[at++];
        switch (c)
        {
            case 'n': said.Append('\n'); break;
            case 'r': said.Append('\r'); break;
            case 't': said.Append('\t'); break;
            case 'b': said.Append('\b'); break;
            case 'f': said.Append('\f'); break;
            case 'v': said.Append('\v'); break;
            case '\r': if (at < code.Length && code[at] == '\n') at++; break;
            case '\n': break;
            case 'x' or 'u':
                var isWide = c == 'u' && at < code.Length && code[at] == '{';
                var from = isWide ? at + 1 : at;
                var end = isWide ? code.IndexOf('}', from) : from + (c == 'x' ? 2 : 4);
                if (end < 0 || end > code.Length || !int.TryParse(code.AsSpan(from, end - from), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var letter)) return false;
                at = isWide ? end + 1 : end;
                // Half of a letter can stand alone, and the other half follows.
                if (letter is >= 0 and <= char.MaxValue) said.Append((char)letter);
                else if (Rune.IsValid(letter)) said.Append(new Rune(letter).ToString());
                else return false;
                break;
            case '0' when at == code.Length || !char.IsAsciiDigit(code[at]): said.Append('\0'); break;
            case >= '0' and <= '9': return false;
            default: said.Append(c); break;
        }
        return true;
    }
}
