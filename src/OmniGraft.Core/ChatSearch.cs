using System.Buffers;
using System.Buffers.Text;
using System.Globalization;
using System.Text;

namespace OmniGraft.Core;

/// <summary>Looks for words in the text of conversations. It reads the files each time and keeps nothing.</summary>
public static class ChatSearch
{
    /// More places than this are only counted.
    private const int MostHits = 3;

    /// Hands over each chat that has the words as soon as it is read, on several threads. Returns how many chats couldn't be read
    /// to the end. What was found in those counts all the same.
    public static int Find(IReadOnlyList<Chat> chats, string words, Action<ChatMatch> found, IProgress<double> progress, CancellationToken cancel) =>
        Find(chats, words, found, progress, cancel, null);

    /// The same in the helper agents of the chats, with the chat each worked for. Only for Claude, whose helpers are beside their chat. Returns how
    /// many helpers couldn't be read to the end.
    public static int FindInHelpers(IReadOnlyList<Chat> chats, string words, Action<Chat, ChatMatch> found, IProgress<double> progress, CancellationToken cancel)
    {
        var (helpers, unlisted) = (new System.Collections.Concurrent.ConcurrentDictionary<string, (Chat Helper, Chat Of)>(), 0);
        Crew.ForEachFile(chats.Where(HasHelpers), c => c.File, chat =>
        {
            try { foreach (var helper in ChatFiles.Helpers(chat, [], cancel)) helpers.TryAdd(helper.Key, (helper, chat)); }
            catch (Exception e) when (e is not OperationCanceledException) { Interlocked.Increment(ref unlisted); }
        }, cancel);
        return unlisted + Find(helpers.Values.Select(h => h.Helper).ToList(), words, match => found(helpers[match.Chat.Key].Of, match), progress, cancel);
    }

    /// Whether its helpers can be searched.
    public static bool HasHelpers(Chat chat) => chat.Home is { Provider: Provider.Claude, IsExport: false };

    /// Every place in one chat, in order.
    public static IReadOnlyList<StepPlace> FindIn(Chat chat, string words, CancellationToken cancel) => FindIn(chat, words, cancel, null);

    /// What has to be in the text: each word, and what is in quotes as one. A quote that begins a word and isn't closed yet reaches to the end, and
    /// one with nothing after it is only the start of something.
    public static IReadOnlyList<string> Words(string typed)
    {
        var words = new List<string>();
        for (var i = 0; i < typed.Length;)
        {
            if (char.IsWhiteSpace(typed[i])) { i++; continue; }
            if (typed[i] == '"')
            {
                var close = typed.IndexOf('"', i + 1);
                var end = close < 0 ? typed.Length : close;
                if (typed[(i + 1)..end].Trim() is { Length: > 0 } phrase)
                {
                    words.Add(phrase);
                    i = close < 0 ? end : close + 1;
                    continue;
                }
            }
            var from = i;
            if (typed[i..].Trim() == "\"") break;
            while (i < typed.Length && !char.IsWhiteSpace(typed[i])) i++;
            words.Add(typed[from..i]);
        }
        return words.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    internal static int Find(IReadOnlyList<Chat> chats, string words, Action<ChatMatch> found, IProgress<double> progress, CancellationToken cancel, ChatReader? reader)
    {
        var wanted = Words(words);
        if (wanted.Count == 0) return 0;
        var look = new QuickLook(wanted);
        // The word that tells most is the one to show.
        var shown = wanted.MaxBy(w => w.Length)!;
        var unread = 0;
        var (gate, all, done, told) = (new object(), chats.Sum(Weight), 0.0, 0.0);

        Crew.ForEachFile(chats.OrderByDescending(c => c.Last), c => c.File, chat =>
        {
            // One for each chat, because it remembers what it read.
            var its = reader ?? ChatReader.For(chat.Home);
            its.Joins = false;
            var (hits, more, part) = (new List<ChatHit>(), 0, 0.0);
            try
            {
                EachMatch(chat, wanted, look, step =>
                {
                    if (hits.Count < MostHits) hits.Add(new(step.Kind, step.Name, Extract(Holds(step.Text, shown) || !Holds(PathOf(step), shown) ? step.Text : step.Name, shown), step.Place));
                    else more++;
                }, new Told(Tell), cancel, its);
            }
            // What was found before that still counts. The app may be deleting or packing the file, and a record can be damaged. One chat never ends the search.
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { }
            catch (Exception e) when (e is not OperationCanceledException) { Interlocked.Increment(ref unread); }
            cancel.ThrowIfCancellationRequested();
            if (hits.Count > 0) found(new(chat, hits, more));
            Tell(1);

            void Tell(double now)
            {
                lock (gate)
                {
                    done += (now - part) * Weight(chat);
                    part = now;
                    // Not for each of thousands of small chats.
                    if (Math.Min(1, done / all) is var sum && sum - told >= 0.005) progress.Report(told = sum);
                }
            }
        }, cancel);
        progress.Report(1);
        return unread;

        static double Weight(Chat chat) => Math.Max(1, chat.Size);
    }

    internal static IReadOnlyList<StepPlace> FindIn(Chat chat, string words, CancellationToken cancel, ChatReader? reader)
    {
        var places = new List<StepPlace>();
        if (Words(words) is { Count: > 0 } wanted) EachMatch(chat, wanted, new(wanted), step => places.Add(step.Place), null, cancel, reader);
        return places;
    }

    /// The steps that have every word, in any case.
    private static void EachMatch(Chat chat, IReadOnlyList<string> wanted, QuickLook look, Action<ChatStep> use, IProgress<double>? progress, CancellationToken cancel, ChatReader? reader) =>
        ChatFiles.EachStep(chat, line =>
        {
            // After one very long line, many others are read at a time.
            cancel.ThrowIfCancellationRequested();
            return look.MayHold(line.Span);
        }, step =>
        {
            foreach (var word in wanted)
                if (!Holds(step.Text, word) && !Holds(PathOf(step), word)) return true;
            use(step);
            return true;
        }, progress, cancel, reader: reader);

    private static bool Holds(string text, string word) => text.Contains(word, StringComparison.OrdinalIgnoreCase);

    /// The file a step changed, which is only in its name. The names of tools would be found in nearly every chat.
    private static string PathOf(ChatStep step) => step.Kind == StepKind.Change ? step.Name : "";

    private sealed class Told(Action<double> tell) : IProgress<double>
    {
        public void Report(double value) => tell(value);
    }

    /// A little of the text around the word, on one line.
    internal static string Extract(string text, string word)
    {
        const int before = 40, after = 80, longest = 100;
        var at = Math.Max(0, text.IndexOf(word, StringComparison.OrdinalIgnoreCase));
        var wordEnd = at + Math.Min(word.Length, longest);

        // What belongs together, such as a letter and its accent, is only known from a place before it.
        var start = Math.Max(0, at - before);
        if (start > 0)
        {
            var i = Math.Max(0, start - LongestCharacter);
            if (char.IsLowSurrogate(text[i]) && i > 0) i--;
            while (i < start) i += CharacterAt(text, i);
            start = Math.Min(i, at);
        }
        var end = start;
        while (end < text.Length && CharacterAt(text, end) is var length && (end < wordEnd || end + length <= wordEnd + after)) end += length;

        var line = new StringBuilder(end - start + 2);
        foreach (var c in text.AsSpan(start, end - start))
            if (!char.IsWhiteSpace(c) && !char.IsControl(c)) line.Append(c);
            else if (line.Length > 0 && line[^1] != ' ') line.Append(' ');
        return $"{(start > 0 ? "…" : "")}{line.ToString().TrimEnd()}{(end < text.Length ? "…" : "")}";
    }

    // Any number of accents can follow a letter. Nobody writes this many.
    private const int LongestCharacter = 64;

    private static int CharacterAt(string text, int at) =>
        StringInfo.GetNextTextElementLength(text.AsSpan(at, Math.Min(LongestCharacter, text.Length - at)));
}

/// <summary>Tells from the bytes of a line that the words can't be in it, which is much faster than parsing it. It may be wrong the
/// other way round. This relies on a step's text being taken from its own line, also out of JSON that is saved as text in it.</summary>
internal sealed class QuickLook
{
    private const int Block = 8192;
    // Enough to tell lines apart, and it has to fit into a block.
    private const int LongestRun = 64;

