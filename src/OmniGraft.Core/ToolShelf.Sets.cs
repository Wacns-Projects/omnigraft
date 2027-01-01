using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// What goes into a saved set and comes out of one. Nothing that can have a key in it goes in.
public sealed partial class ToolShelf
{
    private static readonly IReadOnlyList<(ToolKind Kind, string Folder)> SetFolders = [(ToolKind.Skill, "skills"), (ToolKind.Command, "commands"), (ToolKind.Agent, "agents")];

    public static bool CanKeep(Tool tool) => tool.Kind is ToolKind.Server or ToolKind.Skill or ToolKind.Command or ToolKind.Agent && !tool.IsOfApp;
    /// A connected tool whose lines have no room for a key.
    public static bool IsWithoutKeys(Account account, Tool tool) => tool.Kind != ToolKind.Server || Raw(account, tool) is { } its && IsWithoutKeys(its);

    /// Only what is known to be harmless: a program by itself, one of a public package by its name, or an address without anything after it.
    internal static bool IsWithoutKeys(JsonObject its)
    {
        if (its.Any(p => p.Key is not ("type" or "command" or "args" or "url" or "serverUrl" or "enabled" or "disabled") && !(p.Key is "env" or "headers" && p.Value is null or JsonObject { Count: 0 }))) return false;
        if (its.ContainsKey("args") && its["args"] is not JsonArray || (its["args"] as JsonArray ?? []).Any(a => Text(a) is null)) return false;
        if (Text(its["url"]) is not null || Text(its["serverUrl"]) is not null)
            return !its.ContainsKey("command") && TextsOf(its["args"]).Count == 0 && new[] { Text(its["url"]), Text(its["serverUrl"]) }.OfType<string>().All(u => Uri.TryCreate(u, UriKind.Absolute, out var at) && at is { UserInfo: "", Query: "", Fragment: "" } && at.AbsolutePath.Split('/').All(p => Regex.IsMatch(p, @"^(|mcp|sse|api|v\d)\z")));
        if (Text(its["command"]) is not { Length: > 0 } command) return false;
        List<string> words = [.. TextsOf(its["args"])];
        if (words.Count == 0) return !command.Contains(' ');
        string Bare(string program) => Path.GetFileNameWithoutExtension(program.Split('/', '\\')[^1]).ToLowerInvariant();
        // Many makers write it so for Windows.
        if (Bare(command) == "cmd" && words.Count > 1 && words[0].Equals("/c", StringComparison.OrdinalIgnoreCase)) { command = words[1]; words.RemoveRange(0, 2); }
        words.RemoveAll(w => w is "-y" or "--yes");
        return Bare(command) is "npx" or "bunx" or "uvx" && words is [var package] && Regex.IsMatch(package, @"^(@[a-z0-9][a-z0-9._-]*/)?[a-z0-9][a-z0-9._-]*(@[A-Za-z0-9.]{1,20})?\z");
    }

    internal (JsonObject Servers, IReadOnlyList<string> LeftOut, int Count) PutInto(string folder, Account from, IReadOnlyList<Tool> tools)
    {
        var (servers, leftOut, count) = (new JsonObject(), new List<string>(), 0);
        foreach (var tool in tools.Where(CanKeep))
        {
            if (tool.Kind == ToolKind.Server)
            {
                var its = Raw(from, tool) ?? throw new GraftException(Phrase.Of($"“{tool.Name}” isn’t there any more."));
                if (!IsWithoutKeys(its)) { leftOut.Add(tool.Name); continue; }
                servers[tool.Name] = its;
            }
            else
            {
                if (!Path.Exists(tool.Path)) throw new GraftException(Phrase.Of($"“{tool.Name}” isn’t there any more."));
                var target = Path.Combine(folder, SetFolders.First(s => s.Kind == tool.Kind).Folder, tool.Kind == ToolKind.Skill ? Path.GetFileName(tool.Path) : Path.GetRelativePath(TextFolder(from, tool.Kind), tool.Path));
                // The same skill can be in a folder of the account and in one for all.
                if (Path.Exists(target)) continue;
                if (tool.Kind == ToolKind.Skill) { SetupShare.CopyFolder(tool.Path, target, whole: true); Origins?.Copied(tool.Path, target); }
                else CopyNew(tool.Path, target);
            }
            count++;
        }
        return (servers, leftOut, count);
    }

