using System.Text;
using System.Text.Json;

namespace OmniGraft.Core;

public sealed partial class Exports
{
    /// Said in the records, which keep their English. The reader of a conversation says them in the language of the window.
    internal const string HiddenPicture = "A picture, which OmniGraft doesn’t show", Unnamed = "Something without a name", FileMark = "File: ";

    /// A conversation of a ChatGPT export in the shape claude.ai uses, so that one reader does for both. What it has to say is taken over as it is written there.
    /// Its messages hang in a tree by their parents, and Current is the last one of the version that was on screen.
    internal static (JsonElement Chat, string? Current) FromChatGpt(JsonElement chat)
    {
        var nodes = new Dictionary<string, JsonElement>();
        foreach (var node in chat.GetProperty("mapping").EnumerateObject()) nodes.TryAdd(node.Name, node.Value);
        var said = new Dictionary<string, string>();
        foreach (var (id, node) in nodes)
            if (node.Field("message") is { ValueKind: JsonValueKind.Object } message && PartsOf(message).ToList() is { Count: > 0 } parts)
                said[id] = $$"""{"uuid":{{Quoted(id)}},"parent_message_uuid":{{(Before(id) is { } parent ? Quoted(parent) : "\"start\"")}},"created_at":{{Raw(message.Field("create_time"))}},"sender":{{(IsPerson(message) ? "\"human\"" : "\"assistant\"")}},"content":[{{string.Join(',', parts)}}]}""";
        var text = $$"""{"uuid":{{Raw(chat.Field("conversation_id") ?? chat.Field("id"))}},"name":{{Raw(chat.Field("title"))}},"created_at":{{Raw(chat.Field("create_time"))}},"updated_at":{{Raw(chat.Field("update_time"))}},"chat_messages":[{{string.Join(',', said.Values)}}]}""";
        // Taken from what was read already, so that it can't be deeper than that was, but for what is around it here.
        using var made = JsonDocument.Parse(text, new() { MaxDepth = 270 });
        var current = chat.Field("current_node").Text();
        return (made.RootElement.Clone(), current is null || said.ContainsKey(current) ? current : Before(current));

        // Many hold nothing to show, and what follows them hangs from the one before.
        string? Before(string id)
        {
            for (var steps = 0; steps < nodes.Count && nodes.TryGetValue(id, out var node) && node.Field("parent").Text() is { } parent; steps++, id = parent)
                if (nodes.TryGetValue(parent, out var its) && its.Field("message") is { ValueKind: JsonValueKind.Object } message && PartsOf(message).Any()) return parent;
            return null;
        }
    }

    private static string Quoted(string text) => JsonSerializer.Serialize(text);
    private static string Raw(JsonElement? value) => value is { } v ? v.GetRawText() : "null";
    private static bool IsPerson(JsonElement message) => message.Field("author").Field("role").Text() == "user";
    private static bool IsEmpty(JsonElement? text) => string.IsNullOrWhiteSpace(ClaudeChats.Whole(text));

    /// The parts of a message as claude.ai would write them.
    private static IEnumerable<string> PartsOf(JsonElement message)
    {
        var (content, meta, role) = (message.Field("content"), message.Field("metadata"), message.Field("author").Field("role").Text());
        // What the app tells the model about the person and the day.
        if (role == "system" || meta.Field("is_visually_hidden_from_conversation") is { ValueKind: JsonValueKind.True }) yield break;
        var tool = role == "tool" ? message.Field("author").Field("name") : message.Field("recipient").Text() is null or "" or "all" ? null : message.Field("recipient");
        string Said(JsonElement? text) => role == "tool" ? $$"""{"type":"tool_result","content":{{Raw(text)}}}"""
            : tool is not null ? $$"""{"type":"tool_use","name":{{Raw(tool)}},"input":{"command":{{Raw(text)}} } }""" : $$"""{"type":"text","text":{{Raw(text)}}}""";
        static string Note(string name, JsonElement? text = null) => $$"""{"type":"note","title":{{Quoted(name)}},"text":{{(text is null ? "\"\"" : Raw(text))}}}""";

        var hasFiles = false;
        foreach (var file in meta.Field("attachments").Items())
            if (file.Field("name").Text() is { Length: > 0 } name) { hasFiles = true; yield return Note(FileMark + name); }
        var type = content.Field("content_type").Text() ?? "";
        switch (type)
        {
            case "text" or "multimodal_text":
                foreach (var part in content.Field("parts").Items())
                    if (part.ValueKind == JsonValueKind.String) { if (!IsEmpty(part)) yield return Said(part); }
                    else if (!IsEmpty(part.Field("text"))) yield return Said(part.Field("text"));
                    else if (part.Field("content_type").Text() is not { } kind) continue;
                    else if (kind != "image_asset_pointer") yield return Note(kind.Replace('_', ' '));
                    else if (!hasFiles) yield return Note(HiddenPicture);
                break;
            case "thoughts":
                foreach (var thought in content.Field("thoughts").Items())
                    if ((IsEmpty(thought.Field("content")) ? thought.Field("summary") : thought.Field("content")) is { } text && !IsEmpty(text)) yield return $$"""{"type":"thinking","thinking":{{Raw(text)}}}""";
                break;
            case "code" when !IsEmpty(content.Field("text")):
                yield return tool is null ? $$"""{"type":"tool_use","name":"code","input":{"command":{{Raw(content.Field("text"))}} } }""" : Said(content.Field("text"));
                break;
            case "execution_output" or "system_error" when !IsEmpty(content.Field("text")):
                yield return $$"""{"type":"tool_result","is_error":{{(type == "system_error" ? "true" : "false")}},"content":{{Raw(content.Field("text"))}}}""";
                break;
            case "tether_browsing_display" or "tether_quote":
                if ((content.Field("result") ?? content.Field("text")) is { } found && !IsEmpty(found)) yield return $$"""{"type":"tool_result","content":{{Raw(found)}}}""";
                break;
            // Only how long it thought, and what the person wrote about themselves.
            case "reasoning_recap" or "user_editable_context" or "model_editable_context" or "code" or "execution_output" or "system_error": break;
            // The format changes, and what isn't known is at least named.
            default: yield return Note(type.Length > 0 ? type.Replace('_', ' ') : Unnamed, content.Field("text")); break;
        }
    }
}
