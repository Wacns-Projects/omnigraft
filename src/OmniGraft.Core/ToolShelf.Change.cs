using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OmniGraft.Core;

/// Changes are made only in accounts that were added, one thing at a time, and never while the account is in use. What Codex and Grok keep in config.toml is only read.
public sealed partial class ToolShelf
{
    private static readonly JsonSerializerOptions Written = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    /// Tests have their own answer for whether an account is in use, and their own Recycle Bin.
    internal Func<Account, string?> WhyInUse { get; init; } = SetupShare.WhyInUse;
    internal Action<string> Recycle { get; init; } = RecycleBin.Put;
    /// What an account takes from another one, which is put there anew at every start, so a change would be gone.
    public Func<Account, SetupParts> Borrows { get; init; } = _ => SetupParts.None;

    public static bool CanChange(Account account) => SetupShare.CanGet(account);
    private static bool WritesServers(Provider app) => app is Provider.Claude or Provider.Antigravity or Provider.Kimi;

    public static bool CanSwitch(Account account, Tool tool) => CanChange(account) && tool.IsOn is not null && tool.Kind switch
    {
        ToolKind.Server => account.Provider is Provider.Antigravity or Provider.Kimi,
        ToolKind.Skill => account.Provider is Provider.Claude or Provider.Antigravity,
        ToolKind.Hook => account.Provider == Provider.Antigravity && tool.Key.Length > 0,
        _ => false,
    };
    public static bool CanRemove(Account account, Tool tool) => CanChange(account) && !tool.IsShared && tool.Kind switch { ToolKind.Server => WritesServers(account.Provider), ToolKind.Skill or ToolKind.Command or ToolKind.Agent => true, ToolKind.Hook => tool.Key.Length > 0, _ => false };
    /// Skills are written the same way everywhere, and connected tools nearly so. The Claude app has only those that are a program.
    public static bool CanCopy(Tool tool, Account from, Account to) => CanChange(to) && !tool.IsShared && tool.Kind switch
    {
        ToolKind.Server => WritesServers(to.Provider) && (!tool.IsOfApp || to.Provider == Provider.Claude || from.Provider == Provider.Claude),
        ToolKind.Skill => true,
        // Each app writes these in its own way.
        ToolKind.Command or ToolKind.Agent => from.Provider == to.Provider,
        ToolKind.Hook => from.Provider == to.Provider && tool.Key.Length > 0,
        _ => false,
    };

    private void RefuseUnlessFree(Account account, Tool tool)
    {
        RefuseBorrowed(account, tool.Kind);
        if (WhyInUse(account) is { } its) throw new GraftException(its);
    }

    private void RefuseBorrowed(Account account, ToolKind kind)
    {
        if (!CanChange(account)) throw new GraftException(Phrase.Of("OmniGraft changes this only in accounts that you added."));
        if ((Borrows(account) & (kind switch { ToolKind.Server => SetupParts.Extensions, ToolKind.Instructions => SetupParts.Instructions, ToolKind.Hook => SetupParts.None, _ => SetupParts.Skills | SetupParts.Settings })) != SetupParts.None)
            throw new GraftException(Phrase.Of("This account uses the setup of another one. Change it there, or give this account its own setup back first."));
    }

    public void Switch(Account account, Tool tool, bool on)
    {
        if (!CanSwitch(account, tool)) throw new GraftException(Phrase.Of("This can only be changed in the app itself."));
        RefuseUnlessFree(account, tool);
        if (tool.Kind == ToolKind.Hook) { SwitchHook(account, tool, on); return; }
        if (tool.Kind == ToolKind.Server) { Edit(tool.Path, all => { var its = One(all, tool.Name); if (account.Provider == Provider.Antigravity) its["disabled"] = !on; else its["enabled"] = on; }); return; }
        // The app goes by its folder or by the name in its file.
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { tool.Name, NameIn(Path.Combine(tool.Path, "SKILL.md")) ?? tool.Name };
        if (account.Provider == Provider.Claude)
            Edit(Path.Combine(HomeOf(account), "settings.json"), all =>
            {
                var its = Inside(all, "skillOverrides");
                if (!on) its[tool.Name] = "off";
                else foreach (var name in its.Select(p => p.Key).Where(names.Contains).ToList()) its.Remove(name);
                if (its.Count == 0) all.Remove("skillOverrides");
            });
        else
            Edit(Path.Combine(Config(account), "skills.json"), all =>
            {
                if (all["exclude"] is not null and not JsonArray) throw new GraftException(NotAsKnown);
                var left = TextsOf(all["exclude"]).Where(n => !names.Contains(n)).ToList();
                if (!on) left.Add(tool.Name);
                all["exclude"] = new JsonArray([.. left.Select(n => (JsonNode?)n)]);
            });
    }

