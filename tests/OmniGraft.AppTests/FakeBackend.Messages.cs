using OmniGraft.Core;

namespace OmniGraft.AppTests;

internal sealed partial class FakeBackend
{
    /// What would have gone to a messaging service. Nothing is really sent.
    public List<(MessageTarget Target, string Title, string Text)> SentToService { get; } = [];
    public Exception? ServiceProblem { get; set; }
    /// Holds what is sent until it is over.
    public Task ServiceTakes { get; set; } = Task.CompletedTask;
    public Task SendToServiceAsync(MessageTarget target, string title, string text, CancellationToken cancel)
    {
        if (ServiceProblem is { } e) throw e;
        lock (SentToService) SentToService.Add((target, title, text));
        return ServiceTakes;
    }
}
