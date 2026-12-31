using System.Buffers;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>Copies the record of a conversation for another PC, without what the agent was allowed to do and what the tool notes for itself. What was said stays as it was written.</summary>
internal abstract class ChatCleaner
{
    private static string Damaged => Phrase.Of("A record of this conversation is damaged.");
    private static readonly JsonWriterOptions Plain = new() { MaxDepth = 300, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static ChatCleaner For(Provider app) => app == Provider.Claude ? new ClaudeCleaner() : new CodexCleaner();

    /// Null leaves the line out. Otherwise it is written as it was, or by what comes back.
    protected abstract Action<Utf8JsonWriter>? Change(JsonElement line, Positions? positions);
    protected static readonly Action<Utf8JsonWriter> AsItWas = _ => { };
    protected abstract bool NeedsEachLine { get; }

    /// Returns what the first line says of a conversation of Codex. Seen gets where each line began, where it begins now and its number, and at last where they end.
    public JsonElement? Clean(Stream source, Stream target, Positions? positions, CancellationToken cancel, Action<long, long, long?>? seen = null)
    {
        JsonElement? about = null;
        var (isFirst, now) = (true, 0L);
        var whole = new Ended(source);
        var end = TokenRecords.EachLine(whole, (line, at) =>
        {
            using var parsed = line.IsEmpty ? null : TokenRecords.Parse(line);
            // The tool was stopped, or is still writing it. Nobody can read half a line.
            if (parsed is null && !line.IsEmpty && whole.WasOpen) { seen?.Invoke(at, now, null); return true; }
            if (parsed is not { RootElement: { ValueKind: JsonValueKind.Object } root }) return NeedsEachLine || line.IsEmpty ? throw new GraftException(Damaged) : true;
            if (isFirst && root.Field("type").Text() == "session_meta") about = root.Field("payload")?.Clone();
            isFirst = false;
            seen?.Invoke(at, now, (long?)root.Field("ordinal").Number());
            try
            {
                if (Change(root, positions) is not { } write) return true;
                if (write == AsItWas) { target.Write(line.Span); now += line.Length + 1; }
                else
                {
                    var made = new ArrayBufferWriter<byte>(line.Length + 512);
                    using (var writer = new Utf8JsonWriter(made, Plain)) write(writer);
                    target.Write(made.WrittenSpan);
                    now += made.WrittenCount + 1;
                }
            }
            // A name in it has half of a character, so it can't be told what it is.
            catch (InvalidOperationException) { throw new GraftException(Damaged); }
            target.WriteByte((byte)'\n');
            return true;
        }, cancel);
        seen?.Invoke(end, now, null);
        return about;
    }

    protected static void WriteAsItWas(JsonProperty part, Utf8JsonWriter to) => WriteAsItWas(part.Name, part.Value, to);
    protected static void WriteAsItWas(string name, JsonElement value, Utf8JsonWriter to)
    {
        to.WritePropertyName(name);
        to.WriteRawValue(value.GetRawText(), skipInputValidation: true);
    }
}

/// <summary>Ends the last line of a record where the tool didn't, so that it is read like the others.</summary>
internal sealed class Ended(Stream inner, bool closes = false) : ChatPackages.Through(inner)
{
    private byte last = (byte)'\n';
    /// Only once the last line is handed over, because all before it were read by then.
    public bool WasOpen { get; private set; }
    public override bool CanRead => true;
    public override int Read(Span<byte> part)
    {
        if (part.IsEmpty) return 0;
        if (Inner.Read(part) is > 0 and var read) { last = part[read - 1]; return read; }
        if (last == '\n') return 0;
        (part[0], last, WasOpen) = ((byte)'\n', (byte)'\n', true);
        return 1;
    }
    public override int Read(byte[] part, int start, int count) => Read(part.AsSpan(start, count));
    protected override void Dispose(bool disposing)
    {
        if (disposing && closes) Inner.Dispose();
        base.Dispose(disposing);
    }
}

internal sealed class ClaudeCleaner : ChatCleaner
{
    /// Lines that were left out, with the one each came after.
    private readonly Dictionary<string, string?> left = [];
    protected override bool NeedsEachLine => false;

