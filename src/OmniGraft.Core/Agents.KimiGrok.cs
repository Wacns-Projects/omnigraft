namespace OmniGraft.Core;

/// Kimi and Grok write down which program has a session open, so only those are looked at. Their records say when a turn begins and ends.
public sealed partial class AgentWatch
{
    /// In its automatic mode another model may decide for the person, which Grok gives 30 seconds.
    internal static readonly TimeSpan GrokDecides = TimeSpan.FromSeconds(35);
    /// The next turn of Kimi begins at once. Without it, the session has finished after all.
    private static readonly TimeSpan Follows = TimeSpan.FromSeconds(30);

    private readonly Dictionary<string, (long Length, DateTime Written, long Read, SessionTurns Turns)> turns = new(StringComparer.OrdinalIgnoreCase);

    private List<Agent> OfKimiOrGrok(Account account, CancellationToken cancel)
    {
        var app = account.Provider;
        var open = SessionMarks.Open(account, ReadAbout, startOf).Where(h => ChatResume.IsIdOf(app, h.Session)).DistinctBy(h => h.Session, StringComparer.OrdinalIgnoreCase).ToList();
        if (open.Count == 0) return [];
        // Some marks are of no session, such as while Kimi puts its list in order.
        var places = !account.IsDefault && Files.IsLink(Path.Combine(TokenRecords.Home(account), "sessions")) ? [] : ChatSessions.Below(new(Path.Combine(TokenRecords.Home(account), "sessions")));
        var found = open.Select(h => (Holder: h, Folder: places.Select(p => new DirectoryInfo(Path.Combine(p.FullName, h.Session))).FirstOrDefault(d => d.Exists && !d.Attributes.HasFlag(FileAttributes.ReparsePoint)))).Where(s => s.Folder is not null)
            .Select(s => (s.Holder, Folder: s.Folder!, Record: new FileInfo(app == Provider.Kimi ? Path.Combine(s.Folder!.FullName, "agents", "main", "wire.jsonl") : Path.Combine(s.Folder!.FullName, "events.jsonl")))).ToList();
        var chats = ChatsOf(account, found.Select(s => (s.Holder.Session, StampOf(s.Folder, s.Record))), cancel);
        var agents = new List<Agent>();
        foreach (var (holder, folder, record) in found)
        {
            cancel.ThrowIfCancellationRequested();
            var chat = chats.GetValueOrDefault(holder.Session);
            var agent = About(holder, record, app == Provider.Kimi ? HelpersOf(folder, holder.Noted) : []);
            // The program of a page in a browser has no window that shows the session. Only a Kimi in a terminal with this one session can be ended.
            var (isAlone, isInTerminal) = (open.Count(h => h.Process == holder.Process) == 1, app == Provider.Kimi && holder.Client == "kimi_code_cli");
            agents.Add(agent with
            {
                Folder = chat?.Folder is { Length: > 0 } its ? its : holder.Folder.Length > 0 ? holder.Folder
                    // One that was asked nothing yet is in no list.
                    : JsonFields.ReadFile(Path.Combine(folder.FullName, "state.json")).Field("workDir").Text() is { } its2 ? ChatSessions.FolderOf(its2) : "",
                Chat = chat, Steps = chat is null ? [] : EndOf(chat).Steps, Terminal = holder.Client == "web" ? 0 : holder.Process,
                Process = isAlone && isInTerminal ? holder.Process : 0, Started = isAlone && isInTerminal ? holder.Start : null,
            });
        }
        return agents;

        // The list takes a session of Grok only once its summary has a prompt, and its events can be long before that.
        string StampOf(DirectoryInfo folder, FileInfo record) => app == Provider.Grok ? new FileInfo(Path.Combine(folder.FullName, "summary.json")) is { Exists: true } summary ? $"{summary.LastWriteTimeUtc.Ticks}" : ""
            : record.Exists ? $"{System.Numerics.BitOperations.Log2((ulong)record.Length)}" : "";

        Agent About(SessionHolder holder, FileInfo record, IReadOnlyList<FileInfo> helpers)
        {
            var its = record.Exists ? TurnsOf(app, record) : null;
            // The conversation of Grok is in a file of its own.
            var written = helpers.Append(record).Append(new(Path.Combine(record.DirectoryName!, "updates.jsonl"))).Where(f => f.Exists).Select(f => (DateTimeOffset?)f.LastWriteTimeUtc).Max();
            // What another program began before this one opened the session was cut off then.
            bool IsOfNow(DateTimeOffset? at) => at >= holder.Noted - TimeSpan.FromSeconds(5);
            var works = its is { Works: true } or { GoesOn: true } && !(its.GoesOn && now() - its.At > Follows);
            // Grok can run its turns in a program behind the terminals. One that has moved on since this terminal opened it wasn't cut off.
            var goesOnHere = its?.Moved > holder.Noted;
            var state = !works ? !record.Exists || its?.Works is not null || its is not null && record.Length <= Tails[^1] ? AgentState.Idle : AgentState.Unknown : goesOnHere || IsOfNow(its!.Began) || its.Began is null && IsOfNow(its.At) ? AgentState.Working : AgentState.Unknown;
            var isBackground = false;
            // What Kimi left in the background. A helper is work, and its end begins the next turn a moment later. A command alone is none that anybody has to hear the end of.
            if (state == AgentState.Idle && its is { LeftSome: true } && IsOfNow(its.At))
            {
                var hasTasks = its.Tasks.Values.Any(IsOfNow);
                var helps = helpers.Any(h => TurnsOf(app, h) is { } of && (of.Works == true ? IsOfNow(of.Began ?? of.At) && (hasTasks || now() - h.LastWriteTimeUtc < Doubtful) : of.Works == false && of.At >= its.At && now() - of.At < Follows));
                (state, isBackground) = (helps || hasTasks ? AgentState.Working : state, !helps && hasTasks);
            }
            var since = state == AgentState.Working ? its!.Began ?? its.At : its?.At ?? holder.Noted;
            // The app may only now note that such a turn was cut off, and that is no news.
            var agent = new Agent(account, holder.Session, state, since) { Written = written, Began = its?.Began, Otherwise = state == AgentState.Unknown ? AgentState.Idle : null, IsBackground = isBackground, Failed = its?.Failed };
            bool Waits(SessionWait wait) => (goesOnHere || IsOfNow(wait.At)) && !(wait.MayBeDecided && now() - wait.At < GrokDecides);
            var own = its?.Waits.Where(Waits).ToList() ?? [];
            var asked = own.Concat(helpers.SelectMany(h => TurnsOf(app, h)?.Waits ?? []).Where(Waits)).OrderBy(w => w.At).ToList();
            return asked is not [var first, ..] ? agent : agent with
            {
                State = AgentState.Waiting, IsBackground = false, Since = first.At, WaitingFor = asked.Select(w => w.IsPermission).Distinct().Count() > 1 ? Phrase.Of("a permission and an answer") : first.IsPermission ? Phrase.Of("a permission") : Phrase.Of("an answer"),
                // Its own turn goes on, or is over, while a helper asks. Mostly it only waits for that helper, so after an hour without a word it doesn't count as work.
                Otherwise = own.Count > 0 ? null : state == AgentState.Working && now() - written > Doubtful ? AgentState.Unknown : state,
            };
        }
    }

