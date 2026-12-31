using OmniGraft.Core;

namespace OmniGraft.App;

/// Limit notifications to a messaging service. They are set up in the window only: no file, link, backup or option brings any of it.
internal sealed partial class Settings
{
    public bool SendsMessages { get; set; }
    public MessageService MessageService { get; set; }
    /// Also when a session of an agent waits or has finished.
    public bool MessagesAgents { get; set; }
    /// Only for ntfy and an own web address.
    public string MessageServer { get; set; } = "";
    /// Only for Telegram.
    public string MessageChat { get; set; } = "";
    /// Encrypted by MessageSecret. In no backup, and never shown.
    public string MessageSecret { get; set; } = "";
}