    protected override Action<Utf8JsonWriter>? Change(JsonElement line, Positions? positions)
    {
        var (type, id) = (line.Field("type").Text(), line.Field("uuid").Text());
        if (type is "summary" or "custom-title" or "ai-title" or "last-prompt") return AsItWas;
        if (id is null) return null;
        if (type is not ("user" or "assistant" or "system" or "attachment") || type == "attachment" && !IsForAll(line.Field("attachment"))) { left[id] = After(line.Field("parentUuid").Text()); return null; }
        string[] parents = ["parentUuid", "logicalParentUuid"];
        if (!line.EnumerateObject().Any(p => p.Name == "permissionMode" || parents.Contains(p.Name) && p.Value.ValueKind == JsonValueKind.String && ((JsonElement?)p.Value).Text() is { } from && left.ContainsKey(from) || p.Name == "toolUseResult" && HasTools(p.Value))) return AsItWas;
        return to =>
        {
            to.WriteStartObject();
            foreach (var part in line.EnumerateObject())
                if (part.Name == "permissionMode") continue;
                else if (parents.Contains(part.Name) && ((JsonElement?)part.Value).Text() is { } from) to.WriteString(part.Name, After(from));
                else if (part.Name == "toolUseResult" && HasTools(part.Value))
                {
                    to.WriteStartObject(part.Name);
                    foreach (var its in part.Value.EnumerateObject()) if (its.Name != "allowedTools") WriteAsItWas(its, to);
                    to.WriteEndObject();
                }
                else WriteAsItWas(part, to);
            to.WriteEndObject();
        };
    }

    private string? After(string? id) => id is not null && left.TryGetValue(id, out var before) ? before : id;
    private static bool HasTools(JsonElement result) => result.ValueKind == JsonValueKind.Object && result.EnumerateObject().Any(p => p.Name == "allowedTools");
    /// The others say which tools need no question, and whose the account is.
    private static bool IsForAll(JsonElement? attachment) => attachment.Field("type").Text() is { } type && !type.StartsWith("auto_mode", StringComparison.Ordinal) && type is not ("command_permissions" or "credential_org")
        && !attachment!.Value.EnumerateObject().Any(p => p.Name == "allowedTools");
}

internal sealed class CodexCleaner : ChatCleaner
{
    private const string ReadOnly = """{"type":"managed","file_system":{"type":"restricted","entries":[{"path":{"type":"special","value":{"kind":"root"}},"access":"read"}]},"network":"restricted"}""";
    // Codex counts its lines.
    protected override bool NeedsEachLine => true;

    /// What was said and done, and what Codex counted. None of these gives a right back, and a tool may well have been asked for "permissions".
    private static bool IsTalk(JsonElement line)
    {
        // With two of the same name, Codex could take the other one.
        if (Repeats(line) || line.Field("payload") is { ValueKind: JsonValueKind.Object } its && Repeats(its)) throw new InvalidOperationException();
        return line.Field("type").Text() switch
        {
            "event_msg" => line.Field("payload").Field("type").Text() is { } kind && kind != "thread_settings_applied",
            "response_item" or "compacted" or "world_state" or "token_usage_record" or "inter_agent_communication" or "inter_agent_communication_metadata" or "dynamic_tools_updated"
                or "retained_context" or "security_risk_score" or "realtime_item" => true,
            _ => false,
        };
        static bool Repeats(JsonElement value) => value.EnumerateObject().GroupBy(p => p.Name).Any(g => g.Key is "type" or "payload" && g.Count() > 1);
    }

    protected override Action<Utf8JsonWriter>? Change(JsonElement line, Positions? positions) => IsTalk(line) || !HasRights(line) ? AsItWas : to => Write(line, to, positions);

