using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>An account's name as an assistant gets it, and the one it has here.</summary>
public sealed record SentName(Provider App, string Name, string Here);

/// <summary>Which names an assistant gets. It is the one the person sees, but one that OmniGraft made from an email address, or may have made from one,
/// is replaced by a number, until the person renames the account. A needless number is better than an address.</summary>
public static partial class SentNames
{
    /// Every name that can be sent, of the accounts and of the folders whose tokens are counted.
    public static IReadOnlyList<SentName> All(string root)
    {
        var all = new AccountStore(root).All();
        try { all = [.. all, .. TokenPlaces.Accounts(TokenChoices.Load(root), all)]; }
        // Then no tokens are sent either.
        catch (GraftException) { }
        return Of(all);
    }

    internal static IReadOnlyList<SentName> Of(IReadOnlyList<Account> all) => [.. all.Select(a => new SentName(a.Provider, Of(a, all), a.Name))];

    /// For a person to read, a line for each app.
    public static string Lines(IEnumerable<SentName> names) => string.Join("\n", names.GroupBy(n => n.App)
        .Select(g => $"{Providers.Label(g.Key)}: {string.Join(Phrase.Comma, g.Select(n => n.Name == n.Here ? n.Name : Phrase.Of($"{n.Name} (here “{n.Here}”)")))}"));

    internal static string Of(Account account, IReadOnlyList<Account> all)
    {
        if (account.IsDefault) return Account.DefaultName;
        var name = McpAnswers.Plain(account.Name, "");
        return name.Length == 0 || Numbered().IsMatch(name) || IsMade(account, name) ? $"account {all.Where(a => a.Provider == account.Provider).ToList().IndexOf(account) + 1}" : name;
    }

    private static bool IsMade(Account account, string name)
    {
        // Named after the folder, whose parent can be the person's own. Sign-ins there are never opened for a name.
        if (account.IsPlace || account.LimitsOnly) return IsFrom(name, TokenPlaces.NameFor(account.HomeDir!, account.Provider, []));
        if (account.NameFromEmail == true) return true;
        var (isFirst, isImported) = (IsFirstName(account), account.Imported || account.Source is not null);
        // Imported before that was noted. Claude Graft gave whole addresses only, in which the @ became a dash or was cut off.
        if (account.NameFromEmail is null && isFirst && isImported && (account.Source is not null || name.Contains('-') || name.Length > 30)) return true;
        // The sign-in of Claude names nobody.
        if (account.Provider == Provider.Claude) return false;
        var email = SignIn.Read(account).Email;
        if (email is not null && IsFrom(name, ClaudeGraft.AccountName(email, []))) return true;
        if (!isFirst || account.NameFromEmail == false && !isImported) return false;
        // A login from a file was named after the part before the @, and nothing tells such an account from one that the person added.
        return email is null ? account.NameFromEmail is null && account.Provider == Provider.ChatGpt : IsFrom(name, ClaudeGraft.AccountName(email.Split('@')[0], []));
    }

    /// The folders keep the name that the account had first.
    private static bool IsFirstName(Account account) => Path.GetFileName(Path.GetDirectoryName(account.HomeDir!)) is { } folder
        && folder.StartsWith(account.Name, StringComparison.OrdinalIgnoreCase) && FolderEnd().IsMatch(folder[account.Name.Length..]);

    private static bool IsFrom(string name, string made) => name.StartsWith(made, StringComparison.OrdinalIgnoreCase) && Number().IsMatch(name[made.Length..]);

    /// Whether a name that is made from this text tells an email address, or the part of it before the @.
    internal static bool TellsEmail(string text, string? email = null) => text.Contains('@') || ClaudeGraft.AccountName(text, []) is var name
        && (Address().IsMatch(name) || email is { Length: > 0 } && (name == ClaudeGraft.AccountName(email, []) || name == ClaudeGraft.AccountName(email.Split('@')[0], [])));

    [GeneratedRegex("^(-[0-9]+)?$")] private static partial Regex Number();
    [GeneratedRegex("^(-[0-9]+|-[0-9a-f]{6})?$")] private static partial Regex FolderEnd();
    /// One that the person gave an added folder could be taken for one of these.
    [GeneratedRegex("^account [0-9]+$", RegexOptions.IgnoreCase)] private static partial Regex Numbered();
    /// "jane-example-com", which another tool can have made of an address.
    [GeneratedRegex("^.+-.+-[a-z]{2,}$")] private static partial Regex Address();
}
