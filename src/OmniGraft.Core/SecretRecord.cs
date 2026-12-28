using System.Text;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>Looks through one record of a conversation: what the conversation shows, and also what is only saved with it, such as a file that was mentioned or a long
/// output in a file of its own. A line that is damaged is searched as plain text, and then the record counts as not read to the end.</summary>
internal sealed class SecretRecord(Chat chat, Chat main, SecretMarks marks, SecretMissing missing)
{
    // What a find is in that isn't shown in the conversation. The place is then the nearest one that is.
    internal const string OfHelper = "helper agent", Loose = "file beside the conversations";
    internal const string Attached = "attached file", LongOutput = "long output", Damaged = "damaged part", NotShown = "saved with the conversation, but not shown";
    private const int LongestTail = 16 << 20, LongestFile = 64 << 20;
    /// The folders in which the apps keep what a command printed.
    private static readonly string[] Outputs = ["tool-results", "tasks", "terminal", "mcp", "steps"];
    private static readonly TimeSpan StillWriting = TimeSpan.FromMinutes(2);

    private readonly Dictionary<string, SecretHit> hits = [];
    /// Of those that aren't shown, where to look for the nearest step: a line, or the first one that names a file.
    private readonly Dictionary<string, (string File, long Offset, string Name)> near = [];

    public Chat Chat => chat;
    /// The conversation it belongs to, or itself.
    public Chat Main => main;
    /// Whether the app has the conversation in its list, so that it can be opened by its id.
    public bool IsListed { get; init; }
    /// A file that belongs to no conversation, which is then all there is to read.
    public bool IsLoose { get; init; }
    /// What is saved with it in files of their own.
    public List<(FileInfo File, bool IsOutput)> Beside { get; } = [];
    public static bool IsOutput(string path) => path.Split('\\').Any(p => Outputs.Contains(p, StringComparer.OrdinalIgnoreCase));
    /// The secrets themselves, until the titles are cleaned.
    public HashSet<string> Values { get; } = [];
    public IReadOnlyDictionary<string, SecretHit> Hits => hits;

    /// Whatever can't be read is counted, and never ends the rest. What went wrong isn't told, as it could quote the text.
    public void Read(Action<double> tell, CancellationToken cancel)
    {
        var isRead = false;
        if (!IsLoose)
            try { ReadRecord(tell, cancel); isRead = true; }
            // Deleted meanwhile. One that never had a record is named by its folder.
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException && Path.HasExtension(chat.File) && !File.Exists(chat.File)) { }
            catch (Exception e) when (e is not OperationCanceledException) { missing.Unread(chat.File); }
        foreach (var (file, isOutput) in Beside)
        {
            cancel.ThrowIfCancellationRequested();
            try { ReadBeside(file, isOutput, cancel); }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { }
            catch (Exception e) when (e is not OperationCanceledException) { missing.Unread(file.FullName); }
        }
        if (near.Count == 0 || !isRead) return;
        try { FindSteps(cancel); }
        // Then a find has only its conversation.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private void ReadRecord(Action<double> tell, CancellationToken cancel)
    {
        var reader = ChatReader.For(chat.Home);
        (reader.Joins, reader.Cancel) = (false, cancel);
        var parts = reader.Parts(chat);
        // Antigravity can have a conversation without a record.
        if (parts.Count == 0) missing.Unread(chat.File);
        var run = new Run(this);
        for (var i = 0; i < parts.Count; i++)
        {
            var (part, stepsOf, told, ended) = (parts[i], reader.Steps(parts[i]), 0L, false);
            using var stream = ChatFiles.Open(part.File, out var raw);
            var read = TokenRecords.EachLine(stream, (line, offset) =>
            {
                cancel.ThrowIfCancellationRequested();
                if (offset >= part.End) { ended = true; return false; }
                if (raw.Length > 0 && raw.Position - told > 1 << 22) { told = raw.Position; tell((i + (double)told / raw.Length) / parts.Count); }
                // One that is too long comes without its text.
                if (line.IsEmpty) { missing.Unread(part.File); return true; }
                // The reader may have to see each line, also when nothing is in it.
                var (isPiece, hasSteps) = (reader.IsPiece(line.Span), reader.MayHoldSteps(line.Span));
                if (!isPiece && hasSteps) run.End();
                if (isPiece || SecretRules.MayHold(line.Span)) ended = !Look(line, offset, isFinished: true, hasSteps);
                return !ended;
            }, cancel);
            run.End();
            // The app may be writing the last line just now. If it isn't, the line was cut off.
            if (ended || part.End < long.MaxValue || part.Until < long.MaxValue) continue;
            if (!ReferenceEquals(stream, raw)) { if (HasMore(part.File, read)) missing.Unread(part.File); continue; }
            if (raw.Length - read is not (> 0 and var left)) continue;
            var rest = new byte[Math.Min(left, LongestTail)];
            raw.Seek(read, SeekOrigin.Begin);
            var length = raw.ReadAtLeast(rest, rest.Length, throwOnEndOfStream: false);
            if (left > LongestTail) missing.Unread(part.File);
            var (tail, isFinished) = (rest.AsMemory(0, length), DateTime.UtcNow - File.GetLastWriteTimeUtc(part.File) > StillWriting);
            if (SecretRules.MayHold(tail.Span)) Look(tail, read, isFinished, hasSteps: false);
            // What was cut off could have held one.
            else if (isFinished && !tail.Span.Trim(" \t\r\n"u8).IsEmpty)
                using (var whole = TokenRecords.Parse(tail)) if (whole is null) missing.Unread(part.File);

            // False when the conversation goes on in another part from here.
            bool Look(ReadOnlyMemory<byte> line, long offset, bool isFinished, bool hasSteps)
            {
                if (TokenRecords.Parse(line) is not { } parsed)
                {
                    if (isFinished) missing.Unread(part.File);
                    Add(Encoding.UTF8.GetString(line.Span), null, Damaged, (part.File, offset, ""));
                    return true;
                }
                using (parsed)
                {
                    var root = parsed.RootElement;
                    if (ChatFiles.IsAfter(root, part)) return false;
                    var at = AtOf(root);
                    if (hasSteps && reader.PieceOf(root) is var (kind, text)) { run.Add(kind, text, new(part.File, offset, 0), at); return true; }
                    var number = 0;
                    if (hasSteps) foreach (var step in stepsOf(root)) Add(step with { Place = new(part.File, offset, number++) });
                    var what = chat.Helper is null && root.Field("isSidechain") is { ValueKind: JsonValueKind.True } ? OfHelper : root.Field("type").Text() == "attachment" ? Attached : NotShown;
                    Walk(root, "", at, what, (part.File, offset, ""));
                }
                return true;
            }
        }
    }

