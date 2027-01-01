using OmniGraft.App;
using OmniGraft.Core;

namespace OmniGraft.AppTests;

/// A conversation in which a test says what the agent does.
internal sealed class FakeLive(LiveStart start, Action<LiveEvent> tell) : ILiveChat
{
    public LiveStart Start => start;
    public Action<LiveEvent> Tell => tell;
    public string? Session { get; set; }
    public bool IsWorking { get; set; }
    public bool HearsWhy { get; init; } = true;
    public List<(string Text, IReadOnlyList<string> Pictures)> Sent { get; } = [];
    public List<string> Did { get; } = [];
    public Exception? Trouble { get; set; }
    public Task SendAsync(string text, IReadOnlyList<string>? pictures = null)
    {
        if (Trouble is { } e) throw e;
        Sent.Add((text, pictures ?? []));
        return Task.CompletedTask;
    }
    public Task StopAsync() { Did.Add("stop"); return Task.CompletedTask; }
    public Task<bool> AnswerAsync(string question, string answer, string say = "", IReadOnlyDictionary<string, string>? answers = null)
    {
        Did.Add($"{question} {answer} {say}{string.Concat((answers ?? new Dictionary<string, string>()).Select(a => $"{a.Key}={a.Value}"))}".Trim());
        return Task.FromResult(true);
    }
    public Task ChooseAsync(LiveChoiceKind kind, string id) { Did.Add($"{kind} {id}"); return Task.CompletedTask; }
    public ValueTask DisposeAsync() { Did.Add("closed"); return ValueTask.CompletedTask; }
}

internal sealed partial class FakeBackend
{
    public List<FakeLive> Live { get; } = [];
    public Exception? LiveProblem { get; set; }
    public Task<ILiveChat> OpenLiveAsync(LiveStart start, Action<LiveEvent> tell, CancellationToken cancel)
    {
        if (LiveProblem is { } e) return Task.FromException<ILiveChat>(e);
        var its = new FakeLive(start, tell);
        Live.Add(its);
        return Task.FromResult<ILiveChat>(its);
    }
}
