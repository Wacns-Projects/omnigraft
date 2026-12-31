using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OmniGraft.Core;

public enum ToolKind { Server, Skill, Command, Agent, Plugin, Hook, Instructions, Memory }

/// <summary>Something an account's assistant works with: a connected tool (MCP server), a skill, a command, a helper agent, a plugin, a hook, or a file that tells it how to work.</summary>
/// <param name="What">In a few words what it is. Never a key: of a server only the program or the address without what follows it.</param>
/// <param name="Path">The file or folder it is in.</param>
public sealed record Tool(ToolKind Kind, string Name, string What, string Path)
{
    /// Null where the app has no switch for it, or OmniGraft doesn't know.
    public bool? IsOn { get; init; }
    /// In a folder that all accounts of this Windows user read, so a change there is one for all.
    public bool IsShared { get; init; }
    /// Of the Claude app and not of Claude Code.
    public bool IsOfApp { get; init; }
    /// The names of what it hands over, such as a key. Never the values.
    public IReadOnlyList<string> Hands { get; init; } = [];
    /// It can hold a key somewhere, so it isn't copied without a word.
    public bool MayHoldKeys { get; init; }
}

/// <summary>What was found for an account, and the files that couldn't be read.</summary>
public sealed record ToolList(IReadOnlyList<Tool> Tools, IReadOnlyList<string> Unread);

/// <summary>Lists what an account's assistant works with, and changes some of it. Reading starts nothing and asks nobody. By the docs of the makers of December 2026:
/// code.claude.com/docs, learn.chatgpt.com/docs, antigravity.google/docs, github.com/MoonshotAI/kimi-code and docs.grok.com/build.</summary>
public sealed partial class ToolShelf(string? sharedHome = null)
{
    private const int Most = 2_000, LongestText = 200;
    /// Of the Windows user, for skills that no account has for itself.
    private readonly string shared = sharedHome ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public static bool CanRead(Account account) => SetupShare.CanUse(account);

    internal static string HomeOf(Account account) => TokenRecords.Home(account);
    private static string Config(Account account) => Path.Combine(HomeOf(account), "config");

    /// Where the servers of the command are, or those of the app.
    internal static string? ServerFile(Account account, bool isOfApp) => account.Provider switch
    {
        Provider.Claude when isOfApp => (account.DataDir ?? Usage.DefaultClaudeData()) is { } data ? Path.Combine(data, "claude_desktop_config.json") : null,
        _ when isOfApp => null,
        // Beside its usual folder and not in it.
        Provider.Claude => Path.Combine(HomeOf(account), ".claude.json") is var its && account.IsDefault && !File.Exists(its) ? Path.Combine(Path.GetDirectoryName(HomeOf(account))!, ".claude.json") : its,
        Provider.Antigravity => Path.Combine(Config(account), "mcp_config.json"),
        Provider.Kimi => Path.Combine(HomeOf(account), "mcp.json"),
        _ => Path.Combine(HomeOf(account), "config.toml"),
    };

    /// The folder that an account's own skills are in.
    internal static string SkillFolder(Account account) => Path.Combine(account.Provider == Provider.Antigravity ? Config(account) : HomeOf(account), "skills");

