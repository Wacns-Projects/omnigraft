using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>A conversation as the list shows it. Nothing of it is saved. Home is the account whose folder holds it, and File
/// is its record, or its folder when it has none that can be read.</summary>
public sealed record Chat(Account Home, string Id, string File, string Title, string Folder, DateTimeOffset Last)
{
    public DateTimeOffset? Started { get; init; }
    public string Branch { get; init; } = "";
    public bool Archived { get; init; }
    public long Size { get; init; }
    /// The account whose app lists it, when that isn't Home.
    public Account? ListedBy { get; init; }
    /// Why it can only be read, such as a chat of the Claude app's own agents. Null when it can be continued.
    public string? OnlyRead { get; init; }
    /// Set when it is the work of a helper agent, which is a record of its own but no conversation in the list.
    public Helper? Helper { get; init; }

    /// The title for a file, which stays English. Another one than Title only where OmniGraft put words to it.
    public string EnglishTitle { get => field ?? Title; init; }

    /// The folder of the project. Agents work in copies of it, which belong to it.
    public string Project => TokenRecords.ProjectOf(Folder);

    /// Set for a record that the app doesn't go on in, such as from before a chat was taken back. Such a one has the id of the chat too.
    public string Version { get; init; } = "";

    /// The name of its first message, which a copy has too. Only for Claude, and "" when it isn't near the beginning.
    internal string Begin { get; init; } = "";
    /// The id of the chat that has all of its messages, when there is one.
    public string? CopyOf { get; init; }

    /// The app has a list, and this isn't in it. Only for Codex.
    public bool IsUnlisted { get; init; }
    /// The same for the Claude app, in whose list most conversations of the command never are.
    public bool MissesInClaude { get; init; }

    /// When the tool deletes it, unless it is used until then. Null when it never does.
    public DateTimeOffset? EndsOn { get; init; }
    /// OmniGraft has a copy of it as it is now.
    public bool HasCopy { get; init; }
    /// It is that copy, because the original is gone.
    public bool IsKeptCopy { get; init; }

    /// Set for one that was deleted here and can be put back. Its File isn't there then.
    public Deletion? Deleted { get; init; }

    /// The same chat after another look. The id alone isn't enough, because another folder can hold a copy.
    public string Key => $"{Home.Provider}|{Files.Full(TokenRecords.Home(Home))}|{Id}{(Version.Length > 0 ? "|" + Version : "")}{(Deleted is { } gone ? "|" + gone.Place : "")}".ToUpperInvariant();
}

/// <summary>An agent that worked for a conversation. Call is what its step has, or the id of a workflow, which is in the result of its command.
/// Kind is the sort of agent, and Workflow the name of the one it was part of. Each can be "".</summary>
public sealed record Helper(string Call, string Kind = "", string Workflow = "");

/// <summary>What a helper used. Model is the one with the most tokens.</summary>
public sealed record HelperUse(string Model, long Tokens)
{
    /// The app itself marked a count as one that may be too low.
    public bool IsLow { get; init; }
}

/// <summary>The chats of one account. Copies counts those of Codex that were left out because their original in Claude is still here.</summary>
public sealed record ChatList(IReadOnlyList<Chat> Chats, int Unreadable = 0, int Copies = 0)
{
    /// How many of the unreadable ones are copies that OmniGraft kept.
    public int LostCopies { get; init; }
}

/// <summary>What a part of a conversation is. Change is a command that edits a file, and Note is what the app added by itself.</summary>
public enum StepKind { Prompt, Reply, Thinking, Command, Result, Change, Picture, Note }

/// <summary>Where a step is saved: the line that begins at Offset, unpacked if the file is packed, and which part of it.</summary>
public readonly record struct StepPlace(string File, long Offset, int Part);

/// <summary>One part of a conversation. Name is the tool of a command, the file of a change, if it is known, or the title of a note.</summary>
public sealed record ChatStep(StepKind Kind, DateTimeOffset? At, string Name, string Text, StepPlace Place)
{
    /// The title of a note that is a command the person typed. It is no prompt, as it isn't sent as it stands.
    public static string Typed => Phrase.Of("Command", "a step");
    public bool IsTyped => Kind == StepKind.Note && Name == Typed;
    /// The name for a file, which stays English. Another one than Name only for a note that OmniGraft named.
    public string EnglishName { get => field ?? Name; init; }
    /// The same for the text, whose first line can be of OmniGraft.
    public string EnglishText => MovedTo is { } to && Text.IndexOf('\n') is >= 0 and var end ? Phrase.InEnglish(() => Moved(to)) + Text[end..] : Text;
    /// It is copied and searched with the rest of the step, so it has no hidden marks.
    internal static string Moved(string to) => Phrase.Bare(Phrase.Of($"Moved to {to}"));
    internal ChatStep Named(Func<string> name) => Phrase.Book is null ? this with { Name = name() } : this with { Name = name(), EnglishName = Phrase.InEnglish(name) };
    /// Joins a command and its result.
    public string Call { get; init; } = "";
    public bool Failed { get; init; }
    /// ChatFiles.Step gives the rest.
    public bool IsCut { get; init; }
    /// Only of what the person sent: names the line it was sent after. Two with the same are versions of one prompt.
    public string After { get; init; } = "";

