using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

public enum SettingGroup { Answers, Work, Look }

/// <summary>One setting of a coding tool that has a field in the window.</summary>
/// <param name="Key">Its name in the file, with a dot before what is inside another one.</param>
/// <param name="Usual">What counts while it isn't set, in words.</param>
/// <param name="Choices">Value and words. Empty when it is typed.</param>
public sealed record CodeSetting(string Key, SettingGroup Group, string Words, string Usual, IReadOnlyList<KeyValuePair<string, string>> Choices, bool IsNumber = false)
{
    /// Whether the window has this value. A file can also hold others, such as a mode that never asks, which OmniGraft shows and leaves alone but never sets.
    public bool Offers(string value) => value.Length == 0 || Choices.Count == 0 || Choices.Any(c => c.Key == value);
}

/// <summary>What another file says, which goes before that of the person.</summary>
public sealed record SettingAbove(string Value, string Where);

/// <summary>Which tools the assistant may use. The app looks at Deny first, then Ask, then Allow, and the first that fits counts.</summary>
public sealed record PermissionRules(IReadOnlyList<string> Allow, IReadOnlyList<string> Ask, IReadOnlyList<string> Deny)
{
    public static PermissionRules None { get; } = new([], [], []);
}

/// <summary>Rules to add in one go.</summary>
public sealed record RulePreset(string Words, PermissionRules Rules);

/// <param name="Values">By key, "" for one that isn't set.</param>
/// <param name="WhyNot">Why it can only be read, or null.</param>
public sealed record CodeSettingsRead(string File, IReadOnlyDictionary<string, string> Values, IReadOnlyDictionary<string, SettingAbove> Above, PermissionRules Rules, IReadOnlyList<string> Mistakes, string? WhyNot);

/// <summary>The settings files of Claude Code and Codex. By their docs of December 2026: code.claude.com/docs/en/settings, code.claude.com/docs/en/permissions and learn.chatgpt.com/docs/config-file/config-reference.</summary>
public sealed class CodeSettings
{
    /// What an organisation sets for the whole PC. Tests have their own.
    internal Func<(IReadOnlyList<string> Files, IReadOnlyList<string> Texts)> Managed { get; init; } = ManagedSettings.Now;

    public static bool Has(Account account) => account.Provider is Provider.Claude or Provider.ChatGpt or Provider.Antigravity && ToolShelf.CanRead(account);
    public static string FileOf(Account account) => Path.Combine(TokenRecords.Home(account), account.Provider switch { Provider.Claude => "settings.json", Provider.Antigravity => @"antigravity-cli\settings.json", _ => "config.toml" });

