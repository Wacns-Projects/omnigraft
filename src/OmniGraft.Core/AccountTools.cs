using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>Finds the accounts that other tools for several accounts saved: codex-auth, caam, claude-swap, codex-switcher, CC Switch and Cockpit Tools. It only reads their lists.
/// Where a tool keeps a login of ChatGPT as Codex itself writes it, that can be brought along when the person asks. The others are added by name.</summary>
public static partial class AccountTools
{
    public sealed record Found(string Tool, CodexSwitcher.Login Login);

    public static IReadOnlyList<Found> Find(IReadOnlyList<Account> all) => Find(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.GetEnvironmentVariable, all, Launcher.UsualCodexHomes);

    /// What a tool uses right now is left out, because that is the default account here. So is a login that an account here has already.
    internal static IReadOnlyList<Found> Find(string home, Func<string, string?> variable, IReadOnlyList<Account> all, IReadOnlyList<string> usualHomes)
    {
        var found = new List<Found>();
        // One that can't be read only has nothing to offer.
        foreach (var find in new Func<IEnumerable<Found>>[] { () => CodexAuth(variable("CODEX_HOME") is { Length: > 0 } its ? its : Path.Combine(home, ".codex")), () => Caam(VaultOf(home, variable), Path.Combine(home, ".claude", ".credentials.json")), () => ClaudeSwap(home), () => Switcher(home), () => CcSwitch(home),
            () => Cockpit(home, variable, Provider.Antigravity, "accounts.json", "antigravity_accounts.sqlite"), () => Cockpit(home, variable, Provider.ChatGpt, "codex_accounts.json", "codex_accounts.sqlite"),
            () => Cockpit(home, variable, Provider.Claude, "claude_accounts.json", null), () => Cockpit(home, variable, Provider.Grok, "grok_accounts.json", null) })
            try { found.AddRange(find().ToList()); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException) { }
        return found.Where(f => !IsHere(f.Login, all, usualHomes)).ToList();
    }

    private static bool IsHere(CodexSwitcher.Login login, IReadOnlyList<Account> all, IReadOnlyList<string> usualHomes)
    {
        if (login.File is not { } file) return false;
        try { return CodexLogin.Read(file).UserOf(all, usualHomes) is not null; }
        catch (Exception e) when (e is GraftException or IOException or UnauthorizedAccessException) { return false; }
    }

    // As in github.com/Loongphy/codex-auth, src/registry, seen on 31 December 2026.
    private static IEnumerable<Found> CodexAuth(string codex)
    {
        var folder = Path.Combine(codex, "accounts");
        var list = Read(Path.Combine(folder, "registry.json"));
        var active = list.Field("active_account_key").Text();
        foreach (var entry in list.Field("accounts").Items())
        {
            if (entry.Field("account_key").Text() is not { Length: > 0 } key || key == active) continue;
            var file = Path.Combine(folder, Convert.ToBase64String(Encoding.UTF8.GetBytes(key)).TrimEnd('=').Replace('+', '-').Replace('/', '_') + ".auth.json");
            // One with a key instead of a sign-in has nothing that Codex renews.
            var brings = entry.Field("auth_mode").Text() is null or "chatgpt" && File.Exists(file);
            yield return Of("codex-auth", Provider.ChatGpt, key, First(entry, "alias", "account_name", "email"), entry.Field("email").Text(), brings ? file : null);
        }
    }

    // As in github.com/Dicklesworthstone/coding_agent_account_manager, internal/authfile, seen on 31 December 2026.
    private static IEnumerable<Found> Caam(string vault, string used)
    {
        foreach (var (name, app) in new[] { ("codex", Provider.ChatGpt), ("claude", Provider.Claude) })
        {
            var folder = Path.Combine(vault, name);
            if (!AppCaches.IsFolder(folder)) continue;
            // The one in use is the default account here.
            foreach (var profile in Directory.EnumerateDirectories(folder).Select(p => Path.GetFileName(p)!).Where(p => !Backups().IsMatch(p) && !(app == Provider.Claude && IsSame(Path.Combine(folder, p, ".credentials.json"), used))))
                yield return Of("caam", app, name + "/" + profile, profile, null, app == Provider.ChatGpt && Path.Combine(folder, profile, "auth.json") is var file && File.Exists(file) ? file : null);
        }
    }

