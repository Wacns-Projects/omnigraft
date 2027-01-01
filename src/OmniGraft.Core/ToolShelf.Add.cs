using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// New ones that the person types, pastes or chooses. Nothing is ever put over one of the same name.
public sealed partial class ToolShelf
{
    public static bool CanAdd(Account to, ToolKind kind) => CanChange(to) && kind switch
    {
        ToolKind.Server => WritesServers(to.Provider), ToolKind.Command => TextFolder(to, kind).Length > 0, ToolKind.Hook => HookFileOf(to) is not null, ToolKind.Skill or ToolKind.Agent or ToolKind.Instructions => true, _ => false,
    };

    /// <param name="text">A command, an address, or the lines in { } that makers of connected tools give for other apps.</param>
    /// <param name="hands">Lines such as NAME=value: variables for a program, or headers for an address.</param>
    /// <returns>The names of what was added.</returns>
    public IReadOnlyList<string> AddServers(Account to, string text, string name, string hands)
    {
        if (!CanAdd(to, ToolKind.Server)) throw new GraftException(Phrase.Of("This can only be changed in the app itself."));
        var all = Typed(text, name.Trim());
        var given = HandsIn(hands);
        if (given.Count > 0 && all.Count > 1) throw new GraftException(Phrase.Of("These are several tools, so write the keys into their lines above."));
        foreach (var (its, server) in all)
        {
            if (!Regex.IsMatch(its, @"^[A-Za-z0-9][A-Za-z0-9_-]{0,63}\z")) throw new GraftException(Phrase.Of("Give it a name with only the letters A to Z, digits, - and _."));
            if (given.Count == 0) continue;
            var there = Inside(server, server.ContainsKey("command") ? "env" : "headers");
            foreach (var (key, value) in given) there[key] = value;
        }
        var ready = all.Select(p => (p.Name, Its: Fitting(p.Its, to.Provider))).ToList();
        RefuseUnlessFree(to, new(ToolKind.Server, "", "", ""));
        Edit(ServerFile(to, isOfApp: false)!, file =>
        {
            var servers = Inside(file, "mcpServers");
            foreach (var (its, server) in ready) if (!servers.TryAdd(its, server)) throw new GraftException(Has(its));
        });
        return [.. ready.Select(p => p.Name)];
    }

    /// As it is for Claude, whose form the makers write, and else in the words of the app.
    private static JsonObject Fitting(JsonObject its, Provider to)
    {
        if (to != Provider.Claude) return Turned(its, to);
        // Some makers give the words of Antigravity or Codex.
        foreach (var (theirs, word) in new[] { ("serverUrl", "url"), ("http_headers", "headers") })
            if (!its.ContainsKey(word) && its[theirs]?.DeepClone() is { } value) { its.Remove(theirs); its[word] = value; }
        if (!its.ContainsKey("type")) its["type"] = its.ContainsKey("url") ? "http" : "stdio";
        return its;
    }

    internal static IReadOnlyList<(string Name, JsonObject Its)> Typed(string text, string name)
    {
        text = text.Trim();
        if (text.Length == 0) throw new GraftException(Phrase.Of("Type the command or the address of the tool."));
        // A program can stand in quotation marks as well.
        if (text[0] == '{' || Regex.IsMatch(text, "^\"[^\"]*\"\\s*:"))
        {
            JsonObject? all = null;
            // Many pages leave out the outer { }.
            try { all = JsonNode.Parse(text[0] == '{' ? text : "{" + text.TrimEnd(',') + "}", documentOptions: new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }) as JsonObject; _ = all?.Count; }
            catch (Exception e) when (e is JsonException or ArgumentException) { }
            if (all is not null && IsServer(all)) return [(name, Checked(all))];
            var servers = (all?["mcpServers"] ?? all?["servers"] ?? all) as JsonObject;
            if (servers is not { Count: > 0 } || servers.Any(p => p.Value is not JsonObject its || !IsServer(its))) throw new GraftException(Phrase.Of("These lines don’t describe a connected tool. Copy all of them, from the first { to the last }."));
            return [.. servers.Select(p => (servers.Count == 1 && name.Length > 0 ? name : p.Key, Checked((JsonObject)p.Value!)))];
        }
        if (text.Contains("://", StringComparison.Ordinal) && !text.Contains(' ')) return [(name, Checked(new() { ["url"] = text }))];
        if (text.AsSpan().IndexOfAny('\r', '\n') >= 0) throw new GraftException(Phrase.Of("Give the command on one line."));
        return CommandLine.Parse(text) is [{ Length: > 0 } program, .. var words] ? [(name, new() { ["command"] = program, ["args"] = new JsonArray([.. words.Select(w => (JsonNode?)w)]) })]
            : throw new GraftException(Phrase.Of("Type the command or the address of the tool."));

