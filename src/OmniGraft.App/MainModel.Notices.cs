using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>What a notification says while its details are hidden. It names nobody.</summary>
internal static class Undetailed
{
    public const string Title = "OmniGraft";
    public static string Any => Phrase.Of("There is news for you. Click to see it.");
    public static string Account => Phrase.Of("There is news about an account. Click to see it.");
    public static string Usage => Phrase.Of("There is news about your usage. Click to see it.");
    public static string Update => Phrase.Of("There is news about OmniGraft. Click to see it.");
    public static string Agent => Phrase.Of("There is news about an agent. Click to see it.");
}

/// Which apps may tell something, how much of it can be read, and the list of what was told.
internal sealed partial class MainModel
{
    /// Goes before every other choice about notifications of the app.
    public bool Mutes(Provider app) => Settings.MutedApps.Contains(app);
    public bool TellsOfClaude { get => !Mutes(Provider.Claude); set => Mute(Provider.Claude, !value); }
    public bool TellsOfChatGpt { get => !Mutes(Provider.ChatGpt); set => Mute(Provider.ChatGpt, !value); }
    public bool TellsOfAntigravity { get => !Mutes(Provider.Antigravity); set => Mute(Provider.Antigravity, !value); }
    public bool TellsOfKimi { get => !Mutes(Provider.Kimi); set => Mute(Provider.Kimi, !value); }
    public bool TellsOfGrok { get => !Mutes(Provider.Grok); set => Mute(Provider.Grok, !value); }
    /// Whoever doesn't have one of these isn't told of it. An app without its command can still have sessions, such as those of an editor's extension, and these are told of.
    public bool HasKimi => Has(Provider.Kimi);
    public bool HasGrok => Has(Provider.Grok);
    private bool Has(Provider app) => Groups.First(g => g.Provider == app).IsThere || Counted.Any(a => a.Provider == app);
    private void Mute(Provider app, bool on) { if (on != Mutes(app)) Choose(() => Settings.MutedApps = on ? [.. Settings.MutedApps, app] : [.. Settings.MutedApps.Where(a => a != app)]); }
    /// For where levels are chosen, which don't count for these apps.
    public string MutedNote => Enum.GetValues<Provider>().Where(Mutes).Select(Providers.Label).ToList() switch
    {
        [] => "",
        [var one] => Phrase.Of($"{one} is muted in Settings, so you are told nothing about its accounts, whatever you choose here."),
        [.. var first, var last] => Phrase.Of($"{string.Join(Phrase.Comma, first)} and {last} are muted in Settings, so you are told nothing about their accounts, whatever you choose here."),
    };

    /// Under the switches of the apps.
    public string MutingNote => (KeepNotices ? Phrase.Of("OmniGraft tells you nothing about an app that is off, and what you missed is in the past notifications.")
        : Phrase.Of("OmniGraft tells you nothing about an app that is off, and what you miss is lost, because the list of past notifications is off."))
        + " " + Phrase.Of("Questions of its agents still open, without a sound.");
    /// For a question of an agent, whose window opens in any case.
    public void PlayForQuestion(AskModel question) { if (!Mutes(question.App)) PlaySound(Heard(Settings.AgentSound)); }

    public bool HideDetails { get => Settings.HideDetails; set => Choose(() => Settings.HideDetails = value); }
    /// What the notification that is raised now says while details are hidden.
    public string AlertUndetailed { get; private set; } = Undetailed.Any;
    /// Writes its text, with the names as they are by then.
    public Func<string>? AlertWords { get; private set; }
    /// The same for what is said last in the strip and beside the button for updates.
    public Func<string>? MessageWords => words;
    public Func<string>? UpdateWords => updateWords;

    private const int MostWithheld = 20;
    /// What notifications left out since the last click on one, oldest first. Only in memory, as it can name a conversation. Each is written when it is shown,
    /// with the names of accounts as they are then.
    private readonly List<(DateTimeOffset At, string Title, Func<string> Text)> withheld = [];
    private int dropped;
    /// What wrote the strip after the last such click, and the problem at its top.
    private (Func<string>? All, Func<string>? Problem) lastSaid;

