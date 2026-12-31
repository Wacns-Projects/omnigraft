using OmniGraft.Core;

namespace OmniGraft.App;

/// Limit notifications to a messaging service.
internal partial interface IBackend
{
    /// Throws a GraftException that says why it couldn't be sent.
    Task SendToServiceAsync(MessageTarget target, string title, string text, MessageEvent about, CancellationToken cancel);
}

internal sealed partial class LiveBackend
{
    public Task SendToServiceAsync(MessageTarget target, string title, string text, MessageEvent about, CancellationToken cancel) => MessageSender.SendAsync(target, title, text, about, cancel);
}

internal partial class DemoBackend
{
    /// Nothing leaves the PC in the demo.
    public Task SendToServiceAsync(MessageTarget target, string title, string text, MessageEvent about, CancellationToken cancel) => Task.CompletedTask;
}
