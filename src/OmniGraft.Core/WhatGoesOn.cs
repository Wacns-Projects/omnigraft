using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>What happens when a session that stopped is only opened. Waits: nothing until the person writes. Later: nothing at once, but something in it begins by itself when its time has
/// come, which is certain to be ahead. GoesOn: work begins without a word from the person, in it or in another one. Unknown: that can't be told.</summary>
public enum Unasked { Waits, Later, GoesOn, Unknown }

/// <summary>Text says what goes on, in whole sentences, or why it can't be told. "" for Waits.</summary>
public sealed record WhatGoesOn(Unasked Kind, string Text)
{
    public static readonly WhatGoesOn Nothing = new(Unasked.Waits, "");
    /// Whether opening it is only that.
    public bool IsOnlyOpened => Kind is Unasked.Waits or Unasked.Later;
}

/// <summary>The one rule for "nothing goes on until the person writes", for every app. It reads what the opened command would read: settings, lists and the whole record. What can't be read
/// is Unknown and never Waits. The ways of the apps are from their documentation (Claude Code) and their public source (Codex, Kimi, Grok).</summary>
internal sealed class GoesOnRule(Func<string, string?> variable, Func<Account, IReadOnlyList<string>> optionsOf, Func<DateTimeOffset> now)
{
    /// Claude Code goes on by itself with a turn that was cut off when this is set.
    internal const string OfClaude = "CLAUDE_CODE_RESUME_INTERRUPTED_TURN";
    /// Of Claude Code from 2.1.330 on. Before, it was 7 days.
    private static readonly TimeSpan TasksLast = TimeSpan.FromDays(30);
    private static string FromConversations(string text) => $"{text} {Phrase.Of("Continue it from Conversations if you want that.")}";
    /// The terminal takes a moment to open, and the app to load.
    private static readonly TimeSpan Opens = TimeSpan.FromMinutes(2);

    private readonly Dictionary<string, (long Length, DateTime Written, Scheduled? Its)> scans = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="record">The file in which its turns begin and end.</param>
    /// <param name="folder">Where the terminal opens.</param>
    public WhatGoesOn Of(Chat chat, FileInfo record, string folder)
    {
        var app = chat.Home.Provider;
        var options = optionsOf(chat.Home);
        if (OptionWords.MayHoldMessage(app, options)) return new(Unasked.Unknown, Phrase.Of("The terminal options of this account may hold a message, which would be sent as soon as it opens. Look at them first."));
        try
        {
            return app switch
            {
                Provider.Claude => InClaude(chat, record, folder, options),
                Provider.ChatGpt => InCodex(chat, folder, options),
                Provider.Kimi => InKimi(record),
                Provider.Grok => InGrok(chat),
                _ => new(Unasked.Unknown, Phrase.Of($"OmniGraft can’t tell whether {Providers.Label(app)} would go on by itself, as opening it can do that.")),
            };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return Untold(Providers.Label(app)); }
    }

    private static WhatGoesOn Untold(string app) => new(Unasked.Unknown, FromConversations(Phrase.Of($"OmniGraft can’t read everything that tells whether {app} would go on by itself with it.")));

