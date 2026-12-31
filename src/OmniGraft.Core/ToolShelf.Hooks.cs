using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>A moment at which an app can run a command by itself.</summary>
/// <param name="When">The name in the file, which is the same in every language.</param>
/// <param name="HasTools">It can be only for some tools, such as those that change files.</param>
public sealed record HookMoment(string When, string Words, bool HasTools);

/// <summary>A hook to start from.</summary>
public sealed record HookExample(string Words, string When, string Tools, string Command);

/// Commands that run by themselves. Kimi keeps its own in config.toml, which is only read. By the docs of the makers of December 2026.
public sealed partial class ToolShelf
{
    private sealed record HookPlace(string? Name, string When, JsonObject Events, JsonArray Groups, JsonObject? Group, JsonArray Handlers, JsonObject Its)
    {
        public string Matcher => Text(Group?["matcher"]) ?? "";
        public string Key => Hash($"{Name}\n{When}\n{Matcher}\n{Its.ToJsonString()}");
        public string Does => Hash($"{When}\n{Matcher}\n{Its.ToJsonString()}");
        private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];
        /// OmniGraft keeps account of these itself, and Settings has the switch for them.
        public bool IsOwn => Its.ToJsonString() is var all && all.Contains("omnigraft.exe", StringComparison.OrdinalIgnoreCase) && (all.Contains(" hook codex ", StringComparison.Ordinal) || Text((Its["args"] as JsonArray)?.FirstOrDefault()) == "hook");
    }

    /// Of the two with tools in it, the command gets the tool and what it does.
    public static IReadOnlyList<HookMoment> Moments(Provider app)
    {
        HookMoment start = new("SessionStart", Phrase.Of("When a session starts"), false), before = new("PreToolUse", Phrase.Of("Before the assistant uses a tool"), true), after = new("PostToolUse", Phrase.Of("After the assistant used a tool"), true),
            done = new("Stop", Phrase.Of("When the assistant has answered"), false), sent = new("UserPromptSubmit", Phrase.Of("When you send a message"), false), asks = new("PermissionRequest", Phrase.Of("When it asks for a permission"), true),
            tells = new("Notification", Phrase.Of("When it wants to tell you something"), false), helper = new("SubagentStop", Phrase.Of("When a helper agent is done"), false), shorter = new("PreCompact", Phrase.Of("Before it shortens the conversation"), false),
            end = new("SessionEnd", Phrase.Of("When a session ends"), false);
        return app switch
        {
            Provider.Claude => [done, tells, asks, before, after, sent, helper, shorter, start, end],
            Provider.ChatGpt => [done, asks, before, after, sent, helper, shorter, start, end],
            Provider.Grok => [done, tells, before, after, sent, helper, shorter, start, end],
            Provider.Antigravity => [done, before, after, start],
            _ => [],
        };
    }

    /// Written so that every shell of the apps takes them: Git Bash, PowerShell and cmd.
    public static IReadOnlyList<HookExample> Examples(Provider app)
    {
        const string high = "powershell -NoProfile -Command \"[console]::beep(880,250)\"", low = "powershell -NoProfile -Command \"[console]::beep(440,400)\"";
        var its = new List<HookExample> { new(Phrase.Of("Play a sound when it has answered"), "Stop", "", high) };
        if (app is Provider.Claude or Provider.Grok) its.Add(new(Phrase.Of("Play a sound when it needs you"), "Notification", "", low));
        if (app == Provider.ChatGpt) its.Add(new(Phrase.Of("Play a sound when it needs you"), "PermissionRequest", "", low));
        // What such a command prints is given to the assistant.
        if (app is Provider.Claude or Provider.ChatGpt) its.Add(new(Phrase.Of("Tell it at the start which files have changes in Git"), "SessionStart", "", "git status --short"));
        if (app is Provider.Claude or Provider.Grok) its.Add(new(Phrase.Of("Tidy the code with Prettier after each change"), "PostToolUse", "Edit|Write", "npx prettier --write ."));
        return its;
    }

    private static string? HookFileOf(Account account) => account.Provider switch
    {
        Provider.Claude => Path.Combine(HomeOf(account), "settings.json"),
        Provider.ChatGpt => Path.Combine(HomeOf(account), "hooks.json"),
        Provider.Antigravity => Path.Combine(Config(account), "hooks.json"),
        // It reads every file of the folder, so those of the person stay as they are.
        Provider.Grok => Path.Combine(HomeOf(account), "hooks", "omnigraft.json"),
        _ => null,
    };

    private static IEnumerable<HookPlace> HooksIn(Provider app, JsonObject all)
    {
        if (app != Provider.Antigravity) return all["hooks"] is JsonObject events ? Of(null, events) : [];
        return all.Where(p => p.Value is JsonObject).SelectMany(p => Of(p.Key, (JsonObject)p.Value!));

        static IEnumerable<HookPlace> Of(string? name, JsonObject events)
        {
            foreach (var (when, value) in events)
            {
                if (value is not JsonArray groups) continue;
                foreach (var group in groups.OfType<JsonObject>())
                {
                    if (group["hooks"] is JsonArray handlers) { foreach (var its in handlers.OfType<JsonObject>()) yield return new(name, when, events, groups, group, handlers, its); }
                    // Antigravity has those without a tool straight in the list.
                    else if (group.ContainsKey("command")) yield return new(name, when, events, groups, null, groups, group);
                }
            }
        }
    }

    private static void Hooks(Account account, List<Tool> tools, List<string> unread)
    {
        if (account.Provider == Provider.Kimi)
        {
            var toml = Path.Combine(HomeOf(account), "config.toml");
            foreach (var its in (JsonOf(Toml.Read(toml)?.GetValueOrDefault("hooks")) as JsonArray ?? []).OfType<JsonObject>())
                tools.Add(new(ToolKind.Hook, Titled(Text(its["event"]) ?? "", Text(its["matcher"]) ?? ""), Program(Text(its["command"])), toml));
            return;
        }
        var file = HookFileOf(account)!;
        var folder = Path.GetDirectoryName(file)!;
        foreach (var one in account.Provider != Provider.Grok ? [file] : Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*.json").Take(Most) : [])
        {
            if (ReadJson(one) is not { } all) { unread.Add(one); continue; }
            foreach (var its in HooksIn(account.Provider, all))
                tools.Add(new(ToolKind.Hook, (its.Name is null ? "" : its.Name + ": ") + Titled(its.When, its.Matcher), Text(its.Its["command"]) is { } command ? Program(command) : Bare(Text(its.Its["url"]) ?? ""), one)
                {
                    Key = its.IsOwn ? "" : its.Key, Does = its.Does, MayHoldKeys = true, IsOn = its.Name is not null ? !IsFalse(its.Events["enabled"]) : IsTrue(all["disableAllHooks"]) ? false : null,
                });
        }
        static string Titled(string when, string which) => which is { Length: > 0 and < 60 } and not "*" ? $"{when} ({which})" : when;
    }

    /// <param name="tools">Which tools it is for, as the app writes them, or "" for all.</param>
    public void AddHook(Account to, string when, string tools, string command)
    {
        if (!CanAdd(to, ToolKind.Hook) || Moments(to.Provider).FirstOrDefault(m => m.When == when) is not { } moment) throw new GraftException(Phrase.Of("This can only be changed in the app itself."));
        (tools, command) = (moment.HasTools ? tools.Trim() : "", command.Trim());
        if (command.Length == 0) throw new GraftException(Phrase.Of("Type the command that should run."));
        if (command.AsSpan().IndexOfAny('\r', '\n') >= 0) throw new GraftException(Phrase.Of("Give the command on one line."));
        try { _ = new Regex(tools); }
        catch (ArgumentException) { throw new GraftException(Phrase.Of("The tools aren’t written as the app reads them. Put a | between two of them, such as Edit|Write.")); }
        RefuseUnlessFree(to, new(ToolKind.Hook, "", "", ""));
        Edit(HookFileOf(to)!, all => PutHook(to.Provider, all, null, when, tools, new() { ["type"] = "command", ["command"] = command }));
    }

    /// Hands back what it is in.
    private static JsonObject PutHook(Provider app, JsonObject all, string? name, string when, string matcher, JsonObject its)
    {
        if (HooksIn(app, all).Any(h => h.When == when && h.Matcher == matcher && JsonNode.DeepEquals(h.Its, its) && (name is null || h.Name == name))) throw new GraftException(Phrase.Of("This hook is there already, so nothing was changed."));
        JsonObject events;
        if (app == Provider.Antigravity)
        {
            if (name is null) for (var i = 1; all.ContainsKey(name = $"omnigraft-{i}"); i++) { }
            events = Inside(all, name);
        }
        else events = Inside(all, "hooks");
        if (events[when] is not JsonArray groups)
        {
            if (events[when] is not null) throw new GraftException(NotAsKnown);
            events[when] = groups = [];
        }
        if (app == Provider.Antigravity && !Moments(app).Any(m => m.When == when && m.HasTools)) { groups.Add((JsonNode)its); return events; }
        var group = new JsonObject();
        if (matcher.Length > 0) group["matcher"] = matcher;
        group["hooks"] = new JsonArray(its);
        groups.Add((JsonNode)group);
        return events;
    }

    private static HookPlace HookOf(Provider app, JsonObject all, Tool tool) => HooksIn(app, all).FirstOrDefault(h => h.Key == tool.Key) ?? throw new GraftException(Phrase.Of("It isn’t there any more."));

    private static void SwitchHook(Account account, Tool tool, bool on) => Edit(tool.Path, all => { var its = HookOf(account.Provider, all, tool); if (on) its.Events.Remove("enabled"); else its.Events["enabled"] = false; });

    private Action RemoveHook(Account account, Tool tool)
    {
        (string? Name, string When, string Matcher, JsonObject Its) was = (null, "", "", []);
        // Such as that it was switched off.
        JsonObject? rest = null;
        Edit(tool.Path, all =>
        {
            var its = HookOf(account.Provider, all, tool);
            was = (its.Name, its.When, its.Matcher, (JsonObject)its.Its.DeepClone());
            its.Handlers.Remove(its.Its);
            // What only held this one goes too.
            if (its.Group is { } group && its.Handlers.Count == 0) its.Groups.Remove(group);
            if (its.Groups.Count == 0) its.Events.Remove(its.When);
            if (its.Name is { } name && !its.Events.Any(e => e.Value is JsonArray)) { rest = (JsonObject)its.Events.DeepClone(); all.Remove(name); }
            else if (its.Name is null && its.Events.Count == 0) all.Remove("hooks");
        });
        return () => { RefuseUnlessFree(account, tool); Edit(tool.Path, all =>
        {
            var isNew = was.Name is not null && !all.ContainsKey(was.Name);
            var events = PutHook(account.Provider, all, was.Name, was.When, was.Matcher, (JsonObject)was.Its.DeepClone());
            if (isNew) foreach (var (key, value) in rest ?? []) events.TryAdd(key, value?.DeepClone());
        }); };
    }

    private static void CopyHook(Tool tool, Account from, Account to)
    {
        var its = HookOf(from.Provider, ReadJson(tool.Path) ?? throw new GraftException(Phrase.Of("It isn’t there any more.")), tool);
        Edit(HookFileOf(to)!, all =>
        {
            var events = PutHook(to.Provider, all, null, its.When, its.Matcher, (JsonObject)its.Its.DeepClone());
            if (its.Name is not null && IsFalse(its.Events["enabled"])) events["enabled"] = false;
        });
    }
}
