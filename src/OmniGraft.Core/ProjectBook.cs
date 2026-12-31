using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OmniGraft.Core;

/// <summary>What the person chose for a project folder. Was are folders it had before it was moved, so that conversations from there count for it.</summary>
public sealed record ProjectNote(string Folder)
{
    /// "" for the name of the folder.
    public string Name { get; init; } = "";
    public string Group { get; init; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Colour { get; init; }
    public bool Pinned { get; init; }
    public bool Hidden { get; init; }
    /// Put on the list by hand, so it stays without a conversation.
    public bool Added { get; init; }
    public IReadOnlyList<string> Was { get; init; } = [];

    [JsonIgnore] public bool IsEmpty => this is { Name: "", Group: "", Colour: null, Pinned: false, Hidden: false, Added: false, Was.Count: 0 };
    public const int LongestName = 100;
}

/// <summary>Everything in project-list.json. Editor is the program that folders open in, or null for the first one found.</summary>
public sealed record ProjectBook
{
    public IReadOnlyList<ProjectNote> Projects { get; init; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Editor { get; init; }
    /// What a newer version saves here.
    [JsonExtensionData] public Dictionary<string, JsonElement>? More { get; init; }

    public ProjectNote Of(string folder) => Projects.FirstOrDefault(p => ProjectList.IsSame(p.Folder, folder)) ?? new(folder);

    /// One that says nothing any more is left out.
    public ProjectBook With(string folder, Func<ProjectNote, ProjectNote> change)
    {
        var next = change(Of(folder));
        return this with { Projects = [.. Projects.Where(p => !ProjectList.IsSame(p.Folder, folder)), .. next.IsEmpty ? [] : new[] { next }] };
    }
}

/// <summary>The person's own notes about project folders, in project-list.json beside accounts.json. Nothing is written into the folders.</summary>
public sealed class ProjectNotes(string root)
{
    public const string FileName = "project-list.json";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly Lock gate = new();
    private string Place => Path.Combine(root, FileName);

    /// Nobody can make these again but the person, so a file that can't be read is an error and not an empty list.
    public ProjectBook Load() { lock (gate) return Read(); }

    public ProjectBook Change(Func<ProjectBook, ProjectBook> change)
    {
        lock (gate)
        {
            var next = change(Read());
            try { Files.WriteAtomic(Place, JsonSerializer.Serialize(next, Json)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of("The list of projects couldn’t be saved.") + " " + e.Message); }
            return next;
        }
    }

    private ProjectBook Read()
    {
        try
        {
            if (Files.ReadIfThere(Place, new UTF8Encoding(false, throwOnInvalidBytes: true)) is not { } text) return new();
            var book = JsonSerializer.Deserialize<ProjectBook>(text, Json);
            return book is { Projects: not null } && book.Projects.All(p => p is { Folder.Length: > 0, Name: not null, Group: not null, Was: not null } && p.Was.All(w => w is not null)) ? book : throw new JsonException();
        }
        catch (Exception e) when (e is JsonException or DecoderFallbackException or IOException or UnauthorizedAccessException)
        {
            throw new GraftException(Phrase.Of($"{Place} can’t be read, so nothing was changed. Fix it or move it aside."));
        }
    }

