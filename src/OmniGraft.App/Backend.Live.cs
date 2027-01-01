using OmniGraft.Core;

namespace OmniGraft.App;

/// Conversations that OmniGraft itself holds with an agent.
internal partial interface IBackend
{
    /// Starts the app's own command. Nothing is sent to its maker before the first message.
    Task<ILiveChat> OpenLiveAsync(LiveStart start, Action<LiveEvent> tell, CancellationToken cancel);
}

internal sealed partial class LiveBackend
{
    public Task<ILiveChat> OpenLiveAsync(LiveStart start, Action<LiveEvent> tell, CancellationToken cancel) =>
        Task.Run(async () => (ILiveChat)await LiveChats.OpenAsync(start, new(AccountStore.DefaultRoot), tell, cancel), cancel);
}

/// Nothing is started. It answers by itself, with a question on the way.
internal partial class DemoBackend
{
    public Task<ILiveChat> OpenLiveAsync(LiveStart start, Action<LiveEvent> tell, CancellationToken cancel) => Task.FromResult<ILiveChat>(new DemoLive(start, tell));
}

internal sealed class DemoLive : ILiveChat
{
    private readonly Action<LiveEvent> tell;
    private readonly LiveStart start;
    private string model, level;
    private int turn;

    public DemoLive(LiveStart start, Action<LiveEvent> tell)
    {
        (this.start, this.tell, model, level) = (start, tell, start.Model.Length > 0 ? start.Model : "large", start.Thinking.Length > 0 ? start.Thinking : "medium");
        Session = start.Session ?? Guid.NewGuid().ToString();
        tell(new LiveNamed(Session));
        Offer();
    }

    public string? Session { get; }
    public bool IsWorking { get; private set; }
    public bool HearsWhy => true;

    private void Offer() => tell(new LiveOffer([
        new(LiveChoiceKind.Model, model, [new("large", Phrase.Of("Large model"), Phrase.Of("For hard work")), new("small", Phrase.Of("Small model"), Phrase.Of("Faster, and uses less"))]),
        new(LiveChoiceKind.Thinking, level, [new("low", "low"), new("medium", "medium"), new("high", "high")])]));

    public Task SendAsync(string text, IReadOnlyList<string>? pictures = null)
    {
        (IsWorking, turn) = (true, turn + 1);
        tell(new LiveBegan());
        tell(new LiveSaid($"a{turn}", StepKind.Reply, Phrase.Of("I’ll run the tests first, to see where it stands."), true));
        tell(new LiveStep(Step(StepKind.Command, "npm test", "t1")));
        tell(new LiveStep(Step(StepKind.Result, string.Join("\n", "42 passed, 1 failed", "  checkout: adds the tax twice"), "t1") with { Failed = true }));
        tell(new LiveFilled(48_000, 200_000));
        tell(new LiveAsked(new($"q{turn}", "Edit", System.Text.Json.JsonSerializer.SerializeToElement(new { file_path = @"C:\Projects\website\checkout.js", old_string = "total = price + tax + tax", new_string = "total = price + tax" }),
            [new("allow", LiveAnswerKind.Allow), new("more", LiveAnswerKind.AllowMore, Phrase.Of("Allow changes for this conversation")), new("deny", LiveAnswerKind.Deny)]) { Folder = start.Folder }));
        return Task.CompletedTask;
    }

    private static ChatStep Step(StepKind kind, string text, string call) => new(kind, null, "", text, default) { Call = call };

    public Task StopAsync()
    {
        if (!IsWorking) return Task.CompletedTask;
        tell(new LiveUnasked($"q{turn}"));
        End(LiveEnd.Stopped);
        return Task.CompletedTask;
    }

    private void End(LiveEnd how) { IsWorking = false; tell(new LiveEnded(how)); }

    public Task<bool> AnswerAsync(string question, string answer, string say = "", IReadOnlyDictionary<string, string>? answers = null)
    {
        if (!IsWorking || question != $"q{turn}") return Task.FromResult(false);
        if (answer != "deny") tell(new LiveStep(Step(StepKind.Change, "- total = price + tax + tax\n+ total = price + tax", "t2")));
        tell(new LiveSaid($"b{turn}", StepKind.Reply, answer == "deny" ? Phrase.Of("All right, I’ll leave it as it is.") : Phrase.Of("The tax was added twice. It is fixed now."), true));
        End(LiveEnd.Done);
        return Task.FromResult(true);
    }

    public Task ChooseAsync(LiveChoiceKind kind, string id)
    {
        if (kind == LiveChoiceKind.Model) model = id; else level = id;
        Offer();
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync() { tell(new LiveClosed("")); return ValueTask.CompletedTask; }
}