    /// A picture the person sent with the next prompt, which can be in a line of its own.
    public bool IsSent { get; init; }

    /// How many of the last prompts, with all that followed them, the person took back here.
    public int TakesBack { get; init; }

    /// For a result: it isn't the last word on what was asked, or it was done later than At says.
    internal bool GoesOn { get; init; }
    internal DateTimeOffset? DoneAt { get; init; }
    /// It is known as done, a change without its result and a result without its text.
    internal bool IsDone { get; init; }
    /// For a change: the file has this name since, or it is gone.
    internal string? MovedTo { get; init; }
    internal bool Deletes { get; init; }

    /// The name of the note where the app shortened the chat to make room.
    internal static string Shortened => Phrase.Of("Shortened here");
    internal static string TooLarge => Phrase.Of("A part that is too large to show");
    internal bool IsShortening => Kind == StepKind.Note && Name == Shortened;
}

/// <summary>A conversation to read. StartsMidway means that an earlier part is in a file that is gone.</summary>
public sealed record ChatText(IReadOnlyList<ChatStep> Steps, bool StartsMidway)
{
    /// The files it wrote or changed and didn't delete again, the last one first.
    public IReadOnlyList<MadeFile> Made { get; init; } = [];
    /// A line was too large to read, so what it says is missing.
    public bool HasGaps { get; init; }
    /// Null when its record names no sizes.
    public ChatMemory? Memory { get; init; }
    /// The names of its lines, by which the same ones are found in other conversations. Only for Claude.
    public IReadOnlySet<string> LineIds { get; init; } = new HashSet<string>();
}

/// <summary>A place where the words were found, with a little of the text around them.</summary>
public sealed record ChatHit(StepKind Kind, string Name, string Extract, StepPlace Place);

/// <summary>A chat the words were found in: the first few places, and how many more there are.</summary>
public sealed record ChatMatch(Chat Chat, IReadOnlyList<ChatHit> Hits, int More);

/// <summary>A file a chat is made of. A chat that continues another one takes the lines of that file before Until, counted by Ordinals, or before End, a place in
/// the file. Skip names lines that the next part has too.</summary>
internal sealed record ChatPart(string File, long Until = long.MaxValue, bool StartsMidway = false, long End = long.MaxValue, IReadOnlySet<string>? Skip = null);

/// <summary>What differs between the apps. Steps gives the whole text, for reading and for the search, so that whatever is
/// found can be shown too.</summary>
internal abstract partial class ChatReader
{
    protected static string OnlyWithItsChat => Phrase.Of("A helper agent did this work, so it can’t be continued by itself. Continue the conversation that started it.");

    public static ChatReader For(Account home) => home.IsExport ? new ExportedChats() : GrokBot.Is(home) ? new GrokBotChats() : For(home.Provider);

    public static ChatReader For(Provider provider) => provider switch
    {
        Provider.Claude => new ClaudeChats(),
        Provider.ChatGpt => new CodexChats(),
        Provider.Antigravity => new AntigravityChats(),
        Provider.Kimi => new KimiChats(),
        Provider.Grok => new GrokChats(),
        _ => throw new ArgumentOutOfRangeException(nameof(provider)),
    };

    /// Stops what is looked up in a file before its steps are read.
    public CancellationToken Cancel { get; set; }

    /// A file that can't be read is counted and never stops the rest. A missing folder means no chats.
    public abstract ChatList List(Account account, CancellationToken cancel);

    /// The helpers of a chat, or of another helper, oldest first. Calls are those its steps have.
    public virtual IReadOnlyList<Chat> Helpers(Chat chat, IReadOnlyCollection<string> calls, CancellationToken cancel) => [];

    /// The files with the token counts of a helper.
    public virtual IEnumerable<string> CountsOf(Chat helper) => Parts(helper).Select(p => p.File);
    /// Whether the helper used this itself.
    public virtual bool IsOwn(Chat helper, TokenUse use) => true;

    /// Whether parts in files of their own are looked for. A search over all chats finds those as chats of their own.
    public bool Joins { get; set; } = true;