    /// Hands back what puts it back, for as long as the page is open. A file or folder goes to the Recycle Bin instead, and then there is none.
    public Action? Remove(Account account, Tool tool)
    {
        if (!CanRemove(account, tool)) throw new GraftException(Phrase.Of("This can only be changed in the app itself."));
        RefuseUnlessFree(account, tool);
        // The whole folder can be a link to that of another account.
        if (tool.Kind is ToolKind.Skill or ToolKind.Command or ToolKind.Agent && !Files.IsInside(Files.Real(Path.GetDirectoryName(tool.Path)!), Files.Real(account.HomeDir ?? HomeOf(account))))
            throw new GraftException(Phrase.Of("It is in a folder outside this account that others can use too, so nothing was removed. Open it and remove it there."));
        if (tool.Kind == ToolKind.Skill)
        {
            if (!Directory.Exists(tool.Path)) throw new GraftException(Phrase.Of("It isn’t there any more."));
            // Only the link, or what it leads to would go.
            if (Files.IsLink(tool.Path)) { Directory.Delete(tool.Path); return null; }
            Recycle(tool.Path);
            Origins?.Forget(tool.Path);
            return null;
        }
        if (tool.Kind is ToolKind.Command or ToolKind.Agent)
        {
            if (!File.Exists(tool.Path)) throw new GraftException(Phrase.Of("It isn’t there any more."));
            Recycle(tool.Path);
            return null;
        }
        if (tool.Kind == ToolKind.Hook) return RemoveHook(account, tool);
        JsonNode? was = null;
        Edit(tool.Path, all => { was = One(all, tool.Name).DeepClone(); ((JsonObject)all["mcpServers"]!).Remove(tool.Name); });
        return () => { RefuseUnlessFree(account, tool); Edit(tool.Path, all => { if (!Inside(all, "mcpServers").TryAdd(tool.Name, was!.DeepClone())) throw new GraftException(Has(tool.Name)); }); };
    }

    /// Never over one of the same name.
    public void Copy(Tool tool, Account from, Account to)
    {
        if (!CanCopy(tool, from, to)) throw new GraftException(Phrase.Of("This can’t be copied there."));
        RefuseUnlessFree(to, tool);
        if (tool.Kind == ToolKind.Hook) { CopyHook(tool, from, to); return; }
        if (tool.Kind == ToolKind.Skill)
        {
            var target = Path.Combine(SkillFolder(to), Path.GetFileName(tool.Path));
            if (Path.Exists(target)) throw new GraftException(Has(tool.Name));
            if (!Directory.Exists(tool.Path)) throw new GraftException(Phrase.Of("It isn’t there any more."));
            SetupShare.CopyFolder(tool.Path, target, whole: true);
            Origins?.Copied(tool.Path, target);
            return;
        }
        if (tool.Kind is ToolKind.Command or ToolKind.Agent)
        {
            var target = Path.Combine(TextFolder(to, tool.Kind), Path.GetRelativePath(TextFolder(from, tool.Kind), tool.Path));
            if (File.Exists(target)) throw new GraftException(Has(tool.Name));
            if (!File.Exists(tool.Path)) throw new GraftException(Phrase.Of("It isn’t there any more."));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(tool.Path, target);
            return;
        }
        var its = Raw(from, tool) ?? throw new GraftException(Phrase.Of("It isn’t there any more."));
        if (from.Provider != to.Provider) its = Turned(its, to.Provider);
        var isOfApp = tool.IsOfApp && to.Provider == Provider.Claude;
        Edit(ServerFile(to, isOfApp)!, all => { if (!Inside(all, "mcpServers").TryAdd(tool.Name, its)) throw new GraftException(Has(tool.Name)); });
    }

    private static string Has(string name) => Phrase.Of($"There is a “{name}” already, so nothing was changed.");
    private static string NotAsKnown => Phrase.Of("The file isn’t written as OmniGraft knows it, so nothing was changed.");

    private static JsonObject? Raw(Account account, Tool tool)
    {
        var all = tool.Path.EndsWith(".toml", StringComparison.Ordinal) ? Toml.Read(tool.Path) is { } toml ? JsonOf(toml.GetValueOrDefault("mcp_servers")) as JsonObject : null : ReadJson(tool.Path)?["mcpServers"] as JsonObject;
        return all?[tool.Name]?.DeepClone() as JsonObject;
    }

    /// The same tool in the words of another app. What has no word there is refused, as a tool that lacks something would fail without saying why.
    internal static JsonObject Turned(JsonObject its, Provider to)
    {
        var next = new JsonObject();
        foreach (var (key, value) in its)
        {
            // Some apps put a variable in its place, and others would take it for the value.
            if (value?.ToJsonString().Contains("${", StringComparison.Ordinal) == true) throw No(key);
            switch (key)
            {
                case "command" or "args" or "env": next[key] = value?.DeepClone(); break;
                case "cwd" when to != Provider.Claude: next[key] = value?.DeepClone(); break;
                case "url" or "serverUrl": next[to == Provider.Antigravity ? "serverUrl" : "url"] = value?.DeepClone(); break;
                case "headers" or "http_headers": next["headers"] = value?.DeepClone(); break;
                // Without a kind, it is the usual one of each app.
                case "type" or "transport" when Text(value) is "http" or "stdio" or "streamable-http": break;
                // Whether it is on is for each account to say.
                case "enabled" or "disabled": break;
                default: throw No(key);
            }
        }
        if (to == Provider.Claude) next["type"] = next.ContainsKey("url") ? "http" : "stdio";
        return next;
        GraftException No(string key) => new(Phrase.Of($"{Providers.Label(to)} may not understand its “{key}”, so nothing was copied. Add it there by hand."));
    }

    private static JsonObject One(JsonObject all, string name) => (all["mcpServers"] as JsonObject)?[name] as JsonObject ?? throw new GraftException(Phrase.Of("It isn’t there any more."));
    private static JsonObject Inside(JsonObject all, string name)
    {
        if (all[name] is JsonObject its) return its;
        if (all.ContainsKey(name)) throw new GraftException(NotAsKnown);
        all[name] = its = [];
        return its;
    }

    /// The rest of the file stays as it says. One with remarks or that isn't JSON is left alone.
    private static void Edit(string file, Action<JsonObject> change)
    {
        var all = ReadJson(file) ?? throw new GraftException(Phrase.Of($"{file} can’t be read, so nothing was changed."));
        change(all);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        // To where it leads, or a link would become a file.
        Files.WriteAtomic(File.Exists(file) ? Files.Real(file) : file, Encoding.UTF8.GetBytes(all.ToJsonString(Written)));
    }
}
