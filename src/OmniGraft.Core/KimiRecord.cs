using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>Writes the record of an agent of Kimi for another account, without what only holds in the first one: the instructions of its organization and the rights that were given in the session.
/// Kimi takes both from the record when it opens a session. Lines are changed where they are and never left out, as others count them. By the public source of 2.11.1.</summary>
internal static partial class KimiRecord
{
    /// Everything that 2.11.1 writes, and what older versions called two of them. Another line could hold what must not go along.
    private static readonly HashSet<string> Known = [.. ("metadata auto_review.ancestry_recorded auto_review.decision changeNotifier.snapshot config.update context.append_loop_event context.append_message context.apply_compaction context.clear context.undo "
        + "cron.add cron.cursor cron.delete environment.set_binding file_history.checkpoint file_history.tracked forked full_compaction.begin full_compaction.cancel full_compaction.complete goal.account_usage goal.clear goal.continuation goal.create goal.update "
        + "interaction.request interaction.resolved interruptionReminder.recorded interruptionReminder.requested llm.request llm.tools_snapshot mcp.server_failed mcp.server_failure_resolved mcp.tools_discovered permission.record_approval_result permission.set_mode "
        + "plan_mode.cancel plan_mode.enter plan_mode.exit plan.revision plugin.session_start profile.bind prompt.aborted prompt.completed prompt.steered subagent.cancelled subagent.completed subagent.failed subagent.spawned subagent.started swarm_mode.enter swarm_mode.exit "
        + "task.started task.terminated tool_select.initialized tool_select.tools_changed tools.register_user_tool tools.reset_active_tools tools.set_active_tools tools.settled tools.unregister_user_tool tools.update_store tower_mode.enter tower_mode.exit "
        + "turn.cancel turn.ended turn.prompt turn.steer usage.record").Split(' ')];
    private static readonly string[] Versions = ["1.0", "1.1", "1.2", "1.3", "1.4", "1.5"];
    private static readonly JsonSerializerOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, MaxDepth = 512 };

    /// Kimi escapes the text of the organization, so none of these signs is in it.
    [GeneratedRegex(@"# Organization Instructions\n\nCRITICAL: [^<]*<organizationInstructions>\n[^<]*\n</organizationInstructions>(\n\n)?", RegexOptions.CultureInvariant)]
    private static partial Regex Section();

    /// What an organization told Kimi, or null. The session has it beside its records too.
    public static string? OrganizationIn(JsonNode? snapshot) => snapshot switch
    {
        null => null,
        JsonObject its when its.All(p => p.Key == "organizationInstructions" && (p.Value is null || p.Value.GetValueKind() == JsonValueKind.String)) => its["organizationInstructions"]?.GetValue<string>().Trim() is { Length: > 0 } text ? text : null,
        _ => throw Unknown(),
    };

    /// Whether the instructions were in it. The file is on the disk when this returns.
    public static bool Write(string from, string to, string agent, string? organization, CancellationToken cancel)
    {
        var found = false;
        using var reader = new StreamReader(from, new UTF8Encoding(false, throwOnInvalidBytes: true));
        using var stream = new FileStream(to, FileMode.CreateNew, FileAccess.Write);
        using var writer = new StreamWriter(stream, new UTF8Encoding(false, throwOnInvalidBytes: true)) { NewLine = "\n" };
        try
        {
            while (reader.ReadLine() is { } line)
            {
                cancel.ThrowIfCancellationRequested();
                writer.WriteLine(Changed(line, organization, ref found));
            }
            writer.WriteLine(JsonSerializer.Serialize(new { type = "forked", agentId = agent, time = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() }));
            writer.Flush();
        }
        // Text that isn't whole.
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException) { throw Unknown(); }
        stream.Flush(flushToDisk: true);
        return found;
    }

    private static string Changed(string line, string? organization, ref bool found)
    {
        string? type;
        // Of a name that is there twice, Kimi takes the last one.
        using (var its = JsonDocument.Parse(line, new() { AllowDuplicateProperties = false, MaxDepth = 512 }))
        {
            type = ((JsonElement?)its.RootElement).Field("type").Text();
            if (type is null || !Known.Contains(type) || type == "metadata" && !Versions.Contains(((JsonElement?)its.RootElement).Field("protocol_version").Text())) throw Unknown();
        }
        if (type is not ("permission.set_mode" or "permission.record_approval_result" or "auto_review.ancestry_recorded" or "profile.bind" or "config.update" or "llm.request")) return line;
        var record = JsonNode.Parse(line, documentOptions: new() { MaxDepth = 512 })!.AsObject();
        switch (type)
        {
            case "permission.set_mode": record["mode"] = "manual"; break;
            case "permission.record_approval_result":
                // Older versions had no rule, and Kimi makes one from the scope.
                record.Remove("sessionApprovalRule");
                (record["result"] as JsonObject ?? throw Unknown()).Remove("scope");
                break;
            case "auto_review.ancestry_recorded": (record["authorization"], record["callDecisions"]) = (new JsonArray(), new JsonObject()); break;
            default:
                if (record["systemPrompt"] is not { } prompt) return line;
                var text = prompt.GetValue<string>();
                var rest = Section().Replace(text, "");
                if (rest.Contains("organizationInstructions>", StringComparison.OrdinalIgnoreCase) || rest.Contains("# Organization Instructions", StringComparison.OrdinalIgnoreCase)
                    || organization is not null && (rest.Contains(organization, StringComparison.Ordinal) || rest.Contains(Escaped(organization), StringComparison.Ordinal))) throw Bound();
                if (rest.Length == text.Length) return line;
                (record["systemPrompt"], found) = (rest, true);
                break;
        }
        return record.ToJsonString(Plain);
    }

    private static string Escaped(string text) => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    public static GraftException Unknown() => new(Phrase.Of("Another version of Kimi saved this conversation, so OmniGraft can't copy it."));
    public static GraftException Bound() => new(Phrase.Of("An organization gave Kimi instructions for this conversation, and OmniGraft can't be sure to leave them out. So it wasn't copied."));
}
