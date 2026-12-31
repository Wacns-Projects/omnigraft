using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>What the Grok Bot app keeps on this PC: its weekly limit as it last looked, and the newest part of each conversation. Nobody is asked, and nothing is written there.
/// The app keeps each piece of its state in a file of its own, whose name is the key of the piece in Base32. Keys and shapes are from what other public tools describe, not from its maker, so all of them may be missing or change.
/// Only the pieces named here are opened. Secrets, drafts and cookies are in others.</summary>
public static class GrokBot
{
    private const string Store = "sand-client-persistence", Letters = "abcdefghijklmnopqrstuvwxyz234567";
    private const string Active = "sand.client.slice.client-meta.account-slot", OfAccount = "sand.client.slice.account.", Week = ".weekly-usage.cache", Bots = ".roster.last-roster", Talk = ".transcript.replicas.";
    // About 200 entries of a conversation. One that is far larger is damaged.
    private const int Largest = 64 << 20;

    /// The entry in the list that shows it. No other one of Grok is only read.
    public static bool Is(Account account) => account is { Provider: Provider.Grok, LimitsOnly: true };
    public static string UsualFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Grok Bot");
    internal static bool IsFolder(string folder) => Directory.Exists(Path.Combine(folder, Store));

    /// The app names nobody there, only an ID.
    internal static SignIn SignInOf(string folder) => WhoIs(new Pieces(folder)) is { } who ? new(true, null) { Allowance = who } : new(false, null);

    private static string? WhoIs(Pieces pieces) => pieces.Read(pieces.Of(Active)).Text() is { Length: <= 512 } who ? who : null;