    private static bool IsSame(string file, string other)
    {
        try { return File.Exists(file) && File.Exists(other) && File.ReadAllBytes(file).AsSpan().SequenceEqual(File.ReadAllBytes(other)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private static string VaultOf(string home, Func<string, string?> variable) => variable("CAAM_HOME") is { Length: > 0 } own ? Path.Combine(own, "data", "vault")
        : Path.Combine(variable("XDG_DATA_HOME") is { Length: > 0 } data ? data : Path.Combine(home, ".local", "share"), "caam", "vault");

    // As in github.com/realiti4/claude-swap, src/claude_swap/switcher.py, seen on 31 December 2026.
    private static IEnumerable<Found> ClaudeSwap(string home)
    {
        var list = Read(Path.Combine(home, ".claude-swap-backup", "sequence.json"));
        if (list.Field("accounts") is not { ValueKind: JsonValueKind.Object } accounts) yield break;
        var active = list.Field("activeAccountNumber")?.ToString();
        foreach (var entry in accounts.EnumerateObject())
            if (entry.Name != active && entry.Value.Field("kind").Text() != "api_key")
                yield return Of("claude-swap", Provider.Claude, entry.Value.Field("added").Text() + entry.Name, First(entry.Value, "alias", "email"), entry.Value.Field("email").Text(), null);
    }

    // As in github.com/Lampese/codex-switcher, src-tauri/src/types.rs, seen on 31 December 2026. It keeps logins in a form of its own.
    private static IEnumerable<Found> Switcher(string home)
    {
        var list = Read(Path.Combine(home, ".codex-switcher", "accounts.json"));
        var active = list.Field("active_account_id").Text();
        foreach (var entry in list.Field("accounts").Items())
            if (entry.Field("id").Text() is { Length: > 0 } id && id != active)
                yield return Of("codex-switcher", Provider.ChatGpt, id, First(entry, "name", "email"), entry.Field("email").Text(), null);
    }

    // As in github.com/farion1231/cc-switch, src-tauri/src/database, seen on 31 December 2026. Services with a key are in the same table, and only the cards of official accounts have such an ID.
    private static IEnumerable<Found> CcSwitch(string home)
    {
        var file = Path.Combine(home, ".cc-switch", "cc-switch.db");
        if (!File.Exists(file)) yield break;
        List<(string Id, string App, string Name)> cards;
        using (var data = Sqlite.Open(file))
            cards = data.Read("SELECT id, app_type, name FROM providers WHERE is_current = 0 AND id LIKE '%-official-acct-%' ORDER BY sort_index, created_at", r => (r.Text(0) ?? "", r.Text(1) ?? "", r.Text(2) ?? ""));
        foreach (var (id, kind, title) in cards)
        {
            Provider? app = kind switch { "claude" => Provider.Claude, "codex" => Provider.ChatGpt, "agy" => Provider.Antigravity, "grokbuild" => Provider.Grok, _ => null };
            if (app is not { } its) continue;
            // "OpenAI Official (jo@example.com)", unless the person gave it another name.
            var login = InBrackets().Match(title) is { Success: true } brackets && brackets.Groups[1].Value.Contains('@') ? brackets.Groups[1].Value : title;
            yield return Of("CC Switch", its, id, login, login.Contains('@') ? login : null, null);
        }
    }

    // As in github.com/jlcodes99/cockpit-tools, src-tauri/src/modules, seen on 31 December 2026: only where the lists are and what their fields are called. The logins themselves are encrypted.
    private static IEnumerable<Found> Cockpit(string home, Func<string, string?> variable, Provider app, string list, string? database)
    {
        if (CockpitFolder(home, variable) is not { } folder) return [];
        // Later versions keep the list in a database, and the file from before can stay beside it.
        var (current, accounts) = database is not null && Path.Combine(folder, database) is var file && File.Exists(file) ? Rows(file)
            : Entries(Read(Path.Combine(folder, list)));
        // One without an address has a key instead of a sign-in.
        return accounts.Where(a => a.Id.Length > 0 && a.Id != current && a.Email.Contains('@')).Select(a => Of("Cockpit Tools", app, Providers.Key(app) + "/" + a.Id, a.Email, a.Email, null));

        static (string?, List<(string Id, string Email)>) Entries(JsonElement? kept) =>
            (kept.Field("current_account_id").Text(), [.. kept.Field("accounts").Items().Select(e => (e.Field("id").Text() ?? "", e.Field("email").Text() ?? ""))]);
        static (string?, List<(string Id, string Email)>) Rows(string file)
        {
            using var data = Sqlite.Open(file);
            var state = data.Read("SELECT state FROM account_index_state WHERE singleton = 1", r => r.Text(0)).FirstOrDefault() is { } text ? JsonFields.Parse(text) : null;
            // A list that is just taken over from the file has another number, and isn't whole yet.
            return (state.Field("current_id").Text(), data.Read("SELECT account_id, email FROM summaries WHERE source = ? ORDER BY position", r => (r.Text(0) ?? "", r.Text(1) ?? ""), (long)(state.Field("source").Number() ?? 0)));
        }
    }

    private static string? CockpitFolder(string home, Func<string, string?> variable)
    {
        var chosen = variable("COCKPIT_TOOLS_DATA_DIR") is { Length: > 0 } own ? own : Read(Path.Combine(home, ".cockpit_tools-data-root.json")).Text();
        if (chosen is not null) return TokenPlaces.IsLocal(chosen) && Directory.Exists(chosen) ? chosen : null;
        return new[] { ".cockpit_tools", ".antigravity_cockpit" }.Select(f => Path.Combine(home, f)).FirstOrDefault(Directory.Exists);
    }

    private static Found Of(string tool, Provider app, string id, string name, string? email, string? file)
    {
        var tellsEmail = SentNames.TellsEmail(name, email);
        name = name.Split('@')[0].Trim();
        // What a tool calls an account can hold its address, so only a code of it is kept.
        var source = $"{tool}-tool:{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(id)))[..16]}";
        return new(tool, new(app, name.Length > 0 ? name : Providers.Key(app), source, null, file, tellsEmail));
    }

    private static string First(JsonElement entry, params string[] names) => names.Select(n => entry.Field(n).Text()).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t)) ?? "";
    private static JsonElement? Read(string file) => Files.ReadIfThere(file) is { } text ? JsonFields.Parse(text) : null;

    [GeneratedRegex(@"\(([^()]+)\)\s*$", RegexOptions.CultureInvariant)] private static partial Regex InBrackets();
    [GeneratedRegex("^(_original$|_backup_|_auto_backup_|\\.)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex Backups();
}