    private readonly bool beyondAscii;
    private readonly (SearchValues<string> Run, int Length)[] runs;

    public QuickLook(IReadOnlyList<string> words)
    {
        beyondAscii = words.Any(w => w.Any(c => c > 127));
        // JSON never needs to escape plain letters and digits, and no other letter is the same as one of them in another case.
        runs = words.Select(LongestPlain).Where(r => r.Length > 0).OrderByDescending(r => r.Length)
            .Select(r => (SearchValues.Create([r], StringComparison.OrdinalIgnoreCase), r.Length)).ToArray();
    }

    public bool MayHold(ReadOnlySpan<byte> line)
    {
        // How such a letter is saved depends on its case and on who wrote it, so any of them will do.
        if (beyondAscii && !line.ContainsAnyInRange((byte)0x80, (byte)0xFF) && !HasEscaped(line, true)) return false;
        foreach (var (run, length) in runs)
            // It is allowed to escape plain letters all the same.
            if (!Has(line, run, length)) return HasEscaped(line, false);
        return true;
    }

    private static string LongestPlain(string word)
    {
        var (best, from) = ("", 0);
        for (var i = 0; i <= word.Length; i++)
        {
            if (i < word.Length && char.IsAsciiLetterOrDigit(word[i])) continue;
            if (i - from > best.Length) best = word[from..i];
            from = i + 1;
        }
        return best.Length > LongestRun ? best[..LongestRun] : best;
    }

    private static bool Has(ReadOnlySpan<byte> line, SearchValues<string> run, int length)
    {
        // The search that ignores case is there for characters only. Each byte becomes one, which is right for plain letters.
        var chars = ArrayPool<char>.Shared.Rent(Block);
        try
        {
            while (line.Length >= length)
            {
                var now = Math.Min(Block, line.Length);
                Encoding.Latin1.GetChars(line[..now], chars);
                if (chars.AsSpan(0, now).ContainsAny(run)) return true;
                if (now == line.Length) return false;
                // The word can lie across two blocks.
                line = line[(now - length + 1)..];
            }
            return false;
        }
        finally { ArrayPool<char>.Shared.Return(chars); }
    }

    /// Whether a letter that matters is saved as its number, such as \u00e9. The colours of a terminal are too, and don't matter.
    /// A backslash does, because it can begin another escape in JSON that is saved as text.
    private static bool HasEscaped(ReadOnlySpan<byte> line, bool beyondAscii)
    {
        while (line.IndexOf("\\u"u8) is >= 0 and var at)
        {
            line = line[(at + 2)..];
            // Without four digits it is a folder such as \users, or some of the digits are escaped and come next.
            if (line.Length >= 4 && Utf8Parser.TryParse(line[..4], out ushort code, out var read, 'x') && read == 4
                && (code > 127 ? beyondAscii : char.IsAsciiLetterOrDigit((char)code) || code == '\\')) return true;
        }
        return false;
    }
}