    public static IReadOnlyList<CodeSetting> All(Provider app)
    {
        var (on, off) = (Phrase.Of("On", "a setting"), Phrase.Of("Off", "a setting"));
        CodeSetting Switch(string key, SettingGroup group, string words, string usual) => new(key, group, words, usual, [new("true", on), new("false", off)]);
        CodeSetting Pick(string key, SettingGroup group, string words, string usual, params (string Value, string Words)[] choices) => new(key, group, words, usual, [.. choices.Select(c => new KeyValuePair<string, string>(c.Value, c.Words))]);
        var chosen = Phrase.Of("the app chooses");
        (string, string)[] effort = [("low", Phrase.Of("Low")), ("medium", Phrase.Of("Medium")), ("high", Phrase.Of("High")), ("xhigh", Phrase.Of("Very high"))];
        return app switch
        {
            Provider.Claude =>
            [
                new("model", SettingGroup.Answers, Phrase.Of("Model at the start"), chosen, []),
                Pick("effortLevel", SettingGroup.Answers, Phrase.Of("How hard it thinks"), chosen, effort),
                Switch("alwaysThinkingEnabled", SettingGroup.Answers, Phrase.Of("Think before answering"), on),
                new("language", SettingGroup.Answers, Phrase.Of("Language of the answers"), Phrase.Of("the one you write in"), []),
                Pick("permissions.defaultMode", SettingGroup.Work, Phrase.Of("What it may do at the start"), Phrase.Of("ask before changes"),
                    ("default", Phrase.Of("Ask before changes")), ("plan", Phrase.Of("Only read and plan")), ("acceptEdits", Phrase.Of("Change files without asking"))),
                Switch("autoCompactEnabled", SettingGroup.Work, Phrase.Of("Shorten a conversation that gets full"), on),
                Switch("autoMemoryEnabled", SettingGroup.Work, Phrase.Of("Remember things about a project by itself"), on),
                Pick("attribution", SettingGroup.Work, Phrase.Of("Name Claude in commits and pull requests"), on, ("false", off)),
                new("cleanupPeriodDays", SettingGroup.Work, Phrase.Of("Days until it deletes old conversations"), MessageNumbers.Count(30), [], IsNumber: true),
                Switch("respectGitignore", SettingGroup.Work, Phrase.Of("Leave out files that Git ignores when you type @"), on),
                Pick("autoUpdatesChannel", SettingGroup.Look, Phrase.Of("Updates"), Phrase.Of("each new version at once"), ("latest", Phrase.Of("Each new version at once")), ("stable", Phrase.Of("Later, once a version has proved itself"))),
                Switch("spinnerTipsEnabled", SettingGroup.Look, Phrase.Of("Show tips while it works"), on),
                Switch("showTurnDuration", SettingGroup.Look, Phrase.Of("Show how long an answer took"), on),
                Switch("prefersReducedMotion", SettingGroup.Look, Phrase.Of("Less movement on the screen"), off),
            ],
            Provider.ChatGpt =>
            [
                new("model", SettingGroup.Answers, Phrase.Of("Model at the start"), chosen, []),
                Pick("model_reasoning_effort", SettingGroup.Answers, Phrase.Of("How hard it thinks"), chosen, [.. effort, ("max", Phrase.Of("The highest")), ("ultra", "Ultra")]),
                Pick("model_verbosity", SettingGroup.Answers, Phrase.Of("How long the answers are"), chosen, ("low", Phrase.Of("Short")), ("medium", Phrase.Of("Medium")), ("high", Phrase.Of("Long"))),
                Pick("approval_policy", SettingGroup.Work, Phrase.Of("When it asks you"), chosen, ("on-request", Phrase.Of("When it needs more rights")), ("never", Phrase.Of("Never"))),
                Pick("sandbox_mode", SettingGroup.Work, Phrase.Of("What it may change"), chosen, ("read-only", Phrase.Of("Nothing")), ("workspace-write", Phrase.Of("Files of the project")), ("danger-full-access", Phrase.Of("Everything on this PC"))),
                Pick("web_search", SettingGroup.Work, Phrase.Of("Search the web"), chosen, ("disabled", off), ("cached", Phrase.Of("Only saved pages")), ("indexed", Phrase.Of("Only known pages")), ("live", Phrase.Of("The web as it is now"))),
                Pick("history.persistence", SettingGroup.Work, Phrase.Of("Keep what you typed"), chosen, ("save-all", on), ("none", off)),
                Switch("check_for_update_on_startup", SettingGroup.Look, Phrase.Of("Look for updates at the start"), chosen),
                Switch("hide_agent_reasoning", SettingGroup.Look, Phrase.Of("Hide what it thinks"), chosen),
            ],
            // As in antigravity.google/schemas/v1/settings.json, seen on 1 January 2027.
            Provider.Antigravity => [Switch(PaidCredits, SettingGroup.Work, Phrase.Of("Go on with your AI credits after the limit"), off)],
            _ => [],
        };
    }
    /// Whether Antigravity goes on with credits that were paid for.
    public const string PaidCredits = "useG1Credits";

    /// Only for Claude Code, as Codex has no such rules in its settings.
    public static IReadOnlyList<RulePreset> Presets(Provider app) => app != Provider.Claude ? [] :
    [
        new(Phrase.Of("Never read files with passwords and keys"), new([], [], ["Read(**/.env)", "Read(**/.env.*)", "Read(**/*.pem)", "Read(**/id_rsa)", "Read(~/.ssh/**)", "Read(~/.aws/**)"])),
        new(Phrase.Of("Always ask before sending to Git or deleting"), new([], ["Bash(git push *)", "Bash(rm *)", "Bash(git reset *)", "Bash(git clean *)", "PowerShell(Remove-Item *)"], [])),
        new(Phrase.Of("Look at Git without asking"), new(["Bash(git status *)", "Bash(git diff *)", "Bash(git log *)"], [], [])),
        new(Phrase.Of("Stay off the internet"), new([], [], ["WebFetch", "WebSearch"])),
    ];

    /// The rules of before and those of the preset that aren't there yet.
    public static PermissionRules With(PermissionRules rules, PermissionRules more) => new([.. rules.Allow.Union(more.Allow)], [.. rules.Ask.Union(more.Ask)], [.. rules.Deny.Union(more.Deny)]);