    private static bool IsRight(string name) => name is "approval_policy" or "approvals_reviewer" or "requested_approvals_reviewer" or "history_base"
        || new[] { "permission", "sandbox", "workspace_roots", "capability_roots", "writable" }.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase));
    private static bool HasRights(JsonElement value) => value.ValueKind == JsonValueKind.Object ? value.EnumerateObject().Any(p => IsRight(p.Name) || HasRights(p.Value))
        : value.ValueKind == JsonValueKind.Array && value.EnumerateArray().Any(HasRights);

    /// Codex wants some of them to be there, and then it is what lets it read only and ask before the rest. By the newer name it goes first, and older versions know only the other.
    private static void Write(JsonElement value, Utf8JsonWriter to, Positions? positions)
    {
        if (value.ValueKind == JsonValueKind.Array)
        {
            to.WriteStartArray();
            foreach (var item in value.EnumerateArray()) Write(item, to, positions);
            to.WriteEndArray();
            return;
        }
        if (value.ValueKind != JsonValueKind.Object) { to.WriteRawValue(value.GetRawText(), skipInputValidation: true); return; }
        to.WriteStartObject();
        foreach (var part in value.EnumerateObject())
            switch (part.Name)
            {
                case "approval_policy": to.WriteString(part.Name, "on-request"); break;
                case "approvals_reviewer" or "requested_approvals_reviewer": to.WriteString(part.Name, "user"); break;
                case "sandbox_policy": to.WriteStartObject(part.Name); to.WriteString("type", "read-only"); to.WriteEndObject(); break;
                case "permission_profile": to.WritePropertyName(part.Name); to.WriteRawValue(ReadOnly); break;
                case "history_base" when part.Value.Field("end_byte_offset").Number() is { } offset:
                    to.WriteStartObject(part.Name);
                    foreach (var its in part.Value.EnumerateObject())
                        // Always as wide, so that the lines after it don't move again.
                        if (its.Name == "end_byte_offset") { to.WritePropertyName(its.Name); to.WriteRawValue($"{positions?.Of(part.Value) ?? (long)offset}".PadLeft(12), skipInputValidation: true); }
                        else WriteAsItWas(its, to);
                    to.WriteEndObject();
                    break;
                case "history_base": WriteAsItWas(part, to); break;
                case var name when IsRight(name): break;
                default: to.WritePropertyName(part.Name); Write(part.Value, to, positions); break;
            }
        to.WriteEndObject();
    }
}

/// <summary>Where the lines of a conversation's records begin after they were cleaned. A record of Codex that goes on from another one says where that one ends for it.</summary>
internal sealed class Positions
{
    private sealed record Lines(string Name, Dictionary<long, (long Now, long? Ordinal)> Begin);
    private readonly List<Lines> all = [];

    /// Null when none of them goes on from another, which is so for most.
    public static Positions? Of(IReadOnlyList<(string Place, Func<Stream> Open)> files, CancellationToken cancel)
    {
        var records = files.Where(f => f.Place.EndsWith(".jsonl", StringComparison.Ordinal)).ToList();
        if (!records.Any(f => GoesOn(f.Open))) return null;
        var its = new Positions();
        foreach (var (place, open) in records)
        {
            var begin = new Dictionary<long, (long, long?)>();
            using var source = open();
            new CodexCleaner().Clean(source, Stream.Null, null, cancel, (at, now, ordinal) => begin[at] = (now, ordinal));
            its.all.Add(new(place, begin));
        }
        return its;

        bool GoesOn(Func<Stream> open)
        {
            var found = false;
            using var stream = open();
            TokenRecords.EachLine(new Ended(stream), (line, _) => { using var parsed = TokenRecords.Parse(line); found = parsed?.RootElement.Field("payload").Field("history_base") is not null; return false; }, cancel);
            return found;
        }
    }

    public long Of(JsonElement from)
    {
        var (id, end, offset) = (from.Field("thread_id").Text(), (long?)from.Field("end_ordinal_exclusive").Number(), (long)from.Field("end_byte_offset").Number()!.Value);
        if (id is not null)
            foreach (var one in all.OrderByDescending(a => a.Name.EndsWith($"{id}.jsonl", StringComparison.OrdinalIgnoreCase)).Where(a => a.Name.Contains(id, StringComparison.OrdinalIgnoreCase)))
                if (one.Begin.TryGetValue(offset, out var its) && (its.Ordinal is null || its.Ordinal == end)) return its.Now;
        throw new GraftException(Phrase.Of("A record of this conversation goes on from a place that isn't there, so it is damaged."));
    }
}