    /// The folder is somewhere else now. The accounts it is tied to go along, and its conversations stay where they are.
    public ProjectBook Move(ProjectFolders ties, string from, string to)
    {
        if (ProjectList.Problem(to) is { } problem) throw new GraftException($"{problem} {Phrase.Of("Nothing was changed.")}");
        (from, to) = (ProjectList.Clean(from), ProjectList.Clean(Files.Full(to)));
        if (ProjectList.IsSame(from, to)) return Load();
        // First, as nothing else may be lost when the notes can't be read.
        Load();
        var all = ties.All();
        foreach (var tie in all.Where(t => ProjectList.IsSame(t.Folder, from) && t.Account is not null))
        {
            // One that the new folder has already was chosen for it.
            if (!all.Any(t => t.App == tie.App && ProjectList.IsSame(t.Folder, to))) ties.Tie(tie.Account!, to);
            ties.Untie(tie.App, tie.Folder, tie.Account);
        }
        return Change(book =>
        {
            var (old, there) = (book.Of(from), book.Of(to));
            return book.With(from, n => new(n.Folder)).With(to, _ => there with
            {
                Name = there.Name.Length > 0 ? there.Name : old.Name, Group = there.Group.Length > 0 ? there.Group : old.Group, Colour = there.Colour ?? old.Colour,
                Pinned = there.Pinned || old.Pinned, Added = there.Added || old.Added,
                Was = [.. there.Was.Concat(old.Was).Append(from).Where(w => !ProjectList.IsSame(w, to)).Distinct(StringComparer.OrdinalIgnoreCase)],
            });
        });
    }
}

/// <summary>How much one account worked in a project.</summary>
public sealed record ProjectUse(Account Account, int Count, DateTimeOffset Last);

/// <summary>A project folder with who worked there, the newest first, and which accounts are tied to it.</summary>
public sealed record Project(string Folder, ProjectNote Note, IReadOnlyList<ProjectUse> Uses, IReadOnlyList<ProjectFolder> Tied)
{
    public int Count => Uses.Sum(u => u.Count);
    public DateTimeOffset? Last => Uses.Count == 0 ? null : Uses.Max(u => u.Last);
}

/// <summary>Puts the folders of conversations, those tied to accounts and those added by hand into one list.</summary>
public static class ProjectList
{
    public static bool IsSame(string a, string b) => Clean(a).Equals(Clean(b), StringComparison.OrdinalIgnoreCase);

    /// The project of a folder, which is another one only for copies that agents work in. A drive alone keeps its sign, or it would be the folder a program is in.
    public static string Clean(string folder) => TokenRecords.ProjectOf(folder) is var its && its is [_, ':'] ? its + '\\' : its;

    /// Why it can't be opened, or null. Another PC isn't asked.
    public static string? Problem(string folder) => folder.Length >= 2 && folder[1] == ':' && StartFolder.IsOnDrive(folder) ? StartFolder.Problem(folder) : Phrase.Of("This folder isn’t on a drive of this PC, so it can’t be opened from here.");

    public static IReadOnlyList<Project> Of(IEnumerable<Chat> chats, IReadOnlyList<ProjectFolder> tied, ProjectBook book)
    {
        var its = new Dictionary<string, (List<Chat> Chats, List<ProjectFolder> Tied)>(StringComparer.OrdinalIgnoreCase);
        var moved = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var note in book.Projects) foreach (var was in note.Was) moved[Clean(was)] = Clean(note.Folder);
        // What has notes of its own is a project again.
        foreach (var note in book.Projects) moved.Remove(Clean(note.Folder));
        (List<Chat> Chats, List<ProjectFolder> Tied) At(string folder)
        {
            folder = Clean(folder);
            folder = moved.GetValueOrDefault(folder) ?? folder;
            return its.TryGetValue(folder, out var there) ? there : its[folder] = ([], []);
        }
        foreach (var note in book.Projects) At(note.Folder);
        foreach (var tie in tied) At(tie.Folder).Tied.Add(tie);
        // A copy has the messages of another one, which would count twice.
        foreach (var chat in chats) if (chat.Folder.Trim().Length > 0 && chat is { CopyOf: null, Helper: null }) At(chat.Folder).Chats.Add(chat);
        return [.. its.Select(p => new Project(p.Key, book.Of(p.Key), [.. p.Value.Chats.GroupBy(c => (c.Home.Provider, c.Home.Created, c.Home.DataDir, c.Home.HomeDir)).Select(g => new ProjectUse(g.First().Home, g.Count(), g.Max(c => c.Last))).OrderByDescending(u => u.Last)], p.Value.Tied))
            // Only a name or a colour of a folder that nothing else knows any more.
            .Where(p => p.Uses.Count > 0 || p.Tied.Count > 0 || p.Note.Added || p.Note.Was.Count > 0)];
    }
}
