using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>The Google Cloud project that the agy command offers at the next sign-in of an account. As on antigravity.google/docs/cli/settings, seen on 31 December 2026.</summary>
public static partial class GoogleProject
{
    /// The places its maker names.
    public static IReadOnlyList<string> Locations { get; } = ["global", "us", "eu"];

    /// The file of the usual account belongs to the person.
    public static bool CanSet(Account account) => account is { Provider: Provider.Antigravity, IsDefault: false, LimitsOnly: false, HomeDir: not null };

    public static (string Project, string Location) Of(Account account)
    {
        var its = Read(FileOf(account));
        string One(string name) => (its["gcp"] as JsonObject)?[name] is JsonValue value && value.TryGetValue(out string? text) ? text : "";
        return (One("project"), One("location") is var place && Locations.Contains(place) ? place : "global");
    }

    /// Without a project, both go.
    public static void Save(Account account, string project, string location)
    {
        if (!CanSet(account)) throw new GraftException(Phrase.Of("A project can be set only for an Antigravity account you added."));
        project = project.Trim();
        if (project.Length > 0 && !Id().IsMatch(project)) throw new GraftException(Phrase.Of("This isn’t the ID of a project. An ID has small letters, digits and hyphens, such as my-project-123. It isn’t the project’s name or number."));
        if (!Locations.Contains(location)) throw new GraftException(Phrase.Of("Choose one of the locations."));
        var file = FileOf(account);
        var all = Read(file);
        if (project.Length == 0 && all["gcp"] is null) return;
        var its = all["gcp"] as JsonObject ?? [];
        if (project.Length == 0) { its.Remove("project"); its.Remove("location"); } else (its["project"], its["location"]) = (project, location);
        if (its.Count == 0) all.Remove("gcp"); else if (its.Parent is null) all["gcp"] = its;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        Files.WriteAtomic(file, Encoding.UTF8.GetBytes(all.ToJsonString(new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping })));
    }

    private static string FileOf(Account account) => StatusLineSetup.FileOf(account)!;

    /// A file with remarks in it would lose them, so it is left alone.
    private static JsonObject Read(string file)
    {
        try { return Files.ReadIfThere(file) is not { } text || string.IsNullOrWhiteSpace(text) ? [] : JsonNode.Parse(text) as JsonObject ?? throw new JsonException(); }
        catch (Exception e) when (e is JsonException or ArgumentException or IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of($"{file} can’t be read, so nothing was changed.")); }
    }

    // As on cloud.google.com/resource-manager/docs/creating-managing-projects. Old ones can begin with a domain.
    [GeneratedRegex(@"^([a-z0-9.-]{3,60}:)?[a-z][a-z0-9-]{4,28}[a-z0-9]$", RegexOptions.CultureInvariant)] private static partial Regex Id();
}