    /// False only when it certainly isn't there. File.Exists also says so for one that may not be looked at.
    private static bool MayBeThere(string file)
    {
        try { using var its = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); return true; }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return false; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
    }

    /// Lines of a record that name a task have to be read. One that is too long comes without its text.
    private static JsonDocument Parsed(ReadOnlyMemory<byte> line) => TokenRecords.Parse(line) ?? throw new InvalidDataException();

    /// The tasks that a record leaves scheduled, and whether a goal was set in it that nobody took away.
    private sealed record Scheduled(int Tasks, bool HasGoal);

    /// Null when it can't be read. What was scheduled can stand anywhere in the record, so all of it is read, once for as long as it stays the same.
    private Scheduled? Scan(FileInfo record, Func<Stream, Scheduled> read)
    {
        record.Refresh();
        if (scans.TryGetValue(record.FullName, out var known) && known.Length == record.Length && known.Written == record.LastWriteTimeUtc) return known.Its;
        try
        {
            using var stream = ChatFiles.Open(record.FullName, out _);
            var its = read(stream);
            scans[record.FullName] = (record.Length, record.LastWriteTimeUtc, its);
            return its;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return null; }
    }

    private static WhatGoesOn LaterOf(int tasks, string text) => tasks == 0 ? WhatGoesOn.Nothing : new(Unasked.Later, text);

    private static WhatGoesOn MayBeDue(int tasks, string app) => new(Unasked.Unknown, FromConversations(Phrase.Count(tasks, $"A task was scheduled in it, and its time may have passed. {app} would then start it as soon as it opens, without a message from you.",
        $"{MessageNumbers.Count(tasks):count} tasks were scheduled in it, and the time of one may have passed. {app} would then start it as soon as it opens, without a message from you.")));

    // Claude Code

    private WhatGoesOn InClaude(Chat chat, FileInfo record, string folder, IReadOnlyList<string> options)
    {
        if (IsSetToGoOn(chat, folder, options) is not { } isSet) return Untold("Claude Code");
        if (isSet) return new(Unasked.GoesOn, FromConversations(Phrase.Of("Claude Code is set to go on by itself with work that was cut off (CLAUDE_CODE_RESUME_INTERRUPTED_TURN), so this wouldn’t only open it.")));
        if (Scan(record, ReadClaude) is not { } its) return Untold("Claude Code");
        // It is there again after resuming. Its end is written in a way that isn't documented.
        if (its.HasGoal) return new(Unasked.Unknown, FromConversations(Phrase.Of("A goal was set in it with /goal. Claude Code can go on with a goal by itself, and OmniGraft can’t tell whether this one has ended.")));
        // Its documentation only says of the tasks in a session that they wait for their next time. Without a list in it, or with one that isn't known, it may be anything.
        var saved = Path.Combine(folder, ".claude", "scheduled_tasks.json");
        var ofProject = MayBeThere(saved) && (JsonFields.ReadFile(saved) is not { } list || list.Field("tasks") is not { ValueKind: JsonValueKind.Array } all || all.GetArrayLength() > 0);
        return ofProject ? new(Unasked.Unknown, FromConversations(Phrase.Of("The project has scheduled tasks, which Claude Code can start while a session is open there. OmniGraft can’t tell whether the time of one has passed.")))
            : LaterOf(its.Tasks, Phrase.Count(its.Tasks, $"A task was scheduled in it. Claude Code starts it by itself, without a message from you, at the next time it was set for, unless that has expired.",
                $"{MessageNumbers.Count(its.Tasks):count} tasks were scheduled in it. Claude Code starts them by itself, without a message from you, at the next time it was set for, unless that has expired."));
    }

    private Scheduled ReadClaude(Stream stream)
    {
        // By the ID of the call, with what its answer said, which has the ID of the task.
        var (tasks, goal) = (new Dictionary<string, string>(), false);
        // Calls that take one away, until their answer says that it is gone.
        var taken = new Dictionary<string, string>();
        TokenRecords.EachLine(stream, (line, _) =>
        {
            if (line.IsEmpty) throw new InvalidDataException();
            var text = line.Span;
            var isAnswer = (taken.Count > 0 || tasks.ContainsValue("")) && text.IndexOf("\"tool_result\""u8) >= 0;
            if (!isAnswer && text.IndexOf("\"CronCreate\""u8) < 0 && text.IndexOf("\"CronDelete\""u8) < 0 && text.IndexOf("/goal"u8) < 0 && text.IndexOf("/clear"u8) < 0) return true;
            using (var parsed = Parsed(line))
            {
                var entry = parsed.RootElement;
                if (entry.Field("isSidechain") is { ValueKind: JsonValueKind.True }) return true;
                if (ClaudeLine.CommandIn(entry) is { } command) goal = GoalAfter(command, goal);
                foreach (var part in entry.Field("message").Field("content").Items())
                    switch (part.Field("type").Text())
                    {
                        case "tool_use" when part.Field("name").Text() == "CronCreate" && part.Field("id").Text() is { } call:
                            // One that comes again and again has expired after its time.
                            if (part.Field("input").Field("recurring") is { ValueKind: JsonValueKind.False } || entry.Field("timestamp").Date() is not { } made || now() - made < TasksLast) tasks[call] = "";
                            break;
                        case "tool_use" when part.Field("name").Text() == "CronDelete" && part.Field("input").Field("id").Text() is { Length: >= 4 } gone && part.Field("id").Text() is { } call:
                            taken[call] = gone;
                            break;
                        case "tool_result" when part.Field("tool_use_id").Text() is { } call && taken.Remove(call, out var gone):
                            if (part.Field("is_error") is not { ValueKind: JsonValueKind.True })
                                foreach (var its in tasks.Where(t => t.Value.Contains(gone, StringComparison.OrdinalIgnoreCase)).ToList()) tasks.Remove(its.Key);
                            break;
                        case "tool_result" when part.Field("tool_use_id").Text() is { } call && tasks.ContainsKey(call):
                            if (part.Field("is_error") is { ValueKind: JsonValueKind.True }) tasks.Remove(call); else tasks[call] = $" {part.Field("content")}";
                            break;
                    }
            }
            return true;
        }, default);
        return new(tasks.Count, goal);
    }

    private static bool GoalAfter(string command, bool before)
    {
        var words = command.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries);
        return words is ["/clear", ..] ? false
            : words is not ["/goal", var what] ? before
            : what.Trim().ToLowerInvariant() is not ("clear" or "stop" or "off" or "reset" or "none" or "cancel");
    }

    /// The person's own settings can say it in several places. Null when one of them can't be read and none of the others says it.
    private bool? IsSetToGoOn(Chat chat, string folder, IReadOnlyList<string> options)
    {
        // An added account's terminal gets no variable of Windows that begins like this one.
        if (chat.Home.IsDefault && IsOn(variable(OfClaude))) return true;
        var places = new List<string> { Path.Combine(TokenRecords.Home(chat.Home), "settings.json") };
        // The project can be there still when the agent's own copy of it is gone.
        foreach (var its in new[] { chat.Folder, folder }.Where(f => f.Length > 0).Distinct()) places.AddRange([Path.Combine(its, ".claude", "settings.json"), Path.Combine(its, ".claude", "settings.local.json")]);
        // An organisation can set it for everybody here.
        var (files, texts) = ManagedSettings.Now();
        var own = new List<string>();
        // So can the options of the account, as a file or as a text of its own.
        for (var i = 0; i < options.Count; i++)
            if (options[i] == "--settings" && i + 1 < options.Count) Add(options[i + 1]);
            else if (options[i].StartsWith("--settings=", StringComparison.Ordinal)) Add(options[i]["--settings=".Length..]);
        var isUnread = false;
        foreach (var settings in places.Concat(files).Where(MayBeThere).Select(JsonFields.ReadFile).Concat(texts.Concat(own).Select(JsonFields.Parse)))
            if (settings is not { ValueKind: JsonValueKind.Object }) isUnread = true;
            else if (settings.Field("env").Field(OfClaude) is { } its && IsOn(its.ToString())) return true;
        return isUnread ? null : false;

        void Add(string value)
        {
            if (value.TrimStart().StartsWith('{')) own.Add(value); else places.Add(Path.Combine(folder, value));
        }
    }

    private static bool IsOn(string? value) => value is { Length: > 0 } and not "0" && !value.Equals("false", StringComparison.OrdinalIgnoreCase);

    /// Which of the places a session gets a variable from depends on the terminal. So one where it is on counts before one where it is off.
    internal static string? AnyOf(params string?[] places) => places.FirstOrDefault(IsOn) ?? places.FirstOrDefault(p => p is not null);

    // Codex

    private const string Interrupted = "codex-interrupted-v1:";

    /// Whoever opens a conversation goes on with a goal that is active, and sends what waits in its queue. The first Codex to open also starts the server in the background, which takes up
    /// again all that it had loaded when it was ended.
    private WhatGoesOn InCodex(Chat chat, string folder, IReadOnlyList<string> options)
    {
        var home = TokenRecords.Home(chat.Home);
        // One on another PC, or in the cloud, has its own.
        if (options.Any(o => o is "--remote" or "--cloud" || o.StartsWith("--remote=", StringComparison.Ordinal)) || IsElsewhere(chat.Home, home, folder, options)) return new(Unasked.Unknown, FromConversations(Phrase.Of("Codex is set to keep its goals and queues elsewhere, so OmniGraft can’t tell whether it would go on by itself.")));
        // A newer version can have moved them.
        if (new DirectoryInfo(home).EnumerateFiles("*.sqlite").Any(f => IsNewer(f.Name, "goals_") || IsNewer(f.Name, "queue_"))) return Untold("Codex");
        var saved = Path.Combine(home, "app-server-daemon", "loaded-threads.json");
        var (loaded, cut) = (new HashSet<string>(StringComparer.OrdinalIgnoreCase), new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        if (MayBeThere(saved))
        {
            if (JsonFields.ReadFile(saved) is not { ValueKind: JsonValueKind.Array } list) return Untold("Codex");
            foreach (var one in list.EnumerateArray())
            {
                if (((JsonElement?)one).Text() is not { } text) return Untold("Codex");
                if (!text.StartsWith(Interrupted, StringComparison.Ordinal)) loaded.Add(text);
                else if (JsonFields.Parse(text[Interrupted.Length..]).Field("interrupted") is { ValueKind: JsonValueKind.Object } its) cut.UnionWith(its.EnumerateObject().Select(p => p.Name));
                else return Untold("Codex");
            }
        }
        if (cut.Contains(chat.Id)) return new(Unasked.GoesOn, FromConversations(Phrase.Of("Codex’s server in the background was at work on it, and goes on with it by itself when Codex starts.")));
        var (goals, queued) = (GoalsIn(home), QueuedIn(home));
        if (goals.Contains(chat.Id)) return new(Unasked.GoesOn, FromConversations(Phrase.Of("It has a goal that is still active (/goal), and Codex goes on with it as soon as it opens.")));
        if (queued.Contains(chat.Id)) return new(Unasked.GoesOn, FromConversations(Phrase.Of("Messages wait in its queue, and Codex sends them as soon as it opens.")));
        var others = cut.Concat(loaded.Where(l => goals.Contains(l) || queued.Contains(l))).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        return others == 0 ? WhatGoesOn.Nothing
            : new(Unasked.GoesOn, FromConversations(Phrase.Count(others, $"Opening it can start Codex’s server in the background, which then goes on by itself with another conversation of this account.",
                $"Opening it can start Codex’s server in the background, which then goes on by itself with {MessageNumbers.Count(others):count} other conversations of this account.")));

        static bool IsNewer(string file, string list) => file.StartsWith(list, StringComparison.OrdinalIgnoreCase) && !file.Equals(list + "1.sqlite", StringComparison.OrdinalIgnoreCase);
    }

    /// As in its public source: the setting first, then the variable, and else its own folder. Where that leads isn't followed.
    private bool IsElsewhere(Account account, string home, string folder, IReadOnlyList<string> options) =>
        account.IsDefault && variable("CODEX_SQLITE_HOME") is { Length: > 0 } || options.Any(o => o.Contains("sqlite_home", StringComparison.Ordinal))
        || new[] { Path.Combine(home, "config.toml"), Path.Combine(folder, ".codex", "config.toml") }.Concat(Directory.Exists(home) ? Directory.EnumerateFiles(home, "*.config.toml") : []).Any(f => Toml.Read(f) is not { } its || its.ContainsKey("sqlite_home"));

    /// Codex makes the file when it first starts, so without it there is no goal that the opened one could find.
    private static HashSet<string> GoalsIn(string home) => IdsIn(Path.Combine(home, "goals_1.sqlite"), "SELECT thread_id FROM thread_goals WHERE status = 'active' AND thread_id NOT IN (SELECT thread_id FROM thread_goal_continuation_deferrals)");
    private static HashSet<string> QueuedIn(string home) => IdsIn(Path.Combine(home, "queue_1.sqlite"), "SELECT DISTINCT thread_id FROM queued_items");

    private static HashSet<string> IdsIn(string file, string sql)
    {
        if (!MayBeThere(file)) return [];
        using var list = Sqlite.Open(file);
        return list.Read(sql, r => r.Text(0) ?? "").ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    // Kimi. A goal that was active is paused when its session is opened again. A task whose time has passed starts at once. When the next one is, its record only says as a rule for the clock,
    // which isn't worked out here.

    private WhatGoesOn InKimi(FileInfo record) => Scan(record, ReadKimi) is not { } its ? Untold("Kimi") : its.Tasks > 0 ? MayBeDue(its.Tasks, "Kimi") : WhatGoesOn.Nothing;

    private static Scheduled ReadKimi(Stream stream)
    {
        var tasks = new HashSet<string>();
        TokenRecords.EachLine(stream, (line, _) =>
        {
            if (line.IsEmpty) throw new InvalidDataException();
            if (line.Span.IndexOf("\"cron."u8) < 0 && line.Span.IndexOf("\"forked\""u8) < 0) return true;
            using (var parsed = Parsed(line))
                switch (parsed.RootElement.Field("type").Text())
                {
                    case "cron.add": tasks.Add(parsed.RootElement.Field("task").Field("id").Text() ?? throw new InvalidDataException()); break;
                    case "cron.delete": tasks.ExceptWith(parsed.RootElement.Field("ids").Items().Select(i => ((JsonElement?)i).Text() ?? "")); break;
                    // A copy begins without them.
                    case "forked": tasks.Clear(); break;
                }
            return true;
        }, default);
        return new(tasks.Count, false);
    }

    // Grok. A goal that was active is paused, and a workflow is marked as interrupted, when its session is opened again.

    /// The same tasks that Grok itself names when it goes on with a session.
    private WhatGoesOn InGrok(Chat chat)
    {
        var file = Path.Combine(Path.GetDirectoryName(chat.File)!, "resources_state.json");
        if (!MayBeThere(file)) return WhatGoesOn.Nothing;
        if (JsonFields.ReadFile(file).Field("state") is not { ValueKind: JsonValueKind.Object } state) return Untold("Grok");
        var list = state.Field("grok_build.Scheduler").Field("tasks");
        if (state.Field("grok_build.Scheduler") is not null && list is not { ValueKind: JsonValueKind.Array }) return Untold("Grok");
        var tasks = list.Items().Where(t => !(t.Field("expiresAt").Date() <= now()) && (t.Field("recurring") is not { ValueKind: JsonValueKind.False } || t.Field("lastFiredAt") is null)).ToList();
        // One whose time has passed starts at once.
        return tasks.All(t => t.Field("lastFiredAt").Date() is { } last && t.Field("intervalSecs").Number() is > 0 and < 1e9 and var wait && last.AddSeconds(wait) > now() + Opens) ? LaterOf(tasks.Count, Phrase.Count(tasks.Count, $"A task was scheduled in it. Grok starts it by itself, without a message from you, when it is due.",
                $"{MessageNumbers.Count(tasks.Count):count} tasks were scheduled in it. Grok starts them by itself, without a message from you, when it is due.")) : MayBeDue(tasks.Count, "Grok");
    }
}

/// <summary>What a line of a record of Claude Code is.</summary>
internal static class ClaudeLine
{
    /// The command of the app that the person typed, such as "/model opus", or null.
    public static string? CommandIn(JsonElement line)
    {
        if (line.Field("type").Text() is not ("user" or "system")) return null;
        var content = line.Field("message").Field("content") ?? line.Field("content");
        var texts = content.Text() is { } one ? [one] : content.Items().Select(b => b.Field("text").Text()).OfType<string>();
        return texts.Select(AppText.Command).FirstOrDefault(c => c is not null);
    }
}