    /// While details are hidden, all notifications look alike, and Windows doesn't say which one was clicked. So each is remembered until then.
    /// Without words of its own, a text with a name in it can't be written anew.
    public void Withhold(string title, string text, Func<string>? words = null)
    {
        // The update itself is told of again anyway.
        if (OfferedIn(title) is null) newsSince ??= now();
        withheld.Add((now(), title, words ?? Kept(text, Phrase.Of("This names an account, and names are hidden now."))));
        if (withheld.Count > MostWithheld) { withheld.RemoveAt(0); dropped++; }
    }
    private static Func<string> Kept(string text, string instead) => () => HiddenNames.Said(text, instead);

    /// After a click on such a notification has led to its page: all that was left out, the newest first.
    public void SayWithheld()
    {
        if (withheld.Count == 0) return;
        var (news, more, at) = (withheld.AsEnumerable().Reverse().ToList(), dropped, now());
        withheld.Clear();
        newsSince = null;
        dropped = 0;
        // The click led to the page of the newest, where some have a place of their own.
        var there = news[0].Text() is var newest && (newest == UpdateStatus || newest == RefreshState || ShowsList && newest == ClaudeUpdates.Text) ? newest : "";
        if (there.Length > 0) news.RemoveAll(n => n.Text() == there);
        // A problem that nobody has dismissed stays above the news.
        var problem = !MessageIsError || Message.Length == 0 ? null : words is not null && words == lastSaid.All ? lastSaid.Problem : words ?? Kept(Message, Phrase.Of("There was a problem."));
        var added = news.Where(n => n.Text() != problem?.Invoke()).ToList();
        MessageIsError = problem is not null;
        if (more > 0 || added.Any(n => n.Text() != Message))
        {
            words = () => string.Join("\n", added.Select(Line).Prepend(problem?.Invoke() ?? "").Append(more == 0 ? "" : Phrase.Count(more, $"1 more came before these.", $"{Wording.Plain(more):count} more came before these.")).Where(l => l.Length > 0));
            Message = words();
            lastSaid = (words, problem);
        }
        WithheldShown?.Invoke(there, news.Count > 0);

        string Line((DateTimeOffset At, string Title, Func<string> Text) its) => $"{Wording.Capital(Wording.At(its.At, at))}: "
            + (its.Text() is var text && its.Title == Undetailed.Title ? text : text.Contains('\n') ? $"{its.Title}\n{text}" : $"{its.Title}. {text}");
    }
    /// The text that stands in a place of its own, and whether there is something in the strip. For a screen reader.
    public event Action<string, bool>? WithheldShown;

    /// What is there already stays, until it is cleared or too old.
    public bool KeepNotices { get => Settings.KeepNotices; set { NoticesProblem = ""; Choose(() => Settings.KeepNotices = value); } }
    /// Why the last one isn't in the list, beside the choice.
    public string NoticesProblem { get; private set { field = value; Changed(nameof(NoticesProblem)); } } = "";
    private static string NotAdded => Phrase.Of("The last notification couldn’t be added to the list.");
    public event Action? NoticesChanged;

    public Task<(IReadOnlyList<PastNotice> Notices, bool Whole, IReadOnlyList<Guid> LeftOut)> LoadNoticesAsync() { var at = now(); return InTurn(() => backend.LoadNotices(at)); }
    public async Task RemoveNoticesAsync(IReadOnlySet<Guid> ids)
    {
        await InTurn(() => { backend.RemoveNotices(ids); return true; });
        foreach (var id in ids) sessions.Remove(id);
        NoticesProblem = "";
        ShowNotices();
    }
    /// A list on screen that can't be read again undoes nothing of what was saved or deleted.
    private void ShowNotices() { try { NoticesChanged?.Invoke(); } catch (Exception e) when (e is not OutOfMemoryException) { } }

