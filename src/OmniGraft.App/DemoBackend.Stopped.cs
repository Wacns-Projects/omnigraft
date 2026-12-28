using OmniGraft.Core;

namespace OmniGraft.App;

internal partial class DemoBackend
{
    /// For a picture.
    public bool HasNoneStopped { get; set; }
    private readonly HashSet<string> gone = [];

    public IReadOnlyList<StoppedSession> StoppedSessions(IReadOnlyList<Account> accounts, CancellationToken cancel)
    {
        if (HasNoApps || HasNoneStopped) return [];
        var now = DateTimeOffset.Now;
        StoppedSession? Of(Provider app, bool usual, int at, StopKind kind, int minutes) => accounts.FirstOrDefault(a => a.Provider == app && a.IsDefault == usual && DemoChats.List(a).Chats.Count > at) is { } home
            ? new(DemoChats.List(home).Chats[at], kind, now.AddMinutes(-minutes)) : null;
        var all = new[]
        {
            Of(Provider.Claude, true, 2, StopKind.CutOff, 14) is { } its ? its with { Folder = its.Chat.Folder, Cache = new(its.At, TimeSpan.FromHours(1)) } : null,
            Of(Provider.ChatGpt, true, 1, StopKind.AtLimit, 190),
            Of(Provider.Claude, false, 0, StopKind.CutOff, 260) is { } moved ? moved with { Folder = @"C:\Projects\demo", Later = Phrase.Count(1, $"A task was scheduled in it. Claude Code starts it by itself, without a message from you, at the next time it was set for, unless that has expired.",
                $"{Numbers.Count(1):count} tasks were scheduled in it. Claude Code starts them by itself, without a message from you, at the next time it was set for, unless that has expired.") } : null,
            Of(Provider.ChatGpt, false, 0, StopKind.CutOff, 700) is { } goal ? goal with { WhyNot = Phrase.Of("It has a goal that is still active (/goal), and Codex goes on with it as soon as it opens.") + " " + Phrase.Of("Continue it from Conversations if you want that.") } : null,
            Of(Provider.Claude, false, 1, StopKind.CutOff, 1500) is { } old ? old with { WhyNot = Phrase.Of($"{old.Chat.Folder} isn’t there any more, so the conversation can’t be continued.") } : null,
        };
        lock (gate) return [.. all.OfType<StoppedSession>().Where(s => !gone.Contains(s.Chat.Key))];
    }

    public IReadOnlyList<string> ContinueStopped(IReadOnlyList<StoppedSession> chosen, IReadOnlyList<Account> accounts) { lock (gate) return [.. chosen.Select(s => gone.Add(s.Chat.Key) ? "" : Phrase.Of("It was opened already."))]; }
    public void HideStopped(StoppedSession its) { lock (gate) gone.Add(its.Chat.Key); }
}
