using System.Diagnostics;
using System.Text.Json;

namespace OmniGraft.Core;

public static partial class Usage
{
    // The overrides, the message order and the field names follow CodexClient.swift in
    // Codex Account Switcher, (c) 2026 liuzhao1225, MIT.
    private static readonly string[] CodexArguments =
        ["app-server", "-c", "cli_auth_credentials_store=\"file\"", "-c", "features.plugins=false",
         "-c", "features.remote_plugin=false", "-c", "features.apps=false", "-c", "features.shell_snapshot=false"];

    internal static ProcessStartInfo CodexStart(Account account, string exe) => CommandStart(account, exe, CodexArguments);

    internal static Task<UsageReport> AskCodexAsync(ProcessStartInfo start, TimeSpan timeout, CancellationToken cancel,
        TimeSpan? timeToFinish = null) =>
        WithCommandAsync(start, timeout, "ChatGPT", async (process, stop) =>
        {
            await SendAsync("""{"method":"initialize","id":0,"params":{"clientInfo":{"name":"omnigraft","title":"OmniGraft","version":"0.1.0"}}}""");
            await AnswerAsync(0);
            await SendAsync("""{"method":"initialized","params":{}}""");
            await SendAsync("""{"method":"account/rateLimits/read","id":1,"params":{}}""");
            return ParseCodex(await AnswerAsync(1));

            async Task SendAsync(string message)
            {
                await process.StandardInput.WriteAsync((message + "\n").AsMemory(), stop);
                await process.StandardInput.FlushAsync(stop);
            }

            async Task<JsonElement> AnswerAsync(int id)
            {
                // A read already waiting on a pipe can't always be cancelled, so the wait is.
                while (await process.StandardOutput.ReadLineAsync(CancellationToken.None).AsTask().WaitAsync(stop) is { } line)
                    if (CodexAnswer(line, id) is { } answer) return answer;
                throw new GraftException("The ChatGPT command stopped before it reported usage. Update it, then try again.");
            }
        }, cancel, timeToFinish);

    /// The result, if this line answers that request. Log lines, notifications and other answers give null.
    internal static JsonElement? CodexAnswer(string line, int id)
    {
        if (JsonFields.Parse(line) is not { } message || message.Field("method") is not null
            || message.Field("id").Number() != id) return null;
        return message.Field("result")
            // The server's own words may name the account.
            ?? throw new GraftException("ChatGPT couldn't report usage. Check that this account is signed in with a ChatGPT plan, not an API key.");
    }

    internal static UsageReport ParseCodex(JsonElement result)
    {
        var limits = result.Field("rateLimitsByLimitId").Field("codex") ?? result.Field("rateLimits");
        var found = new List<Limit>();
        foreach (var name in new[] { "primary", "secondary" })
        {
            var window = limits.Field(name);
            if (window.Field("usedPercent").Number() is not { } used) continue;
            var minutes = window.Field("windowDurationMins").Number() ?? window.Field("durationMinutes").Number();
            found.Add(LimitFromUsed(DurationName(minutes), used, window.Field("resetsAt").Date(),
                minutes is > 0 and < 1_000_000 ? TimeSpan.FromMinutes(minutes.Value) : null));
        }
        return found.Count > 0 ? new(found, ChatGptPlan(limits.Field("planType").Text()), ParseSavedResets(result.Field("rateLimitResetCredits"))) : throw new GraftException("ChatGPT didn't report any limits for this account.");
    }

    /// Only counted. Using one is the person's choice, and is done in ChatGPT.
    private static SavedResets? ParseSavedResets(JsonElement? saved)
    {
        if (saved.Field("availableCount").Number() is not (>= 1 and <= 1000 and var count)) return null;
        return new((int)count, saved.Field("credits").Items().Where(c => c.Field("status").Text() == "available")
            .Select(c => c.Field("expiresAt").Date()).Where(d => d is not null).Min());
    }

    /// The names Codex itself shows. Null for a plan it has no name for.
    internal static string? ChatGptPlan(string? type) => type switch
    {
        "free" => "Free",
        "go" => "Go",
        "plus" => "Plus",
        "prolite" => "Pro 100",
        "pro" => "Pro 200",
        "promax" => "Pro 500",
        "team" => "Business",
        not null when type.StartsWith("self_serve_business") => "Business",
        "business" or "ent26" or "hc_consumption" or "law" or "finserv" => "Enterprise",
        not null when type.StartsWith("enterprise") => "Enterprise",
        not null when type.StartsWith("edu") => "Edu",
        _ => null,
    };

    internal static string DurationName(double? minutes) => minutes switch
    {
        null or <= 0 => "Usage",
        10080 => "Weekly",
        >= 2880 => $"{Math.Round(minutes.Value / 1440)}-day",
        _ when minutes % 60 == 0 => $"{minutes / 60}-hour",
        _ => $"{minutes}-minute",
    };
}