    /// Milliseconds, seconds or a text, each app in its own way.
    private static DateTimeOffset? AtOf(JsonElement line) => (line.Field("timestamp") ?? line.Field("created_at")).Date()
        ?? (line.Field("time").Number() is > 0 and < 253402300799000 and var time ? DateTimeOffset.FromUnixTimeMilliseconds((long)time) : null);

    public void Add(ChatStep step) { foreach (var (match, mark) in In(step.Text)) Show(match, mark, step.Kind, step.Place, step.At); }

    private void Show(SecretMatch match, string mark, StepKind kind, StepPlace place, DateTimeOffset? at)
    {
        near.Remove(mark);
        hits[mark] = hits.TryGetValue(mark, out var before) && before.Aside.Length == 0 ? before with { Times = before.Times + 1 }
            : new(match.Kind, match.Shown, mark, chat, "", kind, place, at ?? chat.Last, 1);
    }

    /// A reply that was saved in pieces. A secret can lie across two of them, and one that is cut in two would look like another.
    private sealed class Run(SecretRecord its)
    {
        private const int Longest = 4 << 20;
        private readonly StringBuilder text = new();
        private readonly List<(StepPlace Place, DateTimeOffset? At)> pieces = [];
        /// Where each ends in the text without its escapes. One that was cut in two moves it by a few letters, which at worst names the piece beside it.
        private readonly List<int> ends = [];
        private int length;
        private StepKind kind;

        public void Add(StepKind kind, string piece, StepPlace place, DateTimeOffset? at)
        {
            if (kind != this.kind || text.Length > Longest) End();
            this.kind = kind;
            text.Append(piece);
            length += SecretRules.Undone(piece).Length;
            // One without a word is no step.
            if (string.IsNullOrWhiteSpace(piece)) return;
            pieces.Add((place, at));
            ends.Add(length);
        }

        public void End()
        {
            if (pieces.Count > 0)
            {
                foreach (var (match, mark) in its.In(text.ToString()))
                {
                    var from = ends.BinarySearch(match.Value.Start.Value + 1);
                    from = Math.Min(from < 0 ? ~from : from, pieces.Count - 1);
                    its.Show(match, mark, kind, pieces[from].Place, pieces[from].At);
                }
            }
            text.Clear();
            pieces.Clear();
            ends.Clear();
            length = 0;
        }
    }

    /// Only what isn't found in the conversation itself, as much of that is saved twice.
    private void Add(string text, DateTimeOffset? at, string what, (string File, long Offset, string Name) where)
    {
        foreach (var (match, mark) in In(text))
            if (hits.TryAdd(mark, new(match.Kind, match.Shown, mark, chat, "", StepKind.Note, new(where.File, where.Offset, 0), at ?? chat.Last, 1) { Aside = what })) near[mark] = where;
    }

