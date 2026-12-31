using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>Whose account a program uses at an entry. Program is LimitSource.App or Command for Claude, which has two, and "" for all others.
/// Who only compares entries on this PC and is never shown.</summary>
public sealed record Signed(string Program, string Who)
{
    /// As far as the files on this PC tell. A sign-in that names nobody is left out, and so is a ChatGPT account without its workspace.
    public static IReadOnlyList<Signed> Of(Account account, SignIn? signIn)
    {
        if (signIn is null or { SignedIn: false }) return [];
        if (account.Provider != Provider.Claude) return (account.Provider == Provider.ChatGpt ? signIn.Allowance : signIn.Email)?.Trim() is { Length: > 0 } who ? [new("", who.ToUpperInvariant())] : [];
        if (signIn.Accounts is not { } both) return [];
        var its = new List<Signed>();
        if (both.App != SavedLogin.None && both.AppWho is { } app) its.Add(new(LimitSource.App, app));
        if (both.Command != SavedLogin.None && both.Owner?.Who is { } command) its.Add(new(LimitSource.Command, command));
        return its;
    }
}

/// <summary>Who was signed in at an entry, by program, as Figures.Mark. Created tells an account made anew in the same folder.</summary>
public sealed record KnownPeople(DateTimeOffset Created, IReadOnlyDictionary<string, string> Marks);

/// <summary>Who belongs to which entry, in people.json, to notice when somebody else signs in. By Figures.KeyOf, without any name or address.</summary>
public sealed class SignedAs(string root)
{
    public const string FileName = "people.json";
    private string Place => Path.Combine(root, FileName);

    /// One that can't be read only means that whoever is signed in now belongs there.
    public Dictionary<string, KnownPeople> Load()
    {
        try
        {
            return Files.ReadIfThere(Place) is { } text && JsonSerializer.Deserialize<Dictionary<string, KnownPeople?>>(text) is { } all
                ? all.Where(p => p.Value?.Marks is not null).ToDictionary(p => p.Key, p => p.Value!) : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException) { return []; }
    }

    public void Save(IReadOnlyDictionary<string, KnownPeople> all) => Files.WriteAtomic(Place, JsonSerializer.Serialize(all));
}