    internal static UsageReport Limits(string folder, DateTimeOffset now)
    {
        JsonElement? kept;
        try
        {
            var pieces = new Pieces(folder);
            kept = WhoIs(pieces) is { } who ? pieces.Read(pieces.Of(who, Week)) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { throw new GraftException(Phrase.Of("What Grok Bot keeps on this PC couldn't be read. Try again in a moment.")); }
        var reading = kept.Field("reading");
        var usage = reading.Field("usage");
        if (kept.Field("kind").Text() != "present" || Time(reading.Field("readAtMs")) is not { } at || at > now.AddMinutes(1))
            throw new NotNotedException(Phrase.Of("Grok Bot hasn't written its weekly limit down yet. Open its page about usage and billing once, then look again."));
        if (kept.Field("selectedTeamId") is not null || usage.Field("readForTeamId") is not null || usage.Field("isTeamSeat") is { ValueKind: JsonValueKind.True })
            throw new NotNotedException(Phrase.Of("Grok Bot is set to a team, and what it writes down then may not be your own limit. So nothing is shown."));
        if (usage.Field("hasNonZeroIncludedLimit") is { ValueKind: JsonValueKind.False }) throw new NotNotedException(Phrase.Of("This sign-in of Grok Bot has no weekly limit that is included in a plan."));
        if (usage.Field("percentUsed").Number() is not (>= 0 and var used)) throw new NotNotedException(Phrase.Of("What Grok Bot last wrote down doesn't say how much of its limit is used, so nothing is shown."));
        var (resets, week) = (Time(usage.Field("nextResetMs")), TimeSpan.FromDays(7));
        if ((resets ?? at + week) <= now) throw new NotNotedException(Phrase.Of("The limit has reset since Grok Bot last looked. Open Grok Bot, then look again."));
        return new([new("Weekly", Math.Clamp(100 - used, 0, 100), resets, week)], usage.Field("grokPlanLabel").Text()?.Trim() is { Length: > 0 and <= 40 } plan && !plan.Any(char.IsControl) ? PlanName(plan) : null) { AsOf = at };
    }

    /// Without the word that is put behind the name of each plan.
    private static string PlanName(string plan) => plan.EndsWith(" Plan", StringComparison.OrdinalIgnoreCase) ? plan[..^5].TrimEnd() : plan;

    /// Each conversation there is of whoever is signed in now: the ID of the bot, its file, and the bot's own entry in the app's list.
    internal static IReadOnlyList<(string Id, FileInfo File, JsonElement? About)> Talks(string folder)
    {
        var pieces = new Pieces(folder);
        if (WhoIs(pieces) is not { } who) return [];
        var bots = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        try { foreach (var bot in pieces.Read(pieces.Of(who, Bots)).Field("rows").Items()) if (bot.Field("id").Text() is { } id) bots.TryAdd(id, bot); }
        // The conversations count, with or without their names.
        catch (InvalidDataException) { }
        return [.. pieces.Talks(who, bots.Keys).Select(t => (t.Id, new FileInfo(t.File), bots.TryGetValue(t.Id, out var bot) ? bot : (JsonElement?)null))];
    }

    internal static DateTimeOffset? Time(JsonElement? milliseconds) => milliseconds.Number() is > 0 and < 253402300800000 and var since ? DateTimeOffset.FromUnixTimeMilliseconds((long)since) : null;

    /// The value in a file, or null when there is no such file.
    internal static JsonElement? Read(string? file)
    {
        for (var isAgain = false; file is not null; isAgain = true)
        {
            try
            {
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (stream.Length > Largest) throw new InvalidDataException();
                // Its key is in the first line.
                if (IsLong(file)) while (stream.ReadByte() is not ('\n' or -1)) { }
                return JsonSerializer.Deserialize<JsonElement>(stream).Field("value");
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }
            // It may just be written.
            catch (JsonException) when (!isAgain) { Thread.Sleep(50); }
            catch (JsonException) { throw new InvalidDataException(); }
        }
        return null;
    }

    internal static bool IsPiece(string file) => IsLong(file) || file.EndsWith(".blob", StringComparison.OrdinalIgnoreCase);
    private static bool IsLong(string file) => file.EndsWith(".kblob", StringComparison.OrdinalIgnoreCase);

    internal static string NameOf(string key)
    {
        var bytes = Encoding.UTF8.GetBytes(key);
        // A longer name is refused by some file systems.
        return Base32(bytes) + ".blob" is { Length: <= 240 } name ? name : Base32(SHA256.HashData(bytes)) + ".kblob";
    }

    private static string Base32(ReadOnlySpan<byte> bytes)
    {
        var (text, held, bits) = (new StringBuilder(), 0, 0);
        foreach (var one in bytes)
        {
            (held, bits) = (held << 8 | one, bits + 8);
            for (; bits >= 5; bits -= 5) text.Append(Letters[held >> bits - 5 & 31]);
            held &= (1 << bits) - 1;
        }
        return bits > 0 ? text.Append(Letters[held << 5 - bits & 31]).ToString() : text.ToString();
    }

    private static string? KeyOf(string name)
    {
        var (bytes, held, bits) = (new List<byte>(), 0, 0);
        foreach (var letter in name)
        {
            if (Letters.IndexOf(char.ToLowerInvariant(letter)) is not (>= 0 and var value)) return null;
            (held, bits) = (held << 5 | value, bits + 5);
            if (bits < 8) continue;
            bits -= 8;
            bytes.Add((byte)(held >> bits));
            held &= (1 << bits) - 1;
        }
        return Encoding.UTF8.GetString([.. bytes]);
    }

    /// <summary>The files by their keys. Nothing is opened to find one.</summary>
    private sealed class Pieces
    {
        private readonly string folder;
        private readonly Dictionary<string, string> files = [];

        public Pieces(string app)
        {
            folder = Path.Combine(app, Store);
            if (!Directory.Exists(folder)) return;
            foreach (var file in Directory.EnumerateFiles(folder, "*.blob", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }))
                if (KeyOf(Path.GetFileNameWithoutExtension(file)) is { } key) files.TryAdd(key, file);
        }

        public JsonElement? Read(string? file) => GrokBot.Read(file);
        public string? Of(string key) => files.TryGetValue(key, out var file) ? file : Path.Combine(folder, NameOf(key)) is var its && File.Exists(its) ? its : null;
        public string? Of(string who, string piece) => files.FirstOrDefault(f => f.Key.EndsWith(piece, StringComparison.Ordinal) && IsOf(who, f.Key, f.Key.Length - piece.Length)).Value ?? Of(Key(who, piece));

        /// A name that was too long doesn't say which bot it is of, so those are looked for by the bots that are known.
        public IEnumerable<(string Id, string File)> Talks(string who, IEnumerable<string> bots) =>
            files.Select(f => (f.Key, File: f.Value, At: f.Key.IndexOf(Talk, StringComparison.Ordinal))).Where(f => f.At > 0 && IsOf(who, f.Key, f.At)).Select(f => (Id: f.Key[(f.At + Talk.Length)..], f.File))
                .Concat(bots.Select(b => (Id: b, File: Of(Key(who, Talk + b)))).Where(b => b.File is not null).Select(b => (b.Id, b.File!))).DistinctBy(t => t.Id, StringComparer.OrdinalIgnoreCase);

        private static string Key(string who, string piece) => OfAccount + Uri.EscapeDataString(who) + piece;
        // Which signs are written in another way there differs between the descriptions.
        private static bool IsOf(string who, string key, int end) => end > OfAccount.Length && key.StartsWith(OfAccount, StringComparison.Ordinal) && Uri.UnescapeDataString(key[OfAccount.Length..end]) == who;
    }
}

