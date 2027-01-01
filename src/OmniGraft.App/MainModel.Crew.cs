using OmniGraft.Core;

namespace OmniGraft.App;

/// The person's own agents and their board.
internal sealed partial class MainModel
{
    /// An update waits for a task that is at work.
    public CrewModel Crew => field ??= Watched(new CrewModel(backend, now, () => AllRows, quitting.Token), c => c.IsAtWork);

    public async Task<Chat?> ChatOfAsync(BoardCard card)
    {
        var link = Crew.AgentOf(card.Agent)?.Account ?? card.Account;
        if (card.Session is not { } id || AllRows.FirstOrDefault(r => LinkTo(r) == link) is not { } row) return null;
        try { return await Task.Run(() => backend.LoadChats(row.Account, quitting.Token).Chats.FirstOrDefault(c => c.Id == id), quitting.Token); }
        catch (Exception e) when (e is not OutOfMemoryException) { return null; }
    }
}