    public ToolList Of(Account account)
    {
        if (!CanRead(account)) return new([], []);
        var (tools, unread) = (new List<Tool>(), new List<string>());
        foreach (var part in new Action[] { () => Servers(account, tools, unread), () => Skills(account, tools, unread), () => Texts(account, tools), () => Plugins(account, tools, unread), () => Hooks(account, tools, unread), () => Instructions(account, tools) })
        {
            try { part(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { unread.Add(HomeOf(account)); }
        }
        return new([.. tools.OrderBy(t => t.Kind).ThenBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)], [.. unread.Distinct()]);
    }

    // Connected tools

    private static void Servers(Account account, List<Tool> tools, List<string> unread)
    {
        foreach (var isOfApp in new[] { false, true })
        {
            if (ServerFile(account, isOfApp) is not { } file) continue;
            if (ReadServers(account, isOfApp) is not { } its) { unread.Add(file); continue; }
            tools.AddRange(its.Select(s => new Tool(ToolKind.Server, s.Name, WhatIs(s), file) { IsOn = s.IsOn, IsOfApp = isOfApp, Hands = [.. s.Hands], MayHoldKeys = s.Hands.Count > 0 || s.Args.Count > 0 || s.Url is { } url && url != Bare(url) }));
        }
    }

    internal sealed record Server(string Name, string? Command, IReadOnlyList<string> Args, string? Url, IReadOnlyList<string> Hands, bool? IsOn);

    /// Null when the file can't be read.
    internal static IReadOnlyList<Server>? ReadServers(Account account, bool isOfApp)
    {
        if (ServerFile(account, isOfApp) is not { } file) return [];
        JsonObject? all;
        IReadOnlyList<string> off = [];
        if (file.EndsWith(".toml", StringComparison.Ordinal))
        {
            if (Toml.Read(file) is not { } toml) return null;
            all = JsonOf(toml.GetValueOrDefault("mcp_servers")) as JsonObject ?? [];
            off = TextsOf(JsonOf(toml.GetValueOrDefault("disabled_mcp_servers")));
        }
        else
        {
            if (ReadJson(file) is not { } json) return null;
            all = json["mcpServers"] as JsonObject ?? [];
        }
        return [.. all.Where(p => p.Value is JsonObject).Select(p =>
        {
            var its = (JsonObject)p.Value!;
            var hands = new[] { "env", "headers", "http_headers", "env_http_headers" }.SelectMany(k => (its[k] as JsonObject)?.Select(e => e.Key) ?? [])
                .Concat(new[] { "bearer_token_env_var", "bearerTokenEnvVar" }.Select(k => Text(its[k])).OfType<string>()).Distinct().ToList();
            bool? on = account.Provider switch
            {
                Provider.Claude => null,
                Provider.Antigravity => !IsTrue(its["disabled"]),
                _ => !IsFalse(its["enabled"]) && !off.Contains(p.Key),
            };
            return new Server(p.Key, Text(its["command"]), TextsOf(its["args"]), Text(its["url"]) ?? Text(its["serverUrl"]), hands, on);
        })];
    }

    private static string WhatIs(Server its) => its.Url is { } url ? Bare(url) : its.Command is { } command ? command.Split('/', '\\')[^1] : "";

    /// Without a name, a key or anything else that can be in an address.
    internal static string Bare(string url) => Uri.TryCreate(url, UriKind.Absolute, out var its) ? $"{its.Scheme}://{its.Authority.Split('@')[^1]}" : "";

    // Skills, commands and helpers

    private void Skills(Account account, List<Tool> tools, List<string> unread)
    {
        var off = SkillsOff(account, unread);
        var own = SkillFolder(account);
        Add(own, false);
        // The command of Antigravity alone reads these as well.
        if (account.Provider == Provider.Antigravity)
            foreach (var also in new[] { "skills", @"antigravity-cli\skills" }) Add(Path.Combine(HomeOf(account), also), false);
        // Claude has none for all.
        if (account.Provider != Provider.Claude) Add(Path.Combine(account.Provider == Provider.Antigravity ? account.HomeDir ?? shared : shared, ".agents", "skills"), account.Provider != Provider.Antigravity || account.HomeDir is null);

        void Add(string folder, bool isShared)
        {
            foreach (var its in FoldersIn(folder))
            {
                var file = Path.Combine(its, "SKILL.md");
                if (!File.Exists(file)) continue;
                var name = Path.GetFileName(its);
                var isListed = account.Provider != Provider.Antigravity || Files.Same(folder, own) || isShared;
                tools.Add(new(ToolKind.Skill, name, Says(file), its) { IsShared = isShared, IsOn = off is null || !isListed ? null : !off.Contains(name) && !off.Contains(NameIn(file) ?? name) });
            }
        }
    }

    /// Null when nobody can say.
    private static HashSet<string>? SkillsOff(Account account, List<string> unread)
    {
        var file = account.Provider switch { Provider.Claude => Path.Combine(HomeOf(account), "settings.json"), Provider.Antigravity => Path.Combine(Config(account), "skills.json"), _ => Path.Combine(HomeOf(account), "config.toml") };
        IEnumerable<string>? names;
        if (account.Provider is Provider.Claude or Provider.Antigravity)
        {
            var its = ReadJson(file);
            names = its is null ? null : account.Provider == Provider.Antigravity ? TextsOf(its["exclude"]) : (its["skillOverrides"] as JsonObject ?? []).Where(p => Text(p.Value) == "off").Select(p => p.Key);
        }
        else if (Toml.Read(file) is not { } toml) names = null;
        else if (account.Provider == Provider.Grok) names = TextsOf((JsonOf(toml.GetValueOrDefault("skills")) as JsonObject)?["disabled"]);
        // The last one that names a skill counts.
        else names = ((JsonOf(toml.GetValueOrDefault("skills")) as JsonObject)?["config"] as JsonArray ?? []).OfType<JsonObject>()
            .Select(o => (Name: Text(o["name"]) ?? (Text(o["path"]) is { } path ? Path.GetFileName(path.EndsWith("SKILL.md", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(path) : path.TrimEnd('/', '\\')) : null), IsOff: IsFalse(o["enabled"])))
            .Where(o => o.Name is { Length: > 0 }).GroupBy(o => o.Name!).Where(g => g.Last().IsOff).Select(g => g.Key);
        if (names is null) { unread.Add(file); return null; }
        return new(names, StringComparer.OrdinalIgnoreCase);
    }

    /// Where its commands or helper agents are, or nothing where the app has none.
    private static string TextFolder(Account account, ToolKind kind) => (kind, account.Provider) switch
    {
        (ToolKind.Agent, Provider.Antigravity) => Path.Combine(Config(account), "agents"),
        (ToolKind.Agent, _) => Path.Combine(HomeOf(account), "agents"),
        (_, Provider.ChatGpt) => Path.Combine(HomeOf(account), "prompts"),
        (_, Provider.Antigravity) => Path.Combine(Config(account), "global_workflows"),
        (_, Provider.Kimi) => "",
        _ => Path.Combine(HomeOf(account), "commands"),
    };
    private static string EndingOf(Account account, ToolKind kind) => kind == ToolKind.Agent && account.Provider == Provider.ChatGpt ? ".toml" : ".md";

    private static void Texts(Account account, List<Tool> tools)
    {
        Add(ToolKind.Command, TextFolder(account, ToolKind.Command), "*" + EndingOf(account, ToolKind.Command));
        Add(ToolKind.Agent, TextFolder(account, ToolKind.Agent), "*" + EndingOf(account, ToolKind.Agent));
        void Add(ToolKind kind, string folder, string which)
        {
            if (folder.Length == 0 || !Directory.Exists(folder)) return;
            foreach (var file in Directory.EnumerateFiles(folder, which, new EnumerationOptions { RecurseSubdirectories = kind == ToolKind.Command, MaxRecursionDepth = 4, IgnoreInaccessible = true }).Take(Most))
                tools.Add(new(kind, Path.ChangeExtension(Path.GetRelativePath(folder, file), null).Replace('\\', ':'), which == "*.toml" ? Short(Toml.Read(file)?.GetValueOrDefault("description") as string) : Says(file), file));
        }
    }

    // Add-ons and hooks

    private static void Plugins(Account account, List<Tool> tools, List<string> unread)
    {
        var home = HomeOf(account);
        switch (account.Provider)
        {
            case Provider.Claude:
                var (list, settings) = (Path.Combine(home, "plugins", "installed_plugins.json"), Path.Combine(home, "settings.json"));
                if (ReadJson(list) is not { } installed) { unread.Add(list); return; }
                var on = ReadJson(settings)?["enabledPlugins"] as JsonObject;
                foreach (var (name, _) in installed["plugins"] as JsonObject ?? []) tools.Add(Plugin(name, list, on?[name] is { } its ? IsTrue(its) : null));
                return;
            case Provider.Kimi:
                var kept = Path.Combine(home, "plugins", "installed.json");
                if (ReadJson(kept) is not { } all) { unread.Add(kept); return; }
                foreach (var its in (all["plugins"] as JsonArray ?? []).OfType<JsonObject>())
                    if (Text(its["id"]) is { } id) tools.Add(Plugin(id, kept, its["enabled"] is null ? null : IsTrue(its["enabled"])));
                return;
            case Provider.Antigravity:
                foreach (var folder in FoldersIn(Path.Combine(Config(account), "plugins"))) tools.Add(Plugin(Path.GetFileName(folder), folder, null));
                return;
            default:
                // A file that can't be read is told with the servers.
                var file = Path.Combine(home, "config.toml");
                if (Toml.Read(file)?.GetValueOrDefault("plugins") is not Dictionary<string, object> plugins) return;
                if (account.Provider == Provider.ChatGpt)
                    foreach (var (name, value) in plugins) { if (value is Dictionary<string, object> its) tools.Add(Plugin(name, file, its.GetValueOrDefault("enabled") is not false)); }
                else
                    foreach (var key in new[] { "enabled", "disabled" })
                        foreach (var name in TextsOf(JsonOf(plugins.GetValueOrDefault(key)))) tools.Add(Plugin(name, file, key == "enabled"));
                return;
        }
        static Tool Plugin(string name, string path, bool? isOn) => name.LastIndexOf('@') is > 0 and var at ? new(ToolKind.Plugin, name[..at], name[(at + 1)..], path) { IsOn = isOn } : new(ToolKind.Plugin, name, "", path) { IsOn = isOn };
    }

    private static void Hooks(Account account, List<Tool> tools, List<string> unread)
    {
        var home = HomeOf(account);
        switch (account.Provider)
        {
            case Provider.Claude: FromJson(Path.Combine(home, "settings.json")); break;
            case Provider.ChatGpt: FromJson(Path.Combine(home, "hooks.json")); break;
            case Provider.Antigravity:
                var named = Path.Combine(Config(account), "hooks.json");
                if (ReadJson(named) is not { } byName) { unread.Add(named); break; }
                foreach (var (name, its) in byName) if (its is JsonObject one) Add(one, named, name, !IsFalse(one["enabled"]));
                break;
            case Provider.Grok:
                if (Directory.Exists(Path.Combine(home, "hooks"))) foreach (var file in Directory.EnumerateFiles(Path.Combine(home, "hooks"), "*.json").Take(Most)) FromJson(file);
                break;
            default:
                var toml = Path.Combine(home, "config.toml");
                foreach (var its in (JsonOf(Toml.Read(toml)?.GetValueOrDefault("hooks")) as JsonArray ?? []).OfType<JsonObject>())
                    tools.Add(new(ToolKind.Hook, Titled(Text(its["event"]) ?? "", Text(its["matcher"])), Program(Text(its["command"])), toml));
                break;
        }

        void FromJson(string file)
        {
            if (ReadJson(file) is not { } all) unread.Add(file);
            else if (all["hooks"] is JsonObject hooks) Add(hooks, file, null, IsTrue(all["disableAllHooks"]) ? false : null);
        }
        void Add(JsonObject events, string file, string? name, bool? isOn)
        {
            foreach (var (when, groups) in events)
                foreach (var group in (groups as JsonArray ?? []).OfType<JsonObject>())
                    foreach (var its in (group["hooks"] as JsonArray ?? []).OfType<JsonObject>())
                        tools.Add(new(ToolKind.Hook, (name is null ? "" : name + ": ") + Titled(when, Text(group["matcher"])), Program(Text(its["command"]) ?? Bare(Text(its["url"]) ?? "")), file) { IsOn = isOn, MayHoldKeys = true });
        }
        static string Titled(string when, string? which) => which is { Length: > 0 and < 60 } and not "*" ? $"{when} ({which})" : when;
    }

    /// Only the program of a command, as the rest can have a key in it.
    internal static string Program(string? command)
    {
        command = command?.Trim() ?? "";
        if (command.Length == 0) return "";
        var first = command[0] is '"' or '\'' && command.IndexOf(command[0], 1) is > 0 and var end ? command[1..end] : command.Split(' ', 2)[0];
        // KEY=value before the program.
        return first.Contains('=') ? "" : Short(first.Split('/', '\\')[^1]);
    }

    // What tells it how to work

    private static readonly Dictionary<Provider, string[]> Guides = new()
    {
        [Provider.Claude] = ["CLAUDE.md"], [Provider.ChatGpt] = ["AGENTS.md", "AGENTS.override.md"], [Provider.Antigravity] = ["GEMINI.md", "AGENTS.md", @"config\GEMINI.md", @"config\AGENTS.md"],
        [Provider.Kimi] = ["AGENTS.md", "SYSTEM.md"], [Provider.Grok] = ["AGENTS.md", "CLAUDE.md"],
    };
    /// The text of it that a person can read and change, or null.
    public static string? TextOf(Tool tool) => tool.Kind switch
    {
        ToolKind.Skill => Path.Combine(tool.Path, "SKILL.md"),
        ToolKind.Command or ToolKind.Agent or ToolKind.Instructions => tool.Path,
        ToolKind.Memory when tool.Path.EndsWith(".md", StringComparison.OrdinalIgnoreCase) => tool.Path,
        _ => null,
    };

    private static void Instructions(Account account, List<Tool> tools)
    {
        var home = HomeOf(account);
        foreach (var name in Guides[account.Provider]) if (Path.Combine(home, name) is var file && File.Exists(file)) tools.Add(new(ToolKind.Instructions, name.Replace('\\', '/'), FirstLine(file), file));
        if (Path.Combine(account.Provider == Provider.Antigravity ? Config(account) : home, "rules") is var rules && Directory.Exists(rules))
            foreach (var file in Directory.EnumerateFiles(rules, "*.md", SearchOption.TopDirectoryOnly).Take(Most)) tools.Add(new(ToolKind.Instructions, "rules/" + Path.GetFileName(file), Says(file), file));
        if (account.Provider == Provider.Claude && Path.Combine(home, "projects") is var projects && Directory.Exists(projects))
            foreach (var project in FoldersIn(projects)) if (Path.Combine(project, "memory", "MEMORY.md") is var memory && File.Exists(memory)) tools.Add(new(ToolKind.Memory, Path.GetFileName(project), FirstLine(memory), memory));
        foreach (var name in account.Provider switch { Provider.ChatGpt => new[] { "memories_v2", "memories" }, Provider.Grok => ["memory-v2", "memory"], _ => [] })
            if (Path.Combine(home, name) is var folder && Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any()) tools.Add(new(ToolKind.Memory, name, "", folder));
    }

    // Reading

    /// Empty when there is none, and null when it can't be read.
    internal static JsonObject? ReadJson(string file)
    {
        try { return Files.ReadIfThere(file) is not { } text || text.Trim().Length == 0 ? [] : JsonNode.Parse(text) is JsonObject its && its.Count >= 0 ? its : null; }
        // Two values with one name are found only when they are counted.
        catch (Exception e) when (e is JsonException or ArgumentException or IOException or UnauthorizedAccessException) { return null; }
    }

    internal static JsonNode? JsonOf(object? value) => value switch
    {
        string text => JsonValue.Create(text), bool yes => JsonValue.Create(yes), Toml.Raw raw => JsonValue.Create(raw.Text),
        List<object> list => new JsonArray([.. list.Select(JsonOf)]),
        Dictionary<string, object> table => new JsonObject(table.Select(p => new KeyValuePair<string, JsonNode?>(p.Key, JsonOf(p.Value)))),
        _ => null,
    };
    internal static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
    private static bool IsTrue(JsonNode? node) => node?.GetValueKind() == JsonValueKind.True;
    private static bool IsFalse(JsonNode? node) => node?.GetValueKind() == JsonValueKind.False;
    internal static IReadOnlyList<string> TextsOf(JsonNode? node) => [.. (node as JsonArray ?? []).Select(Text).OfType<string>()];

    private static IEnumerable<string> FoldersIn(string folder) => !Directory.Exists(folder) ? [] : new DirectoryInfo(folder).EnumerateDirectories().Where(d => !d.Name.StartsWith('.')).Take(Most).Select(d => d.FullName);

    private static string Short(string? text)
    {
        text = string.Join(' ', (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return text.Length <= LongestText ? text : text[..(char.IsHighSurrogate(text[LongestText - 1]) ? LongestText - 1 : LongestText)] + "…";
    }

    private static List<string> Lines(string file)
    {
        try
        {
            using var stream = Files.OpenToRead(file, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var start = new char[8_000];
            return [.. new string(start, 0, reader.ReadBlock(start)).ReplaceLineEndings("\n").Split('\n')];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    private static string? NameIn(string file) => Field(Lines(file), "name");
    private static string Says(string file) => Short(Field(Lines(file), "description"));
    private static string FirstLine(string file) => Short(Lines(file).Select(l => l.Trim().TrimStart('#', '-', '*').Trim()).FirstOrDefault(l => l.Length > 0 && !l.StartsWith("<!--", StringComparison.Ordinal)));

    /// From the lines between the two "---" at the top.
    internal static string? Field(IReadOnlyList<string> lines, string name)
    {
        if (lines.Count == 0 || lines[0].Trim() != "---") return null;
        for (var i = 1; i < lines.Count && lines[i].Trim() != "---"; i++)
        {
            if (!lines[i].StartsWith(name + ":", StringComparison.Ordinal)) continue;
            var value = lines[i][(name.Length + 1)..].Trim();
            // Over several lines.
            if (value.Length == 0 || value[0] is '>' or '|') value = string.Join(' ', lines.Skip(i + 1).TakeWhile(l => l.Length > 0 && char.IsWhiteSpace(l[0])).Select(l => l.Trim()));
            else if (value.Length > 1 && value[0] is '"' or '\'' && value[^1] == value[0]) value = value[1..^1];
            return value.Length == 0 ? null : value;
        }
        return null;
    }
}
