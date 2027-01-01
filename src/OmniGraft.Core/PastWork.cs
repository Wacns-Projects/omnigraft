using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>A word that comes up in several conversations of a project.</summary>
public sealed record PastTopic(string Word, int Chats);

/// <summary>A folder that was worked in, or "" for conversations without one.</summary>
public sealed record PastProject(string Folder, int Chats, DateTimeOffset Last, IReadOnlyList<PastTopic> Topics);

/// <summary>What past conversations were about. Unread is how many couldn't be read to the end.</summary>
public sealed record PastMap(IReadOnlyList<PastProject> Projects, int Unread);

/// <summary>Finds what each project was about, from the titles and the first things the person wrote. It counts words on this PC, asks no model and saves nothing.</summary>
public static partial class PastWork
{
    private const int MostTopics = 10, Prompts = 6, LongestPrompt = 600;

    [GeneratedRegex(@"(?<![\p{L}\p{N}_/\\.@:\-])\p{L}[\p{L}\-]{2,28}\p{L}(?![\p{L}\p{N}_/\\@:\-]|\.\p{L})")] private static partial Regex Word();

    // Words that say how something is asked for, and not what about.
    private static readonly HashSet<string> Common = new("""
        able about above across actually after again against ahead all almost alone along already also although always among and another any anyone anything apply approach are around ask asked attached available away
        back based because become been before began begin behind being below best better between both bring but call called came can cannot case cause change changed changes check clean clear close code come comes command common complete
        continue correct could create created current currently data day days did different does doing done down during each earlier easy edit either else end enough ensure even ever every everything exactly example existing explain
        fail failed fails far fast few file files final find fine first fix fixed folder follow following for form found from full further general get gets getting give given goes going good got great had happen happened happens hard has have having
        help here high how however idea image images implement important improve include including info information inside instead into issue issues its itself just keep kind know known large last later latest least leave left less let like line lines list little long look looking looks lot
        made main make makes making many may maybe mean means method might mind mode more most move much must name names near need needed needs never new next nice none not note nothing now number okay old once one only onto open option options order other others our out over own
        part past path perhaps place please point possible previous probably problem problems proceed project proper properly provide put question quick quickly rather read ready real really reason recent related remove replace request response rest result results return review right run running runs
        said same save saw say says second section see seem seems seen send separate session set several shall she short should show shows side similar simple simply since single small some someone something soon sort start started state step steps still stop such suggest summary support sure
        take takes task tasks tell than thank thanks that the their them then there these they thing things think this those though three through time times today together told too took tool tools top toward tried try trying turn two type under understand unless until update updated upon use used useful user uses using usually
        value various version very view wait want wants was way ways well went were what when where whether which while who whole why will with within without word words work worked working works would write writing written wrong yes yet you your yours
        actual add added adding allow cant didnt doesnt dont isnt ive thats theres whats wont youre
        """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);

    public static PastMap Map(IReadOnlyList<Chat> chats, IProgress<double> progress, CancellationToken cancel) => Map(chats, Begins, progress, cancel);

    /// <param name="begins">The first things the person wrote in a conversation.</param>
    public static PastMap Map(IReadOnlyList<Chat> chats, Func<Chat, CancellationToken, IEnumerable<string>> begins, IProgress<double> progress, CancellationToken cancel)
    {
        // A copied conversation was had once.
        var all = chats.Where(c => c.CopyOf is null && c.Deleted is null).DistinctBy(c => (c.Home.Provider, c.Id.ToUpperInvariant())).ToList();
        var (words, unread, done) = (new ConcurrentDictionary<Chat, HashSet<string>>(ReferenceEqualityComparer.Instance), 0, 0);
        Crew.ForEachFile(all, c => c.File, chat =>
        {
            var its = new HashSet<string>(WordsIn(chat.Title), StringComparer.OrdinalIgnoreCase);
            try { foreach (var text in begins(chat, cancel)) its.UnionWith(WordsIn(text)); }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { }
            catch (Exception e) when (e is not OperationCanceledException) { Interlocked.Increment(ref unread); }
            words[chat] = its;
            progress.Report((double)Interlocked.Increment(ref done) / all.Count);
        }, cancel);

        var projects = all.GroupBy(c => c.Project, StringComparer.OrdinalIgnoreCase).Select(g => (Folder: g.First().Project, Chats: g.ToList(),
            Words: g.SelectMany(c => words[c]).GroupBy(w => w, StringComparer.OrdinalIgnoreCase).ToDictionary(w => w.Key, w => (Text: w.GroupBy(t => t).MaxBy(t => t.Count())!.Key, Chats: w.Count()), StringComparer.OrdinalIgnoreCase))).ToList();
        var spread = projects.SelectMany(p => p.Words.Keys).GroupBy(w => w, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        return new([.. projects.OrderByDescending(p => p.Chats.Count).ThenByDescending(p => p.Chats.Max(c => c.Last)).Select(p =>
        {
            var own = WordsIn(NameOf(p.Folder)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            // What only one of several conversations has is no topic yet, and what every project or most of many have says nothing about this one.
            var topics = p.Words.Where(w => !own.Contains(w.Key) && (p.Chats.Count < 3 || w.Value.Chats > 1) && IsOwn(spread[w.Key]) && !(w.Key[^1] is 's' or 'S' && p.Words.ContainsKey(w.Key[..^1]) && IsOwn(spread[w.Key[..^1]])))
                .OrderByDescending(w => w.Value.Chats * Math.Log((projects.Count + 1.0) / spread[w.Key])).ThenBy(w => w.Key, StringComparer.OrdinalIgnoreCase).Take(MostTopics);
            return new PastProject(p.Folder, p.Chats.Count, p.Chats.Max(c => c.Last), [.. topics.Select(w => new PastTopic(w.Value.Text, w.Value.Chats))]);
        })], unread);

        bool IsOwn(int having) => projects.Count < 3 || (projects.Count < 6 ? having < projects.Count : having * 2 <= projects.Count);
    }

    public static string NameOf(string folder) => folder.Replace('/', '\\').TrimEnd('\\') is var plain ? plain[(plain.LastIndexOf('\\') + 1)..] : "";

    /// Without the word it was cut in, as a part of a secret isn't known as one.
    private static string Beginning(string text)
    {
        if (text.Length <= LongestPrompt) return text;
        var end = LongestPrompt;
        while (end > 0 && !char.IsWhiteSpace(text[end])) end--;
        return text[..end];
    }

    /// A secret is no topic, nor is a part of one.
    private static IEnumerable<string> WordsIn(string text)
    {
        foreach (Match match in Word().Matches(SecretRules.Masked(Beginning(text))))
            if (!Common.Contains(match.Value) && !Common.Contains(match.Value.Replace("-", ""))) yield return match.Value;
    }

    private static List<string> Begins(Chat chat, CancellationToken cancel)
    {
        var texts = new List<string>();
        ChatFiles.EachStep(chat, null, step =>
        {
            if (step.Kind == StepKind.Prompt) texts.Add(step.Text);
            return texts.Count < Prompts;
        }, null, cancel);
        return texts;
    }
}
