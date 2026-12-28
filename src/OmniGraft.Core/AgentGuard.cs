using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>What to warn about. Words are the person's own, looked for in commands and file names. Cost is in dollars an hour, 0 for none.</summary>
public sealed record GuardRules(bool Secrets, IReadOnlyList<string> Words, bool Runaway, int Cost, PriceTable? Prices = null);

/// <summary>Something a session did that the person wants to know. Text names no more than the file, the word or the number.</summary>
public sealed record AgentWarning(Agent Agent, string Text);

/// <summary>Looks at what open sessions wrote since the last look. It can only tell afterwards, and stops nothing. It doesn't look at what
/// helper agents do. Used by one thread at a time.</summary>
public sealed partial class AgentGuard
{
    internal const int FailuresInARow = 5;
    internal const long FastGrowth = 500L << 20, NearlyFull = 2L << 30;
    private const long MostAtOnce = 64L << 20, Early = 1L << 20;
    private const int MostRemembered = 500;
    private static readonly TimeSpan CountsAgain = TimeSpan.FromMinutes(5), Hour = TimeSpan.FromHours(1);

    private sealed class Seen
    {
        public long Offset;
        /// When it was last among the open ones.
        public DateTimeOffset Open;
        public int Failures;
        /// The last turn that failed, for an app whose conversation doesn't say so.
        public DateTimeOffset? Failed;
        public DateTimeOffset Counted = DateTimeOffset.MinValue, CostTold = DateTimeOffset.MinValue;
        /// Windows gives two changes right after each other the same time, so the size is compared too.
        public (DateTime Time, long Size) CountedAt;
        public readonly Queue<(DateTimeOffset At, long Length)> Sizes = [];
        /// So that each is told once.
        public readonly HashSet<string> Told = new(StringComparer.OrdinalIgnoreCase);
        public Func<System.Text.Json.JsonElement, IEnumerable<ChatStep>>? Steps;
    }

    private readonly Dictionary<string, Seen> seen = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<DateTimeOffset> now;
    private readonly Func<string, long?> freeOn;
    private DateTimeOffset? began;
    private bool isFull;

    public AgentGuard() : this(() => DateTimeOffset.Now, FreeOn) { }
    internal AgentGuard(Func<DateTimeOffset> now, Func<string, long?> freeOn) => (this.now, this.freeOn) = (now, freeOn);

    public IReadOnlyList<AgentWarning> Look(IReadOnlyList<Agent> agents, GuardRules rules, CancellationToken cancel)
    {
        began ??= now();
        var warnings = new List<AgentWarning>();
        var open = agents.Where(a => a.Chat is not null && !a.Chat.File.EndsWith(".zst", StringComparison.OrdinalIgnoreCase)).ToList();
        // One that is closed can be opened again, and what was told of it stays told.
        foreach (var gone in seen.OrderByDescending(s => s.Value.Open).Skip(MostRemembered).Select(s => s.Key).ToList()) seen.Remove(gone);
        foreach (var agent in open)
        {
            cancel.ThrowIfCancellationRequested();
            try { LookAt(agent, agent.Chat!.File, rules, text => warnings.Add(new(agent, text)), cancel); }
            // What was found until then is told all the same, and the next look reads on from the same place.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { }
        }
        // Told once, and again only after there was room.
        if (rules.Runaway && agents.FirstOrDefault(a => a.State == AgentState.Working) is { } working)
        {
            var free = freeOn(working.Chat?.File ?? TokenRecords.Home(working.Home));
            if (free < NearlyFull && !isFull) warnings.Add(new(working, Phrase.Of("the disk has less than 2 GB left")));
            isFull = free < NearlyFull * (isFull ? 2 : 1);
        }
        return warnings;
    }