    /// The names of the lines read so far.
    public virtual IReadOnlySet<string> LineIds => new HashSet<string>();

    /// Other chats that hold some of these lines, because one was split off from another. The newest first.
    public virtual IReadOnlyList<Chat> Sharing(Chat chat, IReadOnlySet<string> lines, CancellationToken cancel) => [];

    /// The files the chat is made of, oldest first.
    public virtual IReadOnlyList<ChatPart> Parts(Chat chat) => [new(chat.File)];

    /// Reads one line after the other of a part, and may remember what it saw. Lines it doesn't know give nothing. The first
    /// line asked for can be any, for a single step, so it must give the same steps in the same order then.
    public abstract Func<JsonElement, IEnumerable<ChatStep>> Steps(ChatPart part);

    /// Whether a line can hold a step, judged by its bytes, before it is parsed.
    public virtual bool MayHoldSteps(ReadOnlySpan<byte> line) => true;

    /// The same for the size of a reply.
    public virtual bool MayHoldSize(ReadOnlySpan<byte> line) => false;
    public virtual ReplySize? SizeOf(JsonElement line, ChatPart part) => null;

    /// The picture of a step of this kind.
    public virtual byte[]? Picture(JsonElement line, int part) => null;
    /// The same where the record can name a file beside it.
    public virtual byte[]? Picture(JsonElement line, int part, string file) => Picture(line, part);
}

/// <summary>Reads conversations. Nothing here writes, and a file stays free for the app that owns it.</summary>
public static class ChatFiles
{
    /// Text beyond this is left out of a step, and shown when somebody asks for it.
    internal const int LongestText = 4000;

    public static ChatList List(Account account, CancellationToken cancel)
    {
        Wsl.Require(TokenRecords.Home(account));
        return ChatReader.For(account).List(account, cancel);
    }

    public static IReadOnlyList<Chat> Helpers(Chat chat, IReadOnlyCollection<string> calls, CancellationToken cancel)
    {
        Wsl.Require(chat.File);
        return ChatReader.For(chat.Home).Helpers(chat, calls, cancel);
    }

    /// Counts the tokens of helpers on several threads, and hands over each as soon as it is done: null when they aren't recorded. Nothing is saved.
    public static void CountHelpers(IReadOnlyList<Chat> helpers, Action<Chat, HelperUse?> counted, CancellationToken cancel) => Crew.ForEachFile(helpers, h => h.File, helper =>
    {
        HelperUse? use = null;
        try
        {
            // A reply is saved several times, also in a file the helper went on in, and the fullest count is the right one.
            var reader = ChatReader.For(helper.Home);
            var replies = reader.CountsOf(helper).SelectMany(file =>
            {
                using var stream = Open(file, out _);
                return TokenRecords.Read(helper.Home.Provider, file, stream, 0, "", cancel).Uses;
            }).Where(u => reader.IsOwn(helper, u.Use)).GroupBy(u => u.Id).Select(g => g.MaxBy(u => u.Use.Total).Use).ToList();
            if (replies.Count > 0) use = new(replies.GroupBy(r => r.Model).MaxBy(g => g.Sum(r => r.Total))!.Key, replies.Sum(r => r.Total)) { IsLow = replies.Any(r => r.IsLow) };
        }
        // One that is damaged or gone never ends the count.
        catch (Exception e) when (e is not OperationCanceledException) { }
        counted(helper, use);
    }, cancel);

    public static ChatText Read(Chat chat, IProgress<double> progress, CancellationToken cancel)
    {
        var steps = new List<ChatStep>();
        var (midway, fill, reader) = (false, new ChatFill(), ChatReader.For(chat.Home));
        var made = new MadeFiles.Collector(chat);
        EachStep(chat, null, step => { steps.Add(Cut(step)); fill.Add(step); made.Add(step); return true; }, progress, cancel, () => midway = true, reader, size: fill.Add);
        return new(steps, midway) { Memory = fill.Result, LineIds = reader.LineIds, Made = made.Result, HasGaps = ChatStep.TooLarge is var tooLarge && steps.Any(s => s.Name == tooLarge) };
    }

    public static IReadOnlyList<Chat> Sharing(Chat chat, IReadOnlySet<string> lines, CancellationToken cancel)
    {
        Wsl.Require(chat.File);
        return ChatReader.For(chat.Home).Sharing(chat, lines, cancel);
    }

    /// The whole text of a step, or null when it isn't there any more.
    public static string? Step(Chat chat, StepPlace place)
    {
        var steps = ChatReader.For(chat.Home).Steps(new(place.File));
        return At(place, line => steps(line).Select((s, i) => (s, i)).FirstOrDefault(s => s.i == place.Part).s?.Text);
    }