/// <summary>The conversations with the bots of Grok Bot, one for each. The app keeps about the last 200 entries of each on this PC.</summary>
internal sealed class GrokBotChats : ChatReader
{
    private static string OnlyInTheApp => Phrase.Of("Only the newest part of this conversation is on this PC, and the rest is with xAI. Go on with it in Grok Bot.");

    public override ChatList List(Account account, CancellationToken cancel)
    {
        var (chats, unreadable) = (new List<Chat>(), 0);
        IReadOnlyList<(string, FileInfo, JsonElement?)> talks;
        // Without knowing who is signed in, none can be shown.
        try { talks = GrokBot.Talks(account.HomeDir!); }
        catch (InvalidDataException) { return new([], 1); }
        foreach (var (id, file, about) in talks)
        {
            cancel.ThrowIfCancellationRequested();
            try
            {
                var entries = GrokBot.Read(file.FullName).Field("entries").Items().ToList();
                if (entries.Count == 0) continue;
                var chat = new Chat(account, id, file.FullName, CodexChats.OneLine(about.Field("name").Text() ?? ""), "", entries.Select(TimeOf).Max() ?? GrokBot.Time(about.Field("updatedAt")) ?? file.LastWriteTimeUtc)
                    { Started = GrokBot.Time(about.Field("createdAt")) ?? about.Field("createdAt").Date(), Size = file.Length, OnlyRead = OnlyInTheApp };
                chats.Add(chat.Title.Length > 0 ? chat : chat with { Title = ChatSessions.FirstPrompt(chat, new GrokBotChats(), cancel) });
            }
            catch (FileNotFoundException) { }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { unreadable++; }
        }
        return new([.. chats.OrderByDescending(c => c.Last)], unreadable);
    }

    private static DateTimeOffset? TimeOf(JsonElement entry) => GrokBot.Time(entry.Field("timestampMs"));

    /// Only the conversations themselves are searched. The other files beside them hold the app's own secrets.
    public override IEnumerable<SecretRoot> Roots(Account home) => [];

    public override IReadOnlyList<ChatPart> Parts(Chat chat)
    {
        var kept = GrokBot.Read(chat.File);
        var first = kept.Field("entries").Items().FirstOrDefault();
        return [new(chat.File, StartsMidway: first.Field("seq").Number() > 1 || kept.Field("precedingTimestampMs").Number() > 0)];
    }

    public override bool MayHoldSteps(ReadOnlySpan<byte> line) => line.IndexOf("\"entries\""u8) >= 0;

    /// The whole conversation is in one line.
    public override Func<JsonElement, IEnumerable<ChatStep>> Steps(ChatPart part) => line =>
        line.Field("value").Field("entries").Items().Select(e => StepOf(e) is { Text.Length: > 0 } step ? step with { At = TimeOf(e) } : null).OfType<ChatStep>();

    private static ChatStep? StepOf(JsonElement entry)
    {
        switch (entry.Field("kind").Text())
        {
            case "message":
                var text = entry.Field("content").Text() ?? "";
                if (entry.Field("fromAgent") is not null) return ChatSessions.New(StepKind.Note, () => Phrase.Of("From another bot"), text);
                return ChatSessions.New(entry.Field("role").Text() == "user" ? StepKind.Prompt : StepKind.Reply, "", text);
            case "send-message": return Sent(entry.Field("message"), entry);
            case "user-attachment": return ChatSessions.New(StepKind.Note, () => Phrase.Of("Attached file"), entry.Field("file_name").Text() ?? "");
            case "event" when entry.Field("event") is var its && its.Field("type").Text() == "automation-changed": return ChatSessions.New(StepKind.Note, () => Phrase.Of("Routine changed"), its.Field("automationName").Text() ?? "");
            case "notice": return ChatSessions.New(StepKind.Note, () => Phrase.Of("Note from the app"), entry.Field("text").Text() ?? "");
            default: return null;
        }
    }

    private static ChatStep Sent(JsonElement? message, JsonElement entry)
    {
        switch (message.Field("type").Text())
        {
            // Whether one was given stays unsaid, and no value is looked for.
            case "secret-request": return ChatSessions.New(StepKind.Note, () => Phrase.Of("Asked for a secret"), message.Field("label").Text() ?? "");
            case "attachment": return ChatSessions.New(StepKind.Note, () => Phrase.Of("Attached file"), message.Field("file_name").Text() ?? "");
            default:
                var parts = new[] { "title", "subject", "target", "prompt", "content", "body" }.Select(n => message.Field(n).Text()).Append((message.Field("respondedValue") ?? entry.Field("respondedValue")).Text());
                return ChatSessions.New(StepKind.Reply, "", string.Join("\n", parts.OfType<string>()));
        }
    }
}
