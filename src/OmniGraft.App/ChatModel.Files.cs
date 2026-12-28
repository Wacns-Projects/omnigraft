using OmniGraft.Core;

namespace OmniGraft.App;

/// The files that the conversation made.
internal sealed partial class ChatModel
{
    public IReadOnlyList<MadeFile> Made { get; private set; } = [];
    private bool hasGaps;
    /// "" without any, and then there is no button.
    public string FilesText => Made.Count > 0 ? Phrase.Of($"Fi_les ({Numbers.Count(Made.Count)})…") : "";

    public MadeFilesModel ListFiles() => new(backend, Title, Made, Chat.Folder, Helpers.Count > 0, now, startsMidway, hasGaps);
}
