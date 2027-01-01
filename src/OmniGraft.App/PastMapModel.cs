using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A word of a project, which searches for itself.</summary>
internal sealed record PastTopicRow(string Word, int Chats)
{
    public string Tip => Phrase.Count(Chats, $"In 1 conversation. Choose it to search for it", $"In {Numbers.Count(Chats):count} conversations. Choose it to search for it");
    public string Spoken => Phrase.Of($"Search for {Word}");
}

/// <summary>A project with its topics, and how much of the past work it is.</summary>
internal sealed record PastProjectRow(string Name, string Folder, string Detail, double Share, IReadOnlyList<PastTopicRow> Topics)
{
    public string NoTopics => Topics.Count == 0 ? Phrase.Of("Nothing comes up more than once yet.") : "";
}

/// <summary>Reads the beginnings of all conversations once and shows what each project was about.</summary>
internal sealed class PastMapModel(IBackend backend, Func<Task<AllChats>> list, CancellationToken quitting) : Observable
{
    private const int Most = 60;
    private readonly CancellationTokenSource closed = CancellationTokenSource.CreateLinkedTokenSource(quitting);

    public IReadOnlyList<PastProjectRow> Projects { get; private set; } = [];
    public bool IsReading { get; private set; }
    public double Percent { get; private set; }
    public string Status { get; private set; } = "";

    public async Task ReadAsync()
    {
        if (IsReading) return;
        (IsReading, Status) = (true, Phrase.Of("Reading your conversations…"));
        Changed("");
        try
        {
            var all = await list().WaitAsync(closed.Token);
            var progress = new Share();
            var work = Task.Run(() => backend.MapPastWork(all.Chats, progress, closed.Token), closed.Token);
            while (!work.IsCompleted)
            {
                await Task.WhenAny(work, Task.Delay(100, closed.Token));
                Percent = progress.Value * 100;
                Changed(nameof(Percent));
            }
            var map = await work;
            var most = map.Projects.Count == 0 ? 1 : map.Projects.Max(p => p.Chats);
            Projects = [.. map.Projects.Take(Most).Select(p => new PastProjectRow(p.Folder.Length == 0 ? Phrase.Of("Without a folder") : PastWork.NameOf(p.Folder), p.Folder,
                $"{Phrase.Count(p.Chats, $"1 conversation", $"{Numbers.Count(p.Chats):count} conversations")} · {Phrase.Of($"last on {p.Last.LocalDateTime.ToString("d", Wording.Dates)}")}",
                100.0 * p.Chats / most, [.. p.Topics.Select(t => new PastTopicRow(t.Word, t.Chats))]))];
            var (left, unread) = (map.Projects.Count - Projects.Count, map.Unread + all.Unreadable);
            Status = string.Join(" ", new[]
            {
                Projects.Count == 0 ? Phrase.Of("There are no conversations yet.") : Phrase.Count(map.Projects.Count, $"1 project.", $"{Numbers.Count(map.Projects.Count):count} projects, those with the most conversations first."),
                left > 0 ? Phrase.Count(left, $"1 with fewer isn’t shown.", $"{Numbers.Count(left):count} with fewer aren’t shown.") : "",
                unread > 0 ? Phrase.Count(unread, $"1 conversation couldn’t be read to the end.", $"{Numbers.Count(unread):count} conversations couldn’t be read to the end.") : "",
                all.Missing(),
            }.Where(t => t.Length > 0));
        }
        catch (Exception) when (closed.IsCancellationRequested) { return; }
        catch (Exception e) { Status = Problem.Describe(e, Phrase.Of("The conversations couldn’t be read.")); }
        IsReading = false;
        Changed("");
    }

    public void Close() => closed.Cancel();

    private sealed class Share : IProgress<double>
    {
        private double value;
        public double Value => Volatile.Read(ref value);
        // Several threads report, and not in order.
        public void Report(double now) { if (now > Value) Volatile.Write(ref value, now); }
    }
}