    public static byte[]? Picture(Chat chat, StepPlace place) => At(place, line => ChatReader.For(chat.Home).Picture(line, place.Part, place.File));

    /// Hands over the steps of a chat in order, each with its whole text and the bytes of its picture, until one is refused.
    public static void EachWhole(Chat chat, Func<ChatStep, byte[]?, bool> use, IProgress<double> progress, CancellationToken cancel)
    {
        byte[]? picture = null;
        EachStep(chat, null, step => { var its = picture; picture = null; return use(step, its); }, progress, cancel, pictureOf: bytes => picture = bytes);
    }

    /// Hands over the steps of a chat with their whole text, until one is refused. MayMatch spares parsing the lines it turns down.
    /// Tests bring a reader of their own.
    internal static void EachStep(Chat chat, Func<ReadOnlyMemory<byte>, bool>? mayMatch, Func<ChatStep, bool> use, IProgress<double>? progress, CancellationToken cancel, Action? startsMidway = null, ChatReader? reader = null, Action<byte[]?>? pictureOf = null, Action<ReplySize>? size = null)
    {
        Wsl.Require(chat.File);
        reader ??= ChatReader.For(chat.Home);
        reader.Cancel = cancel;
        var parts = reader.Parts(chat);
        for (var i = 0; i < parts.Count; i++)
        {
            var part = parts[i];
            if (part.StartsMidway) startsMidway?.Invoke();
            var stepsOf = reader.Steps(part);
            using var stream = Open(part.File, out var raw);
            var (goesOn, told) = (true, 0L);
            TokenRecords.EachLine(stream, (line, offset) =>
            {
                if (offset >= part.End) return false;
                if (raw.Length > 0 && raw.Position - told > 1 << 22) { told = raw.Position; progress?.Report((i + (double)told / raw.Length) / parts.Count); }
                if (line.IsEmpty) return goesOn = use(new ChatStep(StepKind.Note, null, "", "", new(part.File, offset, 0)).Named(() => ChatStep.TooLarge));
                var mayHoldSize = size is not null && reader.MayHoldSize(line.Span);
                if (!mayHoldSize && !reader.MayHoldSteps(line.Span) || mayMatch?.Invoke(line) == false || TokenRecords.Parse(line) is not { } parsed) return true;
                using (parsed)
                {
                    if (IsAfter(parsed.RootElement, part)) return false;
                    if (mayHoldSize && reader.SizeOf(parsed.RootElement, part) is { } its) size!(its);
                    var number = 0;
                    foreach (var step in stepsOf(parsed.RootElement))
                    {
                        if (step.Kind == StepKind.Picture) pictureOf?.Invoke(reader.Picture(parsed.RootElement, number, part.File));
                        if (!use(step with { Place = new(part.File, offset, number++) })) return goesOn = false;
                    }
                }
                return true;
            }, cancel);
            if (!goesOn) return;
        }
    }

    internal static bool IsAfter(JsonElement line, ChatPart part) => part.Until < long.MaxValue && line.Field("ordinal").Number() >= part.Until;

    internal static ChatStep Cut(ChatStep step)
    {
        if (step.Text.Length <= LongestText) return step;
        // Not between the halves of one character.
        var end = char.IsHighSurrogate(step.Text[LongestText - 1]) ? LongestText - 1 : LongestText;
        return step with { Text = step.Text[..end], IsCut = true };
    }

    private static T? At<T>(StepPlace place, Func<JsonElement, T?> use) where T : class
    {
        using var stream = Open(place.File, out _);
        if (stream.CanSeek) stream.Seek(place.Offset, SeekOrigin.Begin);
        T? found = null;
        var from = stream.CanSeek ? place.Offset : 0;
        TokenRecords.EachLine(stream, (line, offset) =>
        {
            if (from + offset < place.Offset) return true;
            if (from + offset == place.Offset && !line.IsEmpty && TokenRecords.Parse(line) is { } parsed) using (parsed) found = use(parsed.RootElement);
            return false;
        }, default);
        return found;
    }

    /// A packed file is unpacked while it is read.
    internal static Stream Open(string file, out FileStream raw)
    {
        Wsl.Require(file);
        raw = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
        // Grok Bot replaces a file as a whole and ends no line, so the last one there is finished.
        return file.EndsWith(".zst", StringComparison.OrdinalIgnoreCase) ? new ZstdSharp.DecompressionStream(raw, leaveOpen: false) : GrokBot.IsPiece(file) ? new Ended(raw, closes: true) : raw;
    }
}