    /// Those that wrote something since it was opened.
    private static List<FileInfo> HelpersOf(DirectoryInfo folder, DateTimeOffset since) =>
        [.. ChatSessions.Below(new(Path.Combine(folder.FullName, "agents"))).Where(d => d.Name != "main").Select(d => new FileInfo(Path.Combine(d.FullName, "wire.jsonl"))).Where(f => f.Exists && f.LastWriteTimeUtc >= since.UtcDateTime)];

    /// Null when it can't be read now and never was. Only what was added since the last look is read, so a wait that began long ago is still known.
    private SessionTurns? TurnsOf(Provider app, FileInfo record)
    {
        looked.Add(record.FullName);
        if (turns.TryGetValue(record.FullName, out var known) && known.Length == record.Length && known.Written == record.LastWriteTimeUtc) return known.Turns;
        try
        {
            var (its, read) = known.Turns is { } before && known.Read <= record.Length && record.Length - known.Read < Tails[^1] ? (before, known.Read + Feed(before, known.Read)) : Begin();
            turns[record.FullName] = (record.Length, record.LastWriteTimeUtc, read, its);
            return its;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { turns.Remove(record.FullName); return known.Turns; }

        (SessionTurns, long) Begin()
        {
            foreach (var tail in Tails)
            {
                var (its, from) = (SessionTurns.For(app), Math.Max(0, record.Length - tail));
                var read = from + Feed(its, from, isCut: from > 0);
                if (its.Works == false || its.Began is not null || from == 0 || tail == Tails[^1]) return (its, read);
            }
            throw new InvalidOperationException();
        }

        long Feed(SessionTurns its, long from, bool isCut = false)
        {
            using var stream = ChatFiles.Open(record.FullName, out _);
            stream.Seek(from, SeekOrigin.Begin);
            return TokenRecords.EachLine(stream, line =>
            {
                // The first one begins somewhere in its middle.
                if (isCut) { isCut = false; return; }
                if (TokenRecords.Parse(line) is { } parsed) using (parsed) its.Add(parsed.RootElement);
            }, default);
        }
    }
}
