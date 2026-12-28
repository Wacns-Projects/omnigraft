namespace OmniGraft.Core;

/// <summary>What belongs to a session of Kimi Code or Grok Build, as their public sources of 2.11.1 and 1.0.45 say: its folder. All else that names a session is a hint that the app makes anew,
/// or that may name one that is gone. A helper agent of Grok has a session of its own, which goes with the one that started it.</summary>
internal static partial class SessionFiles
{
    public static bool Are(Provider app) => app is Provider.Kimi or Provider.Grok;

    /// sessions/GROUP/ID, or null when the record isn't where the app has it.
    public static string? FolderOf(Chat chat)
    {
        var sessions = Path.Combine(Files.Full(TokenRecords.Home(chat.Home)), "sessions");
        if (!Files.IsInside(chat.File, sessions)) return null;
        var parts = Path.GetRelativePath(sessions, Files.Full(chat.File)).Split(Path.DirectorySeparatorChar);
        return parts.Length > 2 && parts[1].Equals(chat.Id, StringComparison.OrdinalIgnoreCase) && Path.Combine(parts[2..]).Equals(Record(chat.Home.Provider), StringComparison.OrdinalIgnoreCase) ? Path.Combine(sessions, parts[0], parts[1]) : null;
    }

    private static string Record(Provider app) => app == Provider.Kimi ? Path.Combine("agents", "main", "wire.jsonl") : "updates.jsonl";
    public static bool IsRecord(Provider app, string file) => file.EndsWith(Path.DirectorySeparatorChar + Record(app), StringComparison.OrdinalIgnoreCase);

    /// What the app finds a session by, and then the record come first. They go last and come back last, so that the app never sees half of one.
    public static (List<string> Files, List<string> Folders) Belonging(Chat chat)
    {
        var (app, home) = (chat.Home.Provider, Files.Full(TokenRecords.Home(chat.Home)));
        var folder = FolderOf(chat) ?? throw new GraftException(Phrase.Of("This conversation isn't where its app keeps them, so OmniGraft leaves it alone."));
        var (files, folders) = (new List<string>(), new List<string>());
        foreach (var session in app == Provider.Grok ? WithHelpers(chat.Home, folder) : [folder])
        {
            if (DeletedChats.HasLink(session, home)) throw DeletedChats.Linked();
            Add(session);
        }
        string[] first = app == Provider.Kimi ? ["state.json", Path.Combine("session-meta", "state.json"), Record(app)] : ["summary.json", Record(app)];
        var ordered = first.Select(name => Path.Combine(folder, name)).Where(File.Exists).ToList();
        if (ordered.Count < 2) throw new GraftException(Phrase.Of("This conversation isn't there any more."));
        ordered.AddRange(files.Where(f => !ordered.Contains(f, StringComparer.OrdinalIgnoreCase)));
        return (ordered, folders);

        void Add(string at)
        {
            if (Files.IsLink(at)) throw DeletedChats.Linked();
            folders.Add(at);
            foreach (var file in Directory.EnumerateFiles(at))
                if (File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint)) throw DeletedChats.Linked();
                else files.Add(file);
            foreach (var inside in Directory.EnumerateDirectories(at)) Add(inside);
        }
    }

    /// The IDs of the sessions that these folders are of, the first one's first.
    public static IReadOnlyList<string> IdsOf(string home, IEnumerable<string> folders) => [.. SessionsOf(home, folders).Select(f => Path.GetFileName(f)!)];
    public static IEnumerable<string> SessionsOf(string home, IEnumerable<string> folders) => folders.Where(f => Path.GetRelativePath(home, f).Split(Path.DirectorySeparatorChar) is ["sessions", _, _]);

    /// Whether another folder of this account has one of these sessions. The app then finds neither, or the wrong one.
    public static bool AreElsewhere(Account account, IReadOnlyList<string> folders)
    {
        var ids = IdsOf(Files.Full(TokenRecords.Home(account)), folders).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return ChatSessions.Folders(account).Any(f => ids.Contains(f.Name) && !folders.Any(its => Files.Same(its, f.FullName)));
    }

    /// Helpers can start others. One that another session names too stays, and so do all when a session can't be read, which may name them.
    private static List<string> WithHelpers(Account account, string folder)
    {
        var all = ChatSessions.Folders(account).Select(f => f.FullName).Append(folder).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Dictionary<string, List<string>> named;
        try { named = all.ToDictionary(f => f, Named, StringComparer.OrdinalIgnoreCase); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return [folder]; }
        var its = new List<string> { folder };
        Dictionary<string, HashSet<string>>? spawned = null;
        for (var i = 0; i < its.Count; i++)
            foreach (var id in named[its[i]])
                if (all.Where(f => id.Equals(Path.GetFileName(f), StringComparison.OrdinalIgnoreCase)).ToList() is [var helper] && !its.Contains(helper, StringComparer.OrdinalIgnoreCase) && IsHelper(helper, Path.GetFileName(its[i]))
                    && !all.Any(f => !f.Equals(its[i], StringComparison.OrdinalIgnoreCase) && named[f].Contains(id, StringComparer.OrdinalIgnoreCase)))
                {
                    try { spawned ??= all.ToDictionary(f => f, Spawned, StringComparer.OrdinalIgnoreCase); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return [folder]; }
                    if (!all.Any(f => !f.Equals(helper, StringComparison.OrdinalIgnoreCase) && !its.Contains(f, StringComparer.OrdinalIgnoreCase) && spawned[f].Contains(id))) its.Add(helper);
                }
        return its;
    }

    private static List<string> Named(string session) => new DirectoryInfo(Path.Combine(session, "subagents")) is { Exists: true } place && !Files.IsLink(place.FullName)
        ? [.. ChatSessions.Below(place).Select(f => ChatSessions.About(Path.Combine(f.FullName, "meta.json")).Field("child_session_id").Text()).OfType<string>().Where(ChatResume.IsId)] : [];

    /// What its record says it started. A copy that Grok makes of a session has these lines and not the folder with their names, and still shows what the helpers did.
    private static HashSet<string> Spawned(string session)
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (Path.Combine(session, Record(Provider.Grok)) is var file && !File.Exists(file)) return ids;
        using var reader = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        while (reader.ReadLine() is { } line)
            if (line.Contains("subagent_spawned", StringComparison.Ordinal)) ids.UnionWith(AnyId().Matches(line).Select(m => m.Value));
        return ids;
    }

    [System.Text.RegularExpressions.GeneratedRegex("[0-9A-Fa-f]{8}(-[0-9A-Fa-f]{4}){3}-[0-9A-Fa-f]{12}")]
    private static partial System.Text.RegularExpressions.Regex AnyId();

    private static bool IsHelper(string session, string of)
    {
        try
        {
            return ChatSessions.About(Path.Combine(session, "summary.json")) is { } about && about.Field("session_kind").Text()?.StartsWith("subagent", StringComparison.Ordinal) == true
                && (about.Field("parent_session_id").Text() is not { } parent || parent.Equals(of, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return false; }
    }
}
