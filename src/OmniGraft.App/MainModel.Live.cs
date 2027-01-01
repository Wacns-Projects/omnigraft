using OmniGraft.Core;

namespace OmniGraft.App;

/// What belongs to conversations that are held here.
internal sealed partial class MainModel
{
    /// An update waits for one that is at work or has something typed. The others come back by their ID.
    public LiveDesk Live => field ??= Watched(new LiveDesk(backend, () => AllRows, now, quitting.Token, Settings, SaveSettings) { RoleOf = async id => { await Crew.LoadAsync(); return Crew.AgentOf(id) is { } its ? await Crew.RoleAsync(its) : null; } }, d => d.IsAtWork);

    /// Before OmniGraft ends because the person wants it to. True when no chat is cut off by it or they agree.
    public bool MayEndChats(string why) => !Live.IsAtWork || AgreesTo($"{why}\n\n{Phrase.Of("An agent is still at work in a chat, or a message isn’t sent yet. It is cut off, and what you typed is lost.")}");
}