    /// <param name="project">A folder whose own settings go before those of the person, or null.</param>
    public CodeSettingsRead Read(Account account, string? project = null)
    {
        var file = FileOf(account);
        var why = account.Provider == Provider.ChatGpt ? Phrase.Of("Codex keeps these in a file with everything else it knows. OmniGraft reads it and doesn’t write to it. You can open it and change it by hand.")
            : ToolShelf.CanChange(account) ? null : Phrase.Of("OmniGraft reads the accounts of the apps themselves and changes nothing in them. It changes only accounts that you added.");
        if (ReadFile(file) is not { } all) return new(file, new Dictionary<string, string>(), new Dictionary<string, SettingAbove>(), PermissionRules.None, [Phrase.Of($"{file} can’t be read. The app may leave out all of it.")], Phrase.Of("The file has to be put right first."));
        var known = All(account.Provider);
        var mistakes = new List<string>();
        var above = new Dictionary<string, SettingAbove>();
        // From the last to the first, so that the one that counts stands at the end.
        foreach (var (where, its) in Over(account.Provider, project, mistakes))
            foreach (var one in known) if (ValueOf(its, one.Key) is { Length: > 0 } value) above[one.Key] = new(value, where);
        var values = known.ToDictionary(s => s.Key, s => ValueOf(all, s.Key));
        // What Codex takes changes too often to call something wrong.
        foreach (var one in known) if (account.Provider == Provider.Claude && WrongIn(one, values[one.Key]) is { } wrong) mistakes.Add(wrong);
        if (account.Provider == Provider.Claude && all.ContainsKey("includeCoAuthoredBy")) mistakes.Add(Phrase.Of("includeCoAuthoredBy is an old name. Claude Code now calls it attribution."));
        var rules = account.Provider == Provider.Claude ? RulesIn(all, mistakes) : PermissionRules.None;
        return new(file, values, above, rules, mistakes, why);
    }

