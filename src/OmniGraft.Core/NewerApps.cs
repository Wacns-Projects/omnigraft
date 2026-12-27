namespace OmniGraft.Core;

/// <summary>Apps that versions before 0.7.32 don't know. Those refuse a whole list with one of them in it, and whoever goes back to one would lose sight of all accounts.
/// So what belongs to these apps is in a file of its own beside each such list, which older versions leave alone.</summary>
internal static class NewerApps
{
    public const string Accounts = "more-accounts.json", Defaults = "more-defaults.json", Projects = "more-projects.json";

    public static bool Has(Provider app) => app > Provider.Antigravity;

    public static string FileFor(string name, bool isNewer) => isNewer ? "more-" + name : name;
    public static IReadOnlyList<string> Both(string name) => [FileFor(name, false), FileFor(name, true)];
}

/// <summary>For an app whose records OmniGraft can't read yet.</summary>
internal sealed class NoChats : ChatReader
{
    public override ChatList List(Account account, CancellationToken cancel) => new([]);
    public override Func<System.Text.Json.JsonElement, IEnumerable<ChatStep>> Steps(ChatPart part) => _ => [];
}
