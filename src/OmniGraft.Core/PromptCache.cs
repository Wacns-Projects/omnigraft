using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>How long the service still keeps the text of a conversation that it has read, as its record says. Each reply that uses it begins the time again. At is when that reply was asked for,
/// as the record doesn't say when the service began it, and the time shown must never be too long.
/// Known for Claude Code alone: its records say of what was written whether it is kept for five minutes or an hour. Codex asks for a time and doesn't write it down, Kimi asks its
/// service for an estimate, and Grok and Antigravity record nothing about it.</summary>
public sealed record PromptCache(DateTimeOffset At, TimeSpan Lasts)
{
    public DateTimeOffset Until => At + Lasts;
    public bool IsKept(DateTimeOffset now) => Until > now;
    /// Soon enough to be worth a word: the last sixth of the time.
    public bool EndsSoon(DateTimeOffset now) => IsKept(now) && Until - now <= Lasts / 6;
}

/// <summary>Follows the lines of one record of Claude Code, oldest first.</summary>
internal sealed class PromptCacheReader
{
    private const int Tail = 2 << 20;

    /// What the end of the record says. Null for the other apps, and when it isn't known.
    public static PromptCache? Of(Chat chat)
    {
        if (chat.Home.Provider != Provider.Claude) return null;
        try
        {
            var cache = new PromptCacheReader();
            using var stream = ChatFiles.Open(chat.File, out _);
            var cut = stream.Length > Tail;
            if (cut) stream.Seek(-Tail, SeekOrigin.End);
            TokenRecords.EachLine(stream, (line, _) =>
            {
                if (cut) cut = false;
                else if (!line.IsEmpty && TokenRecords.Parse(line) is { } parsed) using (parsed) cache.Add(parsed.RootElement);
                return true;
            }, default);
            return cache.Result;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return null; }
    }

    private DateTimeOffset? at, before;
    private string? reply;
    private TimeSpan? lasts;

    /// Null when it isn't known, also after a change that the kept text is of no use for.
    public PromptCache? Result => at is { } then && lasts is { } time ? new(then, time) : null;

    public void Add(JsonElement line)
    {
        // Helpers have a cache of their own.
        if (line.Field("isSidechain") is { ValueKind: JsonValueKind.True }) return;
        // Made shorter: what was kept is of no use to the next message.
        if (line.Field("type").Text() == "system" && line.Field("subtype").Text() == "compact_boundary") { (at, lasts, reply) = (null, null, null); return; }
        // Each model has a cache of its own. Whether another one was chosen is only in words there.
        if (ClaudeLine.CommandIn(line) is { } command && (command == "/model" || command.StartsWith("/model ", StringComparison.Ordinal))) (at, lasts, reply) = (null, null, null);
        var (time, message) = (line.Field("timestamp").Date(), line.Field("message"));
        if (line.Field("type").Text() == "user") { before = time ?? before; return; }
        if (line.Field("type").Text() != "assistant") return;
        // A reply comes in several lines, also with results of tools between them. The line before the first of them asked for it.
        var isSame = message.Field("id").Text() is { } id && id == reply;
        var asked = isSame ? at : before is { } then && !(time < then) ? then : before is null ? null : time;
        (reply, before) = (message.Field("id").Text(), time ?? before);
        if (message.Field("usage") is not { } use || message.Field("model").Text() == "<synthetic>") return;
        var (written, read) = (use.Field("cache_creation_input_tokens").Number() ?? 0, use.Field("cache_read_input_tokens").Number() ?? 0);
        if (written <= 0 && read <= 0) { (at, lasts) = (null, null); return; }
        at = asked;
        if (written <= 0) return;
        // With both, nobody can say which one holds the conversation, so the shorter one counts.
        var kinds = use.Field("cache_creation");
        lasts = kinds.Field("ephemeral_5m_input_tokens").Number() > 0 ? TimeSpan.FromMinutes(5) : kinds.Field("ephemeral_1h_input_tokens").Number() > 0 ? TimeSpan.FromHours(1) : null;
    }
}
