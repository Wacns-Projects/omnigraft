using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>What Kimi Code and Grok Build have in common: a folder for each session, two levels under "sessions", with a small file about it beside its record.</summary>
internal static class ChatSessions
{
    // Such a file has a title, times and names. One that is far larger is damaged.
    private const int LargestAbout = 4 << 20;
    /// Enough for the first prompt. A record can have hundreds of megabytes.
    private const int FarForATitle = 4 << 20;

    /// Never through a link, which could lead into another account. The usual account's own folder may have been moved with one.
    public static IReadOnlyList<DirectoryInfo> Folders(Account account)
    {
        var home = TokenRecords.Home(account);
        var root = Path.Combine(home, "sessions");
        return !Directory.Exists(root) || !account.IsDefault && (Files.IsLink(root) || Files.IsLink(home)) ? [] : Below(new(root)).SelectMany(Below).ToList();
    }

    /// Those that begin with a dot are the app's own notes.
    public static IReadOnlyList<DirectoryInfo> Below(DirectoryInfo folder)
    {
        try { return folder.EnumerateDirectories("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }).Where(d => d.Name[0] != '.').ToList(); }
        // Deleted meanwhile.
        catch (DirectoryNotFoundException) { return []; }
    }

    /// Finds the chat of each folder, or null for what is none. One that can't be read is counted.
    public static ChatList List(Account account, Func<DirectoryInfo, Chat?> chatOf, CancellationToken cancel)
    {
        var (chats, unreadable) = (new List<Chat>(), 0);
        Crew.ForEachFile(Folders(account), f => f.FullName, folder =>
        {
            try { if (chatOf(folder) is { } chat) lock (chats) chats.Add(chat); }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { Interlocked.Increment(ref unreadable); }
        }, cancel);
        return new(chats.OrderByDescending(c => c.Last).DistinctBy(c => c.Id, StringComparer.OrdinalIgnoreCase).ToList(), unreadable);
    }

    /// Null when there is no such file.
    public static JsonElement? About(string file)
    {
        for (var isAgain = false; ; isAgain = true)
        {
            try
            {
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (stream.Length > LargestAbout) throw new InvalidDataException("Too large to be about a session.");
                return JsonSerializer.Deserialize<JsonElement>(stream) is { ValueKind: JsonValueKind.Object } about ? about : throw new InvalidDataException("Not about a session.");
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }
            // It may just be written.
            catch (JsonException) when (!isAgain) { Thread.Sleep(50); }
            catch (JsonException) { throw new InvalidDataException("Not about a session."); }
        }
    }

    public static string FirstPrompt(Chat chat, ChatReader reader, CancellationToken cancel)
    {
        var prompt = "";
        ChatFiles.EachStep(chat, null, step =>
        {
            if (step.Kind == StepKind.Prompt) prompt = step.Text;
            return prompt.Length == 0 && step.Place.Offset < FarForATitle;
        }, null, cancel, reader: reader);
        return CodexChats.OneLine(prompt);
    }

    public static ChatStep New(StepKind kind, string name, string text, string call = "") => new(kind, null, name, text, default) { Call = call };
    /// With a name from Phrase.
    public static ChatStep New(StepKind kind, Func<string> name, string text, string call = "") => New(kind, "", text, call).Named(name);

    /// A tool that was called. Both apps give a tool that edits a file its path and the old and new text, or the whole text of a new file. Two more of Grok give its path and what each edit writes, or a patch.
    public static ChatStep Called(string name, JsonElement? input, string call)
    {
        if (input.Text() is ['{', ..] packed && JsonFields.Parse(packed) is { } inside) input = inside;
        // The tool of a server. A path that it is given can be anywhere, such as in a repository on the internet.
        if (name.Contains("__", StringComparison.Ordinal)) return New(StepKind.Command, name, CodexChats.Asked(input), call);
        if (input.Field("patch").Text() is { } patch && patch.TrimStart().StartsWith("*** Begin Patch", StringComparison.Ordinal)) return New(StepKind.Change, "", patch, call);
        if ((input.Field("path") ?? input.Field("file_path")).Text() is not { } file) return New(StepKind.Command, name, CodexChats.Asked(input), call);
        var text = input.Field("old_string") is { } old && input.Field("new_string") is { } now ? string.Join("\n", new[] { Marked("-", old), Marked("+", now) }.Where(t => t.Length > 0))
            : input.Field("content") is { ValueKind: JsonValueKind.String } whole ? Marked("+", whole)
            : Edits(input.Field("edits")) is { Count: > 0 } edits ? string.Join("\n", edits.Select(e => Marked("+", e)).Where(t => t.Length > 0)) : null;
        return text is null ? New(StepKind.Command, name, CodexChats.Asked(input), call) : New(StepKind.Change, FolderOf(file), text, call);

        // A list, one alone, or either in a text.
        static List<JsonElement> Edits(JsonElement? edits)
        {
            if (edits.Text() is { } packed) edits = JsonFields.Parse(packed);
            return [.. (edits is { ValueKind: JsonValueKind.Object } one ? [one] : edits.Items()).Select(e => e.Field("content")).OfType<JsonElement>()];
        }
        static string Marked(string sign, JsonElement value) => CodexChats.Whole(value).TrimEnd('\n') is { Length: > 0 } text ? sign + text.Replace("\n", "\n" + sign) : "";
    }

    /// Kimi writes the paths of Windows with the slashes of others.
    public static string FolderOf(string path) => CodexChats.Plain(path is [_, ':', '/', ..] || path.StartsWith("//", StringComparison.Ordinal) ? path.Replace('/', '\\') : path);
}

/// <summary>Turns what these apps say about taking back into the turns that ChatStep.TakesBack counts, where several prompts in a row are one. They count each place they can go back to,
/// and some of those are no prompt here, or in the middle of a turn. Then nobody can say what went, and it is 0.</summary>
internal sealed class ChatTurns
{
    /// The turn that begins at each of these places, or 0.
    private readonly List<int> places = [];
    private int turns;
    private bool isAfterPrompt, isNew;

    public int Places => places.Count;

    /// The app can go back to what comes next.
    public void Open() { places.Add(0); isNew = true; }

    /// What came before can't be taken back any more.
    public void Forget() { places.Clear(); isNew = false; }

    public ChatStep Add(ChatStep step)
    {
        if (step.Kind == StepKind.Prompt)
        {
            if (!isAfterPrompt) turns++;
            if (isNew) places[^1] = isAfterPrompt ? 0 : turns;
            (isAfterPrompt, isNew) = (true, false);
        }
        // A result is shown with its command.
        else if (step.Kind != StepKind.Result) isAfterPrompt = false;
        return step;
    }

    /// Goes back to where only so many of the places are left.
    public ChatStep BackTo(double left)
    {
        var note = ChatSessions.New(StepKind.Note, () => Phrase.Of("Taken back", "a step"), "");
        isAfterPrompt = false;
        if (left < 0 || left >= places.Count) return note;
        var turn = places[(int)left];
        places.RemoveRange((int)left, places.Count - (int)left);
        isNew = false;
        if (turn == 0) return note;
        var gone = turns - turn + 1;
        turns = turn - 1;
        return note with { TakesBack = gone };
    }
}