    /// Off the window's thread, as another program can hold the file for seconds. In order, so that one that is still being saved isn't missing or comes back.
    private async Task<T> InTurn<T>(Func<T> action)
    {
        var (result, problem) = (default(T), (Exception?)null);
        Save(() => { try { result = action(); } catch (Exception e) { problem = e; } });
        await saving;
        if (problem is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(problem);
        return result!;
    }

    /// The sessions that notifications since the start were about. Never saved, as they name the conversation.
    private readonly Dictionary<Guid, Agent> sessions = [];
    public bool KnowsSession(PastNotice notice) => sessions.ContainsKey(notice.Id);
    /// The session as it is now, or null when it isn't open any more. Its numbers of then can belong to another program by now.
    public async Task<Agent?> SessionOfAsync(PastNotice notice)
    {
        var (was, accounts) = (sessions[notice.Id], Counted);
        var open = await Task.Run(() => backend.Agents(accounts, quitting.Token));
        return open.FirstOrDefault(a => a.Key == was.Key && a.Process == was.Process && (a.Started is null || was.Started is null || a.Started == was.Started));
    }

    private void Remember(PastNotice notice) => Remember(() => [notice]);
    /// The notification itself matters more than the list of them, so nothing here may fail or keep it waiting.
    private void Remember(Func<IReadOnlyList<PastNotice>> which) { if (Settings.KeepNotices) _ = RememberAsync(which); }
    private async Task RememberAsync(Func<IReadOnlyList<PastNotice>> which)
    {
        try
        {
            var (notices, at) = (which(), now());
            if (notices.Count == 0) return;
            await InTurn(() => { backend.AddNotices(notices, at); return true; });
            NoticesProblem = "";
        }
        catch (Exception e) when (e is not OutOfMemoryException) { NoticesProblem = Problem.Describe(e, NotAdded); return; }
        ShowNotices();
    }

    /// The text begins with the name of the account, which isn't saved.
    private static PastNotice Past(HeldNotice notice, LimitEvent what, AccountRow listed, string? held) =>
        new(Guid.NewGuid(), notice.At, NoticeKind.Limit, notice.Title, notice.Text.StartsWith(what.Account + ": ", StringComparison.Ordinal) ? notice.Text[(what.Account.Length + 2)..] : notice.Text)
        {
            Held = held, App = Providers.Key(what.App), Account = PastNotices.MarkOf(listed.Account), Limit = what.Limit.Length > 0 ? what.Limit : null, About = notice.About == Place.Usage ? NoticeAbout.Usage : null,
            Times = notice.Times is { Count: > 0 } times ? times.Select(t => new NoticeTime(t.Kind.ToString(), t.At)).ToList() : null,
        };

    /// The row of the account that a notification was about. Null with IsKnown is the usual account of an app that has no row, as only its command is used.
    public (AccountRow? Row, bool IsKnown) AccountOf(PastNotice notice) => AllRows.FirstOrDefault(r => PastNotices.MarkOf(r.Account) == notice.Account) is { } row ? (row, true)
        : (null, withoutRow.Any(a => PastNotices.MarkOf(a) == notice.Account));

    /// Whether to show now what the sessions of agents did. All of them are muted, or none is. The title says only that one waits or has finished, and is all that is saved.
    public bool MayTell(string title, string text, IReadOnlyList<Agent> agents)
    {
        var muted = Mutes(agents[0].Home.Provider);
        var held = !muted && HoldsBack(title, text, keep: false, Place.Agents, agents[0].Home.Provider);
        var one = agents.Count == 1 ? agents[0] : null;
        var notice = new PastNotice(Guid.NewGuid(), now(), NoticeKind.Agent, title, "")
        {
            Held = muted ? HeldBy.Muted : held ? HeldBy.QuietHours : null, App = agents.All(a => a.Home.Provider == agents[0].Home.Provider) ? Providers.Key(agents[0].Home.Provider) : null,
            Account = one is null ? null : PastNotices.MarkOf(one.Home),
        };
        if (one is not null && Settings.KeepNotices) sessions[notice.Id] = one;
        Remember(notice);
        return !muted && !held;
    }

    /// While Claude is hidden, its group is too, so what came of an update stands over the list.
    public bool ShowsUpdateOnTop => ShowsList && !ShowsClaudeUpdate && ClaudeUpdates.Text.Length > 0;

    /// Whether to show now that an update closed Claude. Its text names accounts, so it isn't saved.
    public bool MayTellOfClaudeUpdate()
    {
        var muted = Mutes(Provider.Claude);
        Remember(new PastNotice(Guid.NewGuid(), now(), NoticeKind.ClaudeUpdate, Phrase.Of("Claude was updated"), Phrase.Of("It was closed for the update.")) { Held = muted ? HeldBy.Muted : null, App = Providers.Key(Provider.Claude) });
        return !muted;
    }
}