    private void LookAt(Agent agent, string file, GuardRules rules, Action<string> found, CancellationToken cancel)
    {
        var about = new FileInfo(file);
        if (!seen.TryGetValue(file, out var its))
            // What a conversation did before isn't news.
            seen[file] = its = new() { Offset = about.CreationTimeUtc > began!.Value.UtcDateTime ? 0 : about.Length };
        its.Open = now();
        if (about.Length < its.Offset) its.Offset = about.Length;
        if (about.Length - its.Offset > MostAtOnce) (its.Offset, its.Steps) = (about.Length - MostAtOnce, null);

        if (about.Length > its.Offset)
        {
            // A reader of Codex decides at the beginning of a record which of its two forms holds the steps, and the first ones may only come now.
            if (agent.Home.Provider == Provider.ChatGpt && its.Offset < Early) its.Steps = null;
            its.Steps ??= ChatReader.For(agent.Home).Steps(new(file));
            using var stream = ChatFiles.Open(file, out _);
            stream.Seek(its.Offset, SeekOrigin.Begin);
            // A line that isn't finished is read the next time.
            its.Offset += TokenRecords.EachLine(stream, line =>
            {
                if (TokenRecords.Parse(line) is not { } parsed) return;
                using (parsed) foreach (var step in its.Steps(parsed.RootElement))
                        // A new record can begin with a copy of an old one.
                        if (!(step.At < began)) Check(step);
            }, cancel);
        }

        if (agent.Failed is { } failed && failed != its.Failed)
        {
            its.Failed = failed;
            if (rules.Runaway && failed > began) found(Phrase.Of("stopped with an error"));
        }
        if (rules.Runaway)
        {
            var time = now();
            its.Sizes.Enqueue((time, about.Length));
            while (time - its.Sizes.Peek().At > Hour) its.Sizes.Dequeue();
            if (about.Length - its.Sizes.Peek().Length > FastGrowth && its.Told.Add("size")) found(Phrase.Of("its record grew by more than 500 MB within an hour"));
        }
        // Grok keeps its counts in a file of their own, which comes after the first turn.
        var counts = agent.Home.Provider == Provider.Grok ? new FileInfo(Path.Combine(about.DirectoryName!, "usage.json")) : about;
        if (rules.Cost > 0 && counts.Exists && now() - its.Counted > CountsAgain && its.CountedAt != (counts.LastWriteTimeUtc, counts.Length) && now() - its.CostTold > Hour)
        {
            (its.Counted, its.CountedAt) = (now(), (counts.LastWriteTimeUtc, counts.Length));
            if (SpentInAnHour(agent, counts.FullName, rules.Prices, cancel) >= rules.Cost) { its.CostTold = now(); found(Phrase.Of($"used tokens worth more than ${rules.Cost} within an hour, at API prices")); }
        }

        void Check(ChatStep step)
        {
            if (step.Kind == StepKind.Result)
            {
                its.Failures = step.Failed ? its.Failures + 1 : 0;
                if (rules.Runaway && its.Failures == FailuresInARow) found(Phrase.Count(FailuresInARow, $"1 command in a row failed", $"{MessageNumbers.Count(FailuresInARow):count} commands in a row failed"));
            }
            else if (step.Kind == StepKind.Note && step.Failed && rules.Runaway) found(Phrase.Of("stopped with an error"));
            if (step.Kind is not (StepKind.Command or StepKind.Change)) return;
            // What is written into a file isn't looked at, only which file it is.
            var text = step.Kind != StepKind.Change ? step.Text : step.Name.Length > 0 ? step.Name : string.Join('\n', PatchedFile().Matches(step.Text).Select(m => m.Groups[1].Value));
            if (rules.Secrets && (step.Kind == StepKind.Change || UsesFiles(step.Name)))
                foreach (var secret in SecretsIn(text)) if (its.Told.Add("secret " + secret)) found(Phrase.Of($"named the file {secret}, which can hold secrets"));
            foreach (var word in rules.Words)
                if ($"{step.Name} {text}".Contains(word, StringComparison.OrdinalIgnoreCase) && its.Told.Add("word " + word)) found(step.Kind == StepKind.Change ? Phrase.Of($"“{word}” is in the name of a file it changed") : Phrase.Of($"“{word}” is in a command it ran"));
        }
    }

    private double SpentInAnHour(Agent agent, string file, PriceTable? prices, CancellationToken cancel)
    {
        using var stream = ChatFiles.Open(file, out _);
        // Only those of Claude can be counted from the middle. A first line that is cut is passed over.
        var from = agent.Home.Provider == Provider.Claude ? Math.Max(0, stream.Length - MostAtOnce) : 0;
        return TokenRecords.Read(agent.Home.Provider, file, stream, from, "", cancel).Uses.Where(u => now() - u.Use.At < Hour)
            .GroupBy(u => u.Id).Sum(g => Prices.Cost(g.MaxBy(u => u.Use.Total)!.Use, prices) ?? 0);
    }

    /// Whether a tool of this name is a shell or reads files. What others are given is mostly prose, such as the task of a helper agent.
    private static bool UsesFiles(string tool) => !tool.Contains('.') && !tool.StartsWith("mcp__")
        && tool is not ("Agent" or "Task" or "SendMessage" or "Workflow" or "Skill" or "AskUserQuestion" or "TodoWrite" or "ExitPlanMode" or "WebSearch" or "WebFetch" or "ToolSearch" or "StructuredOutput"
            or "spawn_agent" or "send_input" or "send_message" or "update_plan" or "request_user_input"
            or "AgentSwarm" or "TodoList" or "NotifyUser" or "FetchURL" or "ask_user_question" or "exit_plan_mode" or "todo_write" or "web_search");

    /// The names of files that usually hold a password or key. Examples of such files hold none.
    public static IEnumerable<string> SecretsIn(string text) => Secret().Matches(text).Select(m => m.Groups["file"].Value).Distinct(StringComparer.OrdinalIgnoreCase);

    [GeneratedRegex("""(?<![\w.\-])(?<file>\.env(?!\.(example|sample|template|dist)\b)(\.[\w\-]+)?|id_(rsa|dsa|ecdsa|ed25519)|[\w\-.]+\.(pem|pfx|p12|ppk|kdbx)|\.credentials(\.json)?|credentials\.json|(?<=[\\/])credentials|\.git-credentials|\.npmrc|\.pypirc|\.netrc|_netrc|auth\.json|secrets?\.(json|ya?ml|toml))(?![\w\-]|\.\w)""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Secret();

    /// Older records of Codex name the files only in the patch. The lines that are written into them begin with a sign or a space.
    [GeneratedRegex(@"^\*\*\* (?:(?:Add|Update|Delete) File|Move to): ([^\r\n]+)", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex PatchedFile();

    private static long? FreeOn(string path)
    {
        try { return Path.GetPathRoot(Path.GetFullPath(path)) is { Length: > 0 } root ? new DriveInfo(root).AvailableFreeSpace : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }
}