    private static void CopyNew(string from, string to) { Directory.CreateDirectory(Path.GetDirectoryName(to)!); File.Copy(from, to); }

    internal static IReadOnlyList<ToolSetPart> PartsIn(string folder, JsonObject servers) =>
    [
        .. servers.Where(s => s.Value is JsonObject).Select(s => new ToolSetPart(ToolKind.Server, s.Key, Text(((JsonObject)s.Value!)["command"])?.Split('/', '\\')[^1] ?? ToolShelf.Bare(Text(((JsonObject)s.Value!)["url"]) ?? Text(((JsonObject)s.Value!)["serverUrl"]) ?? ""))),
        .. FilesIn(folder).Select(f => new ToolSetPart(f.Kind, f.Name, f.Kind == ToolKind.Skill ? Says(Path.Combine(f.Path, "SKILL.md")) : f.Path.EndsWith(".toml", StringComparison.OrdinalIgnoreCase) ? Short(Toml.Read(f.Path)?.GetValueOrDefault("description") as string) : Says(f.Path))),
    ];

    private static IEnumerable<(ToolKind Kind, string Name, string Path, string Inside)> FilesIn(string folder)
    {
        foreach (var (kind, name) in SetFolders)
        {
            var place = Path.Combine(folder, name);
            if (!Directory.Exists(place)) continue;
            foreach (var its in kind == ToolKind.Skill ? Directory.EnumerateDirectories(place) : Directory.EnumerateFiles(place, "*", SearchOption.AllDirectories))
                if (Path.GetRelativePath(place, its) is var inside) yield return (kind, kind == ToolKind.Skill ? inside : Path.ChangeExtension(inside, null).Replace('\\', ':'), its, inside);
        }
    }

    /// Nothing is put over something of the same name. Skills are the same for every app; commands and helper agents only fit the app they are from.
    internal ToolSetGiven GiveFrom(ToolSet its, JsonObject servers, Account to)
    {
        RefuseUnlessFree(to, new(ToolKind.Skill, "", "", ""));
        var (given, had, notFor, wrong) = (new List<string>(), new List<string>(), new List<string>(), new List<string>());
        void Try(string name, bool fits, Func<bool> give)
        {
            if (!fits) { notFor.Add(name); return; }
            try { (give() ? given : had).Add(name); }
            catch (Exception e) when (e is GraftException or IOException or UnauthorizedAccessException) { wrong.Add($"{name}: {e.Message}"); }
        }
        foreach (var (name, value) in servers)
            if (value is JsonObject server)
                Try(name, CanAdd(to, ToolKind.Server), () =>
                {
                    RefuseBorrowed(to, ToolKind.Server);
                    // A set that somebody changed by hand is looked at again.
                    if (!IsWithoutKeys(server)) throw new GraftException(NotAsKnown);
                    var next = its.App == to.Provider ? (JsonObject)server.DeepClone() : Turned(server, to.Provider);
                    var added = false;
                    Edit(ServerFile(to, isOfApp: false)!, all => added = Inside(all, "mcpServers").TryAdd(name, next));
                    return added;
                });
        foreach (var part in FilesIn(its.Folder))
            Try(part.Name, part.Kind == ToolKind.Skill || its.App == to.Provider && CanAdd(to, part.Kind), () =>
            {
                RefuseBorrowed(to, part.Kind);
                var target = Path.Combine(part.Kind == ToolKind.Skill ? SkillFolder(to) : TextFolder(to, part.Kind), part.Inside);
                if (Path.Exists(target)) return false;
                if (part.Kind == ToolKind.Skill) { SetupShare.CopyFolder(part.Path, target, whole: true); Origins?.Copied(part.Path, target); }
                else CopyNew(part.Path, target);
                return true;
            });
        return new(given, had, notFor, wrong);
    }
}