    private IEnumerable<(SecretMatch Match, string Mark)> In(string text)
    {
        text = SecretRules.Undone(text);
        foreach (var match in SecretRules.In(text))
        {
            var value = SecretRules.Same(match.Kind, text[match.Value]);
            Values.Add(value);
            yield return (match, marks.Of(value));
        }
    }

    /// Every text of a line with its name, as { "password": "…" } is one too. Long data without a sense, such as of a picture, is left out.
    private void Walk(JsonElement value, string name, DateTimeOffset? at, string what, (string File, long Offset, string Name) where)
    {
        if (value.ValueKind == JsonValueKind.Object) foreach (var part in value.EnumerateObject()) Walk(part.Value, NameOf(part), at, what, where);
        else if (value.ValueKind == JsonValueKind.Array) foreach (var part in value.EnumerateArray()) Walk(part, name, at, what, where);
        else if (value.ValueKind == JsonValueKind.String && name is not ("signature" or "encrypted_content") && ((JsonElement?)value).Text() is { } text && !IsPacked(text) && !(name is "data" or "image_url" && IsBytes(text))) Add($"{name}: {text}", at, what, where);
    }
    /// A picture inside an address.
    private static bool IsPacked(string text) => text.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && text.AsSpan(0, Math.Min(text.Length, 200)).Contains(";base64,", StringComparison.OrdinalIgnoreCase);
    /// A picture or another file, written with letters and digits alone.
    private static bool IsBytes(string text) => text.Length >= 256 && text.All(c => char.IsAsciiLetterOrDigit(c) || c is '+' or '/' or '=' or '-' or '_' or '\r' or '\n');
    private static string NameOf(JsonProperty part)
    {
        try { return part.Name; }
        catch (InvalidOperationException) { return ""; } // half a character
    }

    /// Whether a packed record goes on behind its last whole line.
    private static bool HasMore(string file, long read)
    {
        using var stream = ChatFiles.Open(file, out _);
        var part = new byte[1 << 16];
        long all = 0;
        while (all <= read && stream.Read(part) is > 0 and var more) all += more;
        return all > read;
    }

    /// Pictures and archives are left out, and all else is taken for text.
    private void ReadBeside(FileInfo file, bool isOutput, CancellationToken cancel)
    {
        if (SecretFiles.Read(file.FullName, LongestFile) is not var (text, isWhole)) return;
        if (!isWhole) missing.Unread(file.FullName);
        // The conversation names it by this, if at all.
        var name = Path.GetFileNameWithoutExtension(file.Name) switch { "output" => file.Directory!.Name, { Length: >= 6 } its => its, _ => file.Name };
        var isLines = file.Name.Contains(".jsonl", StringComparison.OrdinalIgnoreCase);
        while (!text.IsEmpty)
        {
            cancel.ThrowIfCancellationRequested();
            var end = isLines && text.Span.IndexOf((byte)'\n') is >= 0 and var at ? at + 1 : text.Length;
            LookAt(text[..end], isLines || file.Extension.Equals(".json", StringComparison.OrdinalIgnoreCase));
            text = text[end..];
        }

        void LookAt(ReadOnlyMemory<byte> part, bool isJson)
        {
            if (!SecretRules.MayHold(part.Span)) return;
            var (what, where) = (IsLoose ? Loose : isOutput ? LongOutput : NotShown, (chat.File, 0L, name));
            if (!isJson || TokenRecords.Parse(part) is not { } parsed) Add(Encoding.UTF8.GetString(part.Span), file.LastWriteTimeUtc, what, where);
            else using (parsed) Walk(parsed.RootElement, "", AtOf(parsed.RootElement) ?? file.LastWriteTimeUtc, what, where);
        }
    }

    /// The conversation can only be opened at something that it shows.
    private void FindSteps(CancellationToken cancel)
    {
        foreach (var (mark, where) in near.Where(n => n.Value.Name.Length > 0).ToList())
        {
            var name = Encoding.UTF8.GetBytes(where.Name);
            using var stream = ChatFiles.Open(where.File, out _);
            TokenRecords.EachLine(stream, (line, offset) =>
            {
                if (line.Span.IndexOf(name) < 0) return true;
                near[mark] = (where.File, offset, "");
                return false;
            }, cancel);
        }
        var (first, best, reader) = ((StepPlace?)null, new Dictionary<string, StepPlace>(), ChatReader.For(chat.Home));
        reader.Joins = false;
        ChatFiles.EachStep(chat, null, step =>
        {
            first ??= step.Place;
            foreach (var (mark, where) in near) if (step.Place.File == where.File && step.Place.Offset <= where.Offset) best[mark] = step.Place;
            return true;
        }, null, cancel, reader: reader);
        foreach (var mark in near.Keys) if ((best.TryGetValue(mark, out var place) ? place : first) is { } nearest) hits[mark] = hits[mark] with { Place = nearest };
    }
}