        static bool IsServer(JsonObject its) => Text(its["command"]) is { Length: > 0 } || Text(its["url"]) is { Length: > 0 } || Text(its["serverUrl"]) is { Length: > 0 };
        static JsonObject Checked(JsonObject its)
        {
            if ((Text(its["url"]) ?? Text(its["serverUrl"])) is { } url && (!Uri.TryCreate(url, UriKind.Absolute, out var at) || at.Scheme is not ("https" or "http"))) throw new GraftException(Phrase.Of("The address has to begin with https:// or http://."));
            return (JsonObject)its.DeepClone();
        }
    }

    internal static IReadOnlyList<(string Name, string Value)> HandsIn(string lines) => [.. lines.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(line =>
        line.IndexOf('=') is > 0 and var at && line[..at].Trim() is var name && Regex.IsMatch(name, @"^[A-Za-z_][A-Za-z0-9_-]*\z") ? (name, line[(at + 1)..].Trim())
            // Without the line, as it can be a key.
            : throw new GraftException(Phrase.Of("Write each key on a line of its own, such as NAME=value.")))];

    /// A folder with a SKILL.md, as it is.
    public string AddSkill(Account to, string folder)
    {
        if (!CanAdd(to, ToolKind.Skill)) throw new GraftException(Phrase.Of("OmniGraft changes this only in accounts that you added."));
        RefuseBorrowed(to, ToolKind.Skill);
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (!File.Exists(Path.Combine(folder, "SKILL.md"))) throw new GraftException(Phrase.Of("There is no SKILL.md in this folder, so it isn’t a skill."));
        var name = Path.GetFileName(folder);
        if (name.Length == 0) throw new GraftException(Phrase.Of("There is no SKILL.md in this folder, so it isn’t a skill."));
        var target = Path.Combine(SkillFolder(to), name);
        if (Path.Exists(target)) throw new GraftException(Has(name));
        SetupShare.CopyFolder(folder, target, whole: true);
        // One that was here before may have been taken away by hand.
        Origins?.Forget(target);
        return name;
    }

    /// A new one with its first lines, for the person to go on with. Instructions that are there already are handed back as they are.
    public Tool Make(Account to, ToolKind kind, string name, string what) => Make(to, kind, name, what, "");

    /// <param name="body">What a command says below its first lines.</param>
    private Tool Make(Account to, ToolKind kind, string name, string what, string body)
    {
        if (!CanAdd(to, kind) || kind == ToolKind.Server) throw new GraftException(Phrase.Of("OmniGraft changes this only in accounts that you added."));
        RefuseBorrowed(to, kind);
        (name, what) = (name.Trim(), string.Join(' ', what.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
        if (kind == ToolKind.Instructions)
        {
            var guide = Guides[to.Provider][0];
            var its = new Tool(kind, guide, "", Path.Combine(HomeOf(to), guide));
            if (!File.Exists(its.Path)) Put(its.Path, "");
            return its;
        }
        // Windows has devices with some names.
        if (!Regex.IsMatch(name, @"^[a-z0-9]+(-[a-z0-9]+)*\z") || name.Length > 64 || Regex.IsMatch(name, @"^(con|prn|aux|nul|com\d|lpt\d)\z")) throw new GraftException(Phrase.Of("Give it a name with small letters, digits and hyphens, such as release-notes."));
        if (what.Length == 0) throw new GraftException(Phrase.Of("Say in a few words what it is for. The assistant decides by it when to use it."));
        var tool = new Tool(kind, name, what, kind == ToolKind.Skill ? Path.Combine(SkillFolder(to), name) : Path.Combine(TextFolder(to, kind), name + EndingOf(to, kind)));
        if (Path.Exists(tool.Path)) throw new GraftException(Has(name));
        // Written as in JSON, which YAML and TOML read the same way.
        var said = JsonSerializer.Serialize(what, Written);
        Put(TextOf(tool)!, EndingOf(to, kind) == ".toml" ? $"name = \"{name}\"\ndescription = {said}\ndeveloper_instructions = \"\"\"\n\n\"\"\"\n" : $"---\n{(kind == ToolKind.Command ? "" : $"name: {name}\n")}description: {said}\n---\n\n{body}");
        if (kind == ToolKind.Skill) Origins?.Forget(tool.Path);
        return tool;
    }

    private static void Put(string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using var stream = new FileStream(file, FileMode.CreateNew);
        stream.Write(Encoding.UTF8.GetBytes(text));
    }

    /// Starts the tool or calls its address, as the app does at each session, and asks what it offers. Only when the person says so.
    public Task<ToolAnswer> TestAsync(Account account, Tool tool, CancellationToken end = default) => tool.Kind != ToolKind.Server ? throw new GraftException(Phrase.Of("This can’t be tested."))
        : ToolTest.AskAsync(Raw(account, tool) ?? throw new GraftException(Phrase.Of("It isn’t there any more.")), end);
}
