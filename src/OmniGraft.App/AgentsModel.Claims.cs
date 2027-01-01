using OmniGraft.Core;

namespace OmniGraft.App;

/// What the chosen session says it did, beside the commands it ran. Its conversation is read once after each turn.
internal sealed partial class AgentsModel
{
    private string claimsOf = "";
    private string? claimsKey;
    private CancellationTokenSource? claimsRead;
    public IReadOnlyList<ClaimLine> Claims { get; private set { if (field.SequenceEqual(value)) return; Set(ref field, value); Changed(nameof(HasClaims)); } } = [];
    public bool HasClaims => Claims.Count > 0;
    public string AboutClaims => ClaimLine.About;
    /// Done when the last look is. Tests wait for it.
    internal Task ClaimsRead { get; private set; } = Task.CompletedTask;

    private void LookAtClaims()
    {
        // While it works, or waits for an answer, more is to come.
        var (chat, session) = Selected?.Agent is { State: AgentState.Idle, Chat: { } its } agent ? (its, agent.Key) : (null, null);
        var key = chat is null ? "" : $"{session}\n{chat.Last:O}";
        if (key == claimsOf) return;
        claimsRead?.Cancel();
        // What stood there for the same one stays until the new is known.
        if (session != claimsKey) Claims = [];
        (claimsOf, claimsKey, claimsRead) = (key, session, null);
        if (chat is null || closed.IsCancellationRequested) return;
        claimsRead = CancellationTokenSource.CreateLinkedTokenSource(closed.Token);
        ClaimsRead = ReadClaimsAsync(chat, key, claimsRead.Token);
    }

    private async Task ReadClaimsAsync(Chat chat, string key, CancellationToken stop)
    {
        IReadOnlyList<ClaimLine> found = [];
        try { found = await Task.Run(() => ClaimLine.Of(backend.ReadChat(chat, new Progress<double>(), stop)), stop); }
        // One that can't be read says nothing. The reader tells why when it is opened.
        catch (Exception e) when (e is not OutOfMemoryException) { }
        if (key == claimsOf && !stop.IsCancellationRequested) Claims = found;
    }
}
