using OmniGraft.Core;

namespace OmniGraft.App;

/// What the last reply says was done, beside the commands.
internal sealed partial class ChatModel
{
    public IReadOnlyList<ClaimLine> Claims { get; private set; } = [];
    /// "" without any, and then there is no button.
    public string ClaimsText => Claims.Count > 0 ? Phrase.Of($"_What it says it did ({Numbers.Count(Claims.Count)})…") : "";
}
