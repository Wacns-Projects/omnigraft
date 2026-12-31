using OmniGraft.Core;

namespace OmniGraft.App;

/// Limit notifications to a messaging service: each time one is shown on this PC, with the same words.
internal sealed partial class MainModel
{
    private Func<string> messageState = Nothing;
    private Task sending = Task.CompletedTask;

    public static string NameOf(MessageService service) => service switch { MessageService.Ntfy => "ntfy", MessageService.Web => Phrase.Of("Your own web address"), _ => $"{service}" };
    public static IReadOnlyList<Choice<MessageService>> MessageServices => [.. Enum.GetValues<MessageService>().Select(s => new Choice<MessageService>(s, NameOf(s)))];

    public MessageTarget? SavedMessages => MessageSecret.Reveal(Settings.MessageService, Settings.MessageServer, Settings.MessageChat, Settings.MessageSecret);

    /// Without a target, what was saved is forgotten and nothing is sent any more.
    public void SaveMessages(bool on, MessageTarget? target, bool agents = false)
    {
        messageState = Nothing;
        Choose(() =>
        {
            Settings.SendsMessages = on && target is not null;
            (Settings.MessageServer, Settings.MessageChat, Settings.MessageSecret) = (target?.Server ?? "", target?.Chat ?? "", target is null ? "" : MessageSecret.Hide(target));
            Settings.MessagesAgents = agents && target is not null;
            if (target is not null) Settings.MessageService = target.Service;
        });
    }

    /// For Settings: whether and where they go, or why the last one didn't.
    public string MessageSummary => !Settings.SendsMessages ? Phrase.Of("Off")
        : SavedMessages is not { } target ? $"{Phrase.Of("On.")} {MessagesUnreadable}"
        : string.Join(" ", new[] { Phrase.Of($"On, to {target.Host}."), IsOffline ? Phrase.Of("Nothing is sent while OmniGraft stays offline.") : messageState() }.Where(t => t.Length > 0));
    internal static string MessagesUnreadable => Phrase.Of("What lets OmniGraft write there can’t be read on this PC. Type it again.");

    /// Those that are on screen now. What was held back comes here later, and what is muted never.
    private void SendToService(IReadOnlyList<HeldNotice> shown)
    {
        if (!Settings.SendsMessages || shown.Count == 0 || IsOffline || SavedMessages is not { } target) return;
        var (title, text) = MessageOf(shown);
        _ = sending = SendAfterAsync(sending, target, title, text, MessageEvent.Limit);
    }

    /// The title says which app waits or has finished. The name of a conversation or a question stays on this PC.
    private void SendAgentToService(string title, Account? home)
    {
        if (!Settings.SendsMessages || !Settings.MessagesAgents || IsOffline || SavedMessages is not { } target) return;
        var (heading, text) = HideDetails ? (Undetailed.Title, Phrase.Of("There is news about an agent.")) : (title, home is null ? "" : HiddenNames.Name(home));
        _ = sending = SendAfterAsync(sending, target, heading, text, MessageEvent.Agent);
    }

    internal (string Title, string Text) MessageOf(IReadOnlyList<HeldNotice> shown)
    {
        if (HideDetails) return (Undetailed.Title, Phrase.Of("There is news about an account."));
        var at = now();
        // One that waited says since when.
        string Words(HeldNotice its) => (at - its.At > TimeSpan.FromMinutes(1) ? $"{Wording.Capital(Wording.At(its.At, at))}: " : "") + its.Worded(at);
        return shown is [var one] ? (one.Heading, Words(one)) : (Undetailed.Title, string.Join("\n", shown.Select(s => $"{s.Heading}. {Words(s)}")));
    }

    private async Task SendAfterAsync(Task before, MessageTarget target, string title, string text, MessageEvent about)
    {
        await before;
        // One before it can take long. Meanwhile the person may have turned this off or chosen another place.
        bool IsWanted() => Settings.SendsMessages && SavedMessages == target && (about != MessageEvent.Agent || Settings.MessagesAgents);
        if (!IsWanted() || IsOffline) return;
        var time = now();
        try
        {
            await Task.Run(() => backend.SendToServiceAsync(target, title, text, about, quitting.Token));
            if (!IsWanted()) return;
            messageState = () => Phrase.Of($"The last one was sent at {ClockTime.Text(time)}.");
        }
        catch (OperationCanceledException) { return; }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            if (!IsWanted()) return;
            var problem = Problem.Describe(e, Phrase.Of("It couldn’t be sent."));
            messageState = () => Phrase.Of($"The last one, at {ClockTime.Text(time)}, wasn’t sent: {problem}");
        }
        Changed(nameof(MessageSummary));
    }

    /// With made-up values, exactly as a real one would look. The answer is what became of it.
    public async Task<string> TestMessagesAsync(MessageTarget target)
    {
        if (IsOffline) return Phrase.Of("Nothing is sent while OmniGraft stays offline.");
        var (title, text) = MessageExample;
        try { await Task.Run(() => backend.SendToServiceAsync(target, Phrase.Of($"Test: {title}"), text, MessageEvent.Test, quitting.Token)); }
        catch (OperationCanceledException) { return ""; }
        catch (Exception e) when (e is not OutOfMemoryException) { return Problem.Describe(e, Phrase.Of("It couldn’t be sent.")); }
        return Phrase.Of($"Sent to {target.Host} at {ClockTime.Text(now())}. Look whether it arrived.");
    }

    /// No name of a real account.
    public (string Title, string Text) MessageExample
    {
        get
        {
            var app = Providers.Label(Provider.Claude);
            return HideDetails ? MessageOf([new(now(), "", "")])
                : (Phrase.Of($"{app} usage is low"), $"{(HideNames ? $"{app} 1" : Phrase.Of("work", "a made-up name of an account"))}: {Phrase.Of($"{Wording.LimitName("5-hour")} limit, {Wording.Within(9, false)}.")} {new HeldTime(HeldKind.Resets, now().AddHours(1)).Text(now(), now())}");
        }
    }
}
