using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>Finds the accounts saved in Codex Account Switcher. Only its list is read,
/// never a saved login: OpenAI replaces a login when it renews, so two tools
/// holding one copy each would end up signing one of them out.</summary>
public static class CodexSwitcher
{
    /// Source is what an account made from this one remembers, so it is offered once.
    public sealed record Login(Provider Provider, string Name, string Source);

    private sealed record Entry(string? Id, string? Provider, string? DisplayName, string? Email);
    private sealed record State(List<Entry?>? Accounts, string? ActiveAccountID, string? ActiveAntigravityAccountID);

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    public static IReadOnlyList<Login> Find() => Find(Apps.Local);

    /// The active accounts are left out: they are the ones the default apps use.
    public static IReadOnlyList<Login> Find(string local)
    {
        var file = Path.Combine(local, "Codex Account Switcher", "accounts.json");
        State state;
        try { state = JsonSerializer.Deserialize<State>(File.ReadAllText(file), Json) ?? throw new JsonException(); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return []; }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            throw new GraftException($"Codex Account Switcher's list, {file}, can't be read. Open the Switcher to check it, then try again.");
        }
        var found = new List<Login>();
        foreach (var entry in state.Accounts ?? [])
        {
            if (entry is not { Id.Length: > 0 }) continue;
            // Lists from before the Switcher knew Antigravity name no provider.
            Provider? provider = entry.Provider switch
            {
                null or "codex" => Provider.ChatGpt,
                "antigravity" => Provider.Antigravity,
                _ => null,
            };
            var active = provider == Provider.Antigravity ? state.ActiveAntigravityAccountID : state.ActiveAccountID;
            if (provider is null || entry.Id.Equals(active, StringComparison.OrdinalIgnoreCase)) continue;
            var name = string.IsNullOrWhiteSpace(entry.DisplayName) ? entry.Email ?? "" : entry.DisplayName;
            // An address would make a long name that shows up in folders and shortcuts.
            name = name.Split('@')[0].Trim();
            found.Add(new(provider.Value, name.Length > 0 ? name : Providers.Key(provider.Value), "codex-switcher:" + entry.Id));
        }
        return found;
    }
}
