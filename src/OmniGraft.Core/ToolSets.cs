using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OmniGraft.Core;

/// <summary>Something that a set holds, by its kind and name.</summary>
public sealed record ToolSetPart(ToolKind Kind, string Name, string What);

/// <summary>Connected tools, skills, commands and helper agents under a name, to give to other accounts. Folder is the set's own, with copies of all of it. LeftOut names what wasn't saved, as it can have a key in it.</summary>
public sealed record ToolSet(string Folder, string Name, Provider App, IReadOnlyList<ToolSetPart> Parts, IReadOnlyList<string> LeftOut);

/// <summary>What came of giving a set to an account: the names it got, those it had already, those its app can't have from here, and what went wrong.</summary>
public sealed record ToolSetGiven(IReadOnlyList<string> Given, IReadOnlyList<string> Had, IReadOnlyList<string> NotFor, IReadOnlyList<string> Wrong);

/// <summary>The saved sets, each in a folder of its own in tool-sets. A version before 0.10 doesn't know them, and reads setting-sets.json as before.</summary>
public sealed class ToolSets(string root, ToolShelf shelf)
{
    public const string FolderName = "tool-sets";
    internal const string FileName = "set.json";
    public const int LongestName = SettingSet.LongestName;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private string Place => Path.Combine(root, FolderName);

    /// One that can't be read is left out here and stays where it is.
    public (IReadOnlyList<ToolSet> Sets, int Unread) Load()
    {
        if (!Directory.Exists(Place)) return ([], 0);
        var all = new DirectoryInfo(Place).EnumerateDirectories().Where(d => !d.Name.EndsWith(".tmp", StringComparison.Ordinal)).Select(d => Read(d.FullName)).ToList();
        return ([.. all.OfType<ToolSet>().OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(s => s.App)], all.Count(s => s is null));
    }

    private static ToolSet? Read(string folder)
    {
        try
        {
            if (ToolShelf.ReadJson(Path.Combine(folder, FileName)) is not { Count: > 0 } its || ToolShelf.Text(its["Name"]) is not { Length: > 0 } name || Enum.GetValues<Provider>().Where(p => Providers.Key(p) == ToolShelf.Text(its["App"])).ToList() is not [var app]) return null;
            return new(folder, name, app, ToolShelf.PartsIn(folder, its["Servers"] as JsonObject ?? []), ToolShelf.TextsOf(its["LeftOut"]));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    public ToolSet Keep(Account from, string name, IReadOnlyList<Tool> tools)
    {
        name = name.Trim();
        if (name.Length is 0 or > LongestName || name.Any(char.IsControl)) throw new GraftException(Phrase.Of("Give the set a name."));
        if (Load().Sets.Any(s => s.App == from.Provider && s.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) throw new GraftException(Phrase.Of($"There is a set “{name}” already. Choose another name, or delete that one first."));
        var (target, id) = (Place, Guid.NewGuid().ToString("N"));
        var next = Path.Combine(target, id + ".tmp");
        try
        {
            Directory.CreateDirectory(next);
            var (servers, leftOut, count) = shelf.PutInto(next, from, tools);
            if (count == 0) throw new GraftException(leftOut.Count > 0 ? Phrase.Of("All of it can have a key in it, so there is nothing to save. Copy it to the other account instead.") : Phrase.Of("Choose what the set should have."));
            File.WriteAllText(Path.Combine(next, FileName), new JsonObject { ["Name"] = name, ["App"] = Providers.Key(from.Provider), ["Servers"] = servers, ["LeftOut"] = new JsonArray([.. leftOut.Select(n => (JsonNode?)n)]) }.ToJsonString(Json), new UTF8Encoding(false));
            Files.Move(next, Path.Combine(target, id));
            shelf.Origins?.Moved(next, Path.Combine(target, id));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException($"{Phrase.Of("The set couldn’t be saved.")} {e.Message}"); }
        finally { if (Directory.Exists(next)) Files.DeleteTree(next); shelf.Origins?.Forget(next); }
        return Read(Path.Combine(target, id)) ?? throw new GraftException(Phrase.Of("The set couldn’t be saved."));
    }

    public ToolSetGiven Give(ToolSet its, Account to) => shelf.GiveFrom(its, (ToolShelf.ReadJson(Path.Combine(its.Folder, FileName)) ?? throw new GraftException(Phrase.Of("The set can’t be read.")))["Servers"] as JsonObject ?? [], to);

    public void Drop(ToolSet its)
    {
        if (!Files.IsInside(its.Folder, Place) || !Directory.Exists(its.Folder)) throw new GraftException(Phrase.Of("It isn’t there any more."));
        shelf.Recycle(its.Folder);
        shelf.Origins?.Forget(its.Folder);
    }
}
