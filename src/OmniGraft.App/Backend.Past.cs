using OmniGraft.Core;

namespace OmniGraft.App;

/// What past conversations were about.
internal partial interface IBackend
{
    PastMap MapPastWork(IReadOnlyList<Chat> chats, IProgress<double> progress, CancellationToken cancel);
}

internal sealed partial class LiveBackend
{
    public PastMap MapPastWork(IReadOnlyList<Chat> chats, IProgress<double> progress, CancellationToken cancel) => Reading.In(cancel, cancel => PastWork.Map(chats, progress, cancel), isAsked: true);
}

internal partial class DemoBackend
{
    public PastMap MapPastWork(IReadOnlyList<Chat> chats, IProgress<double> progress, CancellationToken cancel) =>
        PastWork.Map(chats, (chat, _) => DemoChats.Steps(chat).Where(s => s.Kind == StepKind.Prompt).Select(s => s.Text), progress, cancel);
}