    private IEnumerable<(string Where, JsonObject Its)> Over(Provider app, string? project, List<string> mistakes)
    {
        if (app == Provider.Antigravity) yield break;
        if (project is not null)
            foreach (var name in app == Provider.Claude ? new[] { @".claude\settings.json", @".claude\settings.local.json" } : [@".codex\config.toml"])
                if (Path.Combine(project, name) is var file && File.Exists(file))
                {
                    if (ReadFile(file) is { } its) yield return (Phrase.Of($"the project’s {name}"), its);
                    else mistakes.Add(Phrase.Of($"{file} can’t be read. The app may leave out all of it."));
                }
        if (app != Provider.Claude) yield break;
        (IReadOnlyList<string> Files, IReadOnlyList<string> Texts) managed;
        try { managed = Managed(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { yield break; }
        var organisation = Phrase.Of("your organisation");
        foreach (var file in managed.Files.Where(File.Exists)) if (ReadFile(file) is { } its) yield return (organisation, its);
        foreach (var text in managed.Texts) if (Parsed(text) is { } its) yield return (organisation, its);
    }

    private static JsonObject? ReadFile(string file) => file.EndsWith(".toml", StringComparison.Ordinal) ? !File.Exists(file) ? [] : ToolShelf.JsonOf(Toml.Read(file)) as JsonObject : ToolShelf.ReadJson(file);
    private static JsonObject? Parsed(string text)
    {
        try { return JsonNode.Parse(text) is JsonObject its && its.Count >= 0 ? its : null; }
        catch (Exception e) when (e is JsonException or ArgumentException) { return null; }
    }

    /// "" when it isn't set. What has more in it than one value is given as it is written, so that nobody takes it for one that is missing.
    private static string ValueOf(JsonObject all, string key)
    {
        JsonNode? node = all;
        foreach (var part in key.Split('.')) node = (node as JsonObject)?[part];
        return node is null ? "" : ToolShelf.Text(node) ?? node.ToJsonString();
    }

    private static string? WrongIn(CodeSetting its, string value) => value.Length == 0 ? null
        : its.IsNumber ? int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var days) && days > 0 ? null : Phrase.Of($"“{its.Words}” has to be a whole number above 0, and is {value}.")
        // It can also be an object with texts of one's own.
        : its.Key == "attribution" && value[0] == '{' ? null
        // Other modes of Claude Code, which OmniGraft doesn't offer.
        : its.Key == "permissions.defaultMode" && value is "auto" or "dontAsk" or "bypassPermissions" or "manual" or "delegate" ? null
        : its.Choices.Count > 0 && its.Choices.All(c => c.Key != value) && !(its.Key == "attribution" && value == "true") ? Phrase.Of($"“{its.Words}” is {value}, which OmniGraft doesn’t know. The app may leave it out.") : null;

    private static PermissionRules RulesIn(JsonObject all, List<string> mistakes)
    {
        var its = all["permissions"] as JsonObject;
        if (its is null && all.ContainsKey("permissions")) mistakes.Add(Phrase.Of("“permissions” isn’t written as Claude Code reads it."));
        return new(Of("allow"), Of("ask"), Of("deny"));
        List<string> Of(string name)
        {
            if (its?[name] is not { } node) return [];
            var rules = (node as JsonArray)?.Select(ToolShelf.Text).ToList();
            if (rules is null || rules.Contains(null)) { mistakes.Add(Phrase.Of($"The list “{name}” of the permissions isn’t written as Claude Code reads it.")); return [.. (rules ?? []).OfType<string>()]; }
            foreach (var rule in rules.OfType<string>().Where(r => !IsRule(r))) mistakes.Add(Phrase.Of($"“{rule}” isn’t a rule as Claude Code reads them."));
            return [.. rules.OfType<string>()];
        }
    }

    /// The name of a tool, and between brackets what of it.
    public static bool IsRule(string rule) => Regex.IsMatch(rule, @"^[A-Za-z][A-Za-z0-9_*-]*(\(.+\))?\z", RegexOptions.CultureInvariant);

    /// Changes only what is given: "" takes a setting out, so that the usual one counts again. Rules are null when they stay.
    internal static void Put(Account account, JsonObject all, IReadOnlyDictionary<string, string> changed, PermissionRules? rules)
    {
        var known = All(account.Provider);
        foreach (var (key, value) in changed)
        {
            var its = known.FirstOrDefault(s => s.Key == key) ?? throw new GraftException(NotKnown);
            if (WrongIn(its, value.Trim()) is { } wrong) throw new GraftException(wrong);
            if (!its.Offers(value.Trim())) throw new GraftException(Phrase.Of($"“{its.Words}” can’t be set to {value.Trim()} here. You can do it in the file."));
            Set(all, key, value.Trim() is not { Length: > 0 } text ? null : its.IsNumber ? JsonValue.Create(int.Parse(text, CultureInfo.InvariantCulture)) : text is "true" or "false" && its.Choices.Count > 0 ? JsonValue.Create(text == "true") : JsonValue.Create(text));
        }
        if (rules is null) return;
        foreach (var (name, list) in new[] { ("allow", rules.Allow), ("ask", rules.Ask), ("deny", rules.Deny) })
        {
            if (list.FirstOrDefault(r => !IsRule(r)) is { } bad) throw new GraftException(Phrase.Of($"“{bad}” isn’t a rule as Claude Code reads them."));
            Set(all, "permissions." + name, list.Count == 0 ? null : new JsonArray([.. list.Distinct().Select(r => (JsonNode?)r)]));
        }
    }

    private static string NotKnown => Phrase.Of("The file isn’t written as OmniGraft knows it, so nothing was changed.");
    private static void Set(JsonObject all, string key, JsonNode? value)
    {
        var parts = key.Split('.');
        var at = all;
        foreach (var part in parts[..^1])
        {
            if (at[part] is JsonObject inside) { at = inside; continue; }
            if (at.ContainsKey(part)) throw new GraftException(NotKnown);
            if (value is null) return;
            at[part] = inside = [];
            at = inside;
        }
        if (value is null) at.Remove(parts[^1]); else at[parts[^1]] = value;
        if (parts.Length == 2 && at.Count == 0) all.Remove(parts[0]);
    }
}

public sealed partial class ToolShelf
{
    /// Never while the account is open, as Claude Code writes the file too.
    public void SaveSettings(Account account, IReadOnlyDictionary<string, string> changed, PermissionRules? rules)
    {
        if (account.Provider is not (Provider.Claude or Provider.Antigravity)) throw new GraftException(Phrase.Of("This can only be changed in the app itself."));
        if (!CanChange(account)) throw new GraftException(Phrase.Of("OmniGraft changes this only in accounts that you added."));
        // Permissions stay each account's own.
        if (changed.Keys.Any(k => !k.StartsWith("permissions.", StringComparison.Ordinal)) && Borrows(account).HasFlag(SetupParts.Settings)) throw new GraftException(Phrase.Of("This account uses the setup of another one. Change it there, or give this account its own setup back first."));
        if (WhyInUse(account) is { } its) throw new GraftException(its);
        Edit(CodeSettings.FileOf(account), all => CodeSettings.Put(account, all, changed, rules));
    }
}
