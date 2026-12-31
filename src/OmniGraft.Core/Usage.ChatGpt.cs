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

    internal static ProcessStartInfo CodexStart(Account account, string exe, params string[] more) => CommandStart(account, exe, [.. CodexArguments, .. more]);

    private static async Task<UsageReport> ReadCodexAsync(Account account, Action take, CancellationToken cancel)
    {
        var start = CodexStart(account, Apps.FindCodexForLimits() ?? throw Apps.Missing(Provider.ChatGpt));
        take();
        if (!account.IsDefault) CodexSandbox.LockLogin(account.HomeDir!);
        return await AskCodexAsync(start, CommandTimeout, cancel, user: account);
    }

    internal static Task<UsageReport> AskCodexAsync(ProcessStartInfo start, TimeSpan timeout, CancellationToken cancel,
        TimeSpan? timeToFinish = null, Account? user = null) =>
        WithCommandAsync(start, timeout, "ChatGPT", async (process, stop) =>
        {
            var ask = await GreetAsync(process, null, Phrase.Of("The ChatGPT command stopped before it reported usage. Update it, then try again."), stop);
            return ParseCodex(await ask("account/rateLimits/read", new { }));
        }, cancel, timeToFinish, user: user);

    /// Sends one request to Codex's app server and hands back its result.
    internal delegate Task<JsonElement> Ask(string method, object parameters);

    private static async Task<Ask> GreetAsync(Process process, string? refused, string stopped, CancellationToken stop, bool tries = false)
    {
        var next = 0;
        var clientInfo = new { name = "omnigraft", title = "OmniGraft", version = "0.1.0" };
        await AskAsync("initialize", tries ? new { clientInfo, capabilities = new { experimentalApi = true } } : new { clientInfo });
        await SendAsync(new { method = "initialized", @params = new { } });
        return AskAsync;

        async Task<JsonElement> AskAsync(string method, object parameters)
        {
            var id = next++;
            await SendAsync(new { method, id, @params = parameters });
            // A read already waiting on a pipe can't always be cancelled, so the wait is.
            while (await process.StandardOutput.ReadLineAsync(CancellationToken.None).AsTask().WaitAsync(stop) is { } line)
                if (CodexAnswer(line, id, refused) is { } answer) return answer;
            throw new GraftException(stopped);
        }

        async Task SendAsync(object message)
        {
            await process.StandardInput.WriteAsync((JsonSerializer.Serialize(message) + "\n").AsMemory(), stop);
            await process.StandardInput.FlushAsync(stop);
        }
    }

    // A version of Codex that would delete a conversation from the account too, which can't be taken back, is told not to.
    private const string OnlyHere = "features.backend_first_thread_delete";

    /// Uses Codex's app server for something about its conversations. When it fails, Codex has ended by then, because until then
    /// it can still do what it was asked, such as delete. Tries: it is something that Codex calls experimental.
    internal static async Task<T> WithCodexAsync<T>(Func<string[], ProcessStartInfo> start, TimeSpan timeout, string refused, Func<Ask, Task<T>> use, Account? user = null, bool tries = false)
    {
        Task<string>? errors = null;
        var greeted = false;
        try { return await RunAsync(["-c", $"{OnlyHere}=false"]); }
        // Some versions stop at a setting they don't have, and those can't do that either.
        catch (GraftException) when (!greeted && errors is not null)
        {
            var said = "";
            try { said = await errors.WaitAsync(TimeSpan.FromSeconds(5)); }
            catch (Exception e) when (e is TimeoutException or IOException or InvalidOperationException) { }
            if (!said.Contains("unknown configuration field", StringComparison.OrdinalIgnoreCase) || !said.Contains(OnlyHere)) throw;
        }
        return await RunAsync([]);

        Task<T> RunAsync(string[] more) => WithCommandAsync(start(more), timeout, "Codex", async (process, stop) =>
        {
            var ask = await GreetAsync(process, refused, Phrase.Of("The Codex command stopped early. Update it, then try again."), stop, tries);
            greeted = true;
            return await use(ask);
        }, default, TimeSpan.FromSeconds(15), "answer", e => errors = e, user, untilItEnds: true);
    }

    /// Runs one command of Codex to its end, with a window for nobody. What it said isn't for showing, because it can name the account.
    internal static Task<(int Code, string Said, string Error)> RunCodexAsync(Account account, string exe, string[] args, TimeSpan patience, string late)
    {
        var errors = Task.FromResult("");
        // The limit of its own comes first, because only that one can say what it means.
        return WithCommandAsync(CommandStart(account, exe, args), patience + TimeSpan.FromSeconds(30), "Codex", async (process, stop) =>
        {
            process.StandardInput.Close();
            try
            {
                var said = await process.StandardOutput.ReadToEndAsync(CancellationToken.None).WaitAsync(patience, stop);
                await process.WaitForExitAsync(stop).WaitAsync(patience, stop);
                return (process.ExitCode, said, await errors.WaitAsync(patience, stop));
            }
            catch (TimeoutException) { throw new GraftException(late); }
            // Or it could still do it after the person was told that it failed and tried again.
        }, default, TimeSpan.FromSeconds(15), "take the message", e => errors = e, account, untilItEnds: true);
    }

    /// The result, if this line answers that request. Log lines, notifications and other answers give null.
    internal static JsonElement? CodexAnswer(string line, int id, string? refused = null)
    {
        if (JsonFields.Parse(line) is not { } message || message.Field("method") is not null
            || message.Field("id").Number() != id) return null;
        if (BlockedAccounts.Find(Provider.ChatGpt, message.Field("error").Field("message").Text()) is { } blocked) throw blocked;
        return message.Field("result")
            // The server's own words may name the account.
            ?? throw new GraftException(refused ?? Phrase.Of("ChatGPT couldn't report usage. Check that this account is signed in with a ChatGPT plan, not an API key."));
    }

    /// The name of the limit in money that a workspace sets for a person.
    internal const string PersonalSpending = "Personal spending";

    /// Why the service stopped the account. English, as it is saved and an assistant gets it too.
    private const string NoCredits = "The workspace has no credits left.", WorkspaceSpent = "The workspace has reached its spending limit.", Spent = "The spending limit has been reached.";
    /// The same for a person.
    public static string Said(string stopped) => stopped switch
    {
        NoCredits => Phrase.Of("The workspace has no credits left."),
        WorkspaceSpent => Phrase.Of("The workspace has reached its spending limit."),
        Spent => Phrase.Of("The spending limit has been reached."),
        _ => stopped,
    };

    /// What Codex wrote down in its newest conversations each time it got an answer.
    /// <param name="since">Another account was signed in there until then, so what was noted before isn't about this one.</param>
    internal static UsageReport ReadCodexNotes(string home, DateTimeOffset now, CancellationToken cancel, DateTimeOffset? since = null)
    {
        const int tail = 4 << 20;
        var folder = new DirectoryInfo(Path.Combine(home, "sessions"));
        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var file in folder.Exists ? folder.EnumerateFiles("rollout-*.jsonl", options).OrderByDescending(f => f.LastWriteTimeUtc).Take(20) : [])
        {
            cancel.ThrowIfCancellationRequested();
            (JsonElement Limits, DateTimeOffset At)? last = null;
            try
            {
                using var stream = ChatFiles.Open(file.FullName, out _);
                var cut = stream.Length > tail;
                if (cut) stream.Seek(-tail, SeekOrigin.End);
                TokenRecords.EachLine(stream, (line, _) =>
                {
                    if (cut) cut = false;
                    else if (line.Span.IndexOf("\"rate_limits\""u8) >= 0 && TokenRecords.Parse(line) is { } parsed)
                        using (parsed)
                        {
                            JsonElement? entry = parsed.RootElement;
                            // Models with limits of their own have an entry each.
                            if (entry.Field("payload").Field("type").Text() == "token_count" && entry.Field("payload").Field("rate_limits") is { ValueKind: JsonValueKind.Object } its
                                && its.Field("limit_id").Text() is null or "codex" && its.Field("primary") is not null && entry.Field("timestamp").Date() is { } at && !(at < since)) last = (its.Clone(), at);
                        }
                    return true;
                }, cancel);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { continue; }
            if (last is not { } found) continue;
            var limits = new List<Limit>();
            foreach (var name in new[] { "primary", "secondary" })
            {
                var window = found.Limits.Field(name);
                if (window.Field("used_percent").Number() is not { } used) continue;
                var minutes = window.Field("window_minutes").Number();
                var resets = window.Field("resets_at").Date() ?? (window.Field("resets_in_seconds").Number() is >= 0 and < 1e8 and var left ? found.At.AddSeconds(left) : null);
                // It has begun anew since, so nothing of it is used as far as is known here.
                limits.Add(LimitFromUsed(DurationName(minutes), resets <= now ? 0 : used, resets <= now ? null : resets, minutes is > 0 and < 1_000_000 ? TimeSpan.FromMinutes(minutes.Value) : null));
            }
            if (limits.Count > 0) return new(limits, ChatGptPlan(found.Limits.Field("plan_type").Text())) { AsOf = found.At };
        }
        throw new GraftException(Phrase.Of("Codex has noted no limits in this folder yet. It does so each time it is used there."));
    }

    internal static UsageReport ParseCodex(JsonElement result)
    {
        var byName = result.Field("rateLimitsByLimitId");
        var limits = byName.Field("codex") ?? result.Field("rateLimits");
        var found = CodexWindows(limits, null).ToList();
        // Code review and some models have limits of their own.
        if (byName is { ValueKind: JsonValueKind.Object } all)
            foreach (var other in all.EnumerateObject().Where(o => o.Name != "codex" && (byName.Field("codex") is not null || o.Name != limits.Field("limitId").Text())).OrderBy(o => o.Name, StringComparer.Ordinal).Take(20))
                foreach (var limit in CodexWindows(other.Value, ((JsonElement?)other.Value).Field("limitName").Text() ?? other.Name))
                    // Choices and notifications go by the name. Sorted by id, so that the names stay the same when the order doesn't.
                    found.Add(found.Any(f => f.Name == limit.Name) ? limit with { Name = $"{limit.Name} ({Tidy(other.Name)})" } : limit);
        // A script mustn't take one that can't be read for a limit there isn't.
        var unread = new[] { "primary", "secondary" }.Select(n => limits.Field(n)).Where(w => w is not null && w.Field("usedPercent").Number() is null).Select(w => DurationName(MinutesOf(w))).ToList();
        var personal = limits.Field("individualLimit");
        if (personal.Field("remainingPercent").Number() is { } left)
            found.Add(new(PersonalSpending, Math.Clamp(left, 0, 100), personal.Field("resetsAt").Date(), Extra: true));
        else if (personal is not null) unread.Add(PersonalSpending);
        return found.Count > 0 ? new(found, ChatGptPlan(limits.Field("planType").Text()), ParseSavedResets(result.Field("rateLimitResetCredits")))
        {
            Spending = ParseCredits(limits.Field("credits")), Allowance = result.Field("accountId").Text(), Unread = unread,
            SavedCount = result.Field("rateLimitResetCredits").Field("availableCount").Number() is >= 0 and <= 1000 and var count ? (int)count : null,
            Stopped = limits.Field("rateLimitReachedType").Text() switch
            {
                "workspace_owner_credits_depleted" or "workspace_member_credits_depleted" => NoCredits,
                "workspace_owner_usage_limit_reached" or "workspace_member_usage_limit_reached" => WorkspaceSpent,
                _ => limits.Field("spendControlReached") is { ValueKind: JsonValueKind.True } ? Spent : null,
            },
        } : throw new GraftException(Phrase.Of("ChatGPT didn't report any limits for this account."));
    }

    private static IEnumerable<Limit> CodexWindows(JsonElement? limits, string? of)
    {
        foreach (var name in new[] { "primary", "secondary" })
        {
            var window = limits.Field(name);
            if (window.Field("usedPercent").Number() is not { } used) continue;
            var minutes = MinutesOf(window);
            var length = DurationName(minutes);
            yield return LimitFromUsed(of is null ? length : $"{Tidy(of)} {(length == "Weekly" || length == "Usage" ? length.ToLowerInvariant() : length)}", used, window.Field("resetsAt").Date(),
                minutes is > 0 and < 1_000_000 ? TimeSpan.FromMinutes(minutes.Value) : null) with { Extra = of is not null, Covers = of is null ? null : Tidy(of) };
        }
    }

    private static double? MinutesOf(JsonElement? window) => window.Field("windowDurationMins").Number() ?? window.Field("durationMinutes").Number();

    /// Codex gives some limits no name but an id such as code_review.
    private static string Tidy(string name)
    {
        name = new string(name.Replace('_', ' ').Where(c => !char.IsControl(c)).Take(40).ToArray()).Trim();
        return name.Length == 0 ? "Other" : char.ToUpperInvariant(name[0]) + name[1..];
    }

    private static Spending? ParseCredits(JsonElement? credits)
    {
        if (credits.Field("unlimited") is { ValueKind: JsonValueKind.True }) return new(Unlimited: true);
        return credits.Field("hasCredits") is { ValueKind: JsonValueKind.True }
            && decimal.TryParse(credits.Field("balance").Text(), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var balance) && balance >= 0
            ? new(Balance: new(balance, null)) : null;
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
