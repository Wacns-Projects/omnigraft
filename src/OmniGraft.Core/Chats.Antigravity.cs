using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>The conversations of Antigravity.</summary>
internal sealed class AntigravityChats : ChatReader
{
    public override ChatList List(Account account, CancellationToken cancel) => new([]);
    public override Func<JsonElement, IEnumerable<ChatStep>> Steps(ChatPart part) => _ => [];
}
