using System.Collections.ObjectModel;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A session that stopped in the middle of its work.</summary>
internal sealed class StoppedRow(StoppedSession its) : Observable
{
    private string shown = "";
    public StoppedSession Session { get; private set; } = its;
    public string Title { get; private set; } = "";
    public string Place { get; private set; } = "";
    public string Facts { get; private set; } = "";
    /// Why it can't be continued here, or "".
    public string Why { get; private set; } = "";
    /// What to know before it is opened: that it opens in another folder, what starts by itself in it later, and that it was opened before. Or "".
    public string Notes { get; private set; } = "";
    /// When OmniGraft opened it, while nothing new is in it since.
    public DateTimeOffset? OpenedAt { get; private set; }
    public bool IsFirst { get; private set; }
    public bool IsLast { get; private set; }
    /// With all that stands in the row, as nothing else in it is reached with the keyboard.
    public string Spoken => string.Join(". ", new[] { string.Join(Phrase.Comma, Title, Place.Replace(" · ", Phrase.Comma), Facts.Replace(" · ", Phrase.Comma)), Notes.TrimEnd('.'), Answer.TrimEnd('.') }.Where(p => p.Length > 0));
    /// For the button of a row without a box.
    public string HideHelp => string.Join(" ", new[] { Why, Answer }.Where(p => p.Length > 0));
    public string HideSpoken => Phrase.Of($"Don’t list: {Title}");
    /// It was opened, and stays for its answer until the list is opened again.
    public bool IsOver { get; private set; }
    /// It isn't found any more, and is only here for its answer.
    public bool IsGone { get; set { Set(ref field, value); Changed(nameof(CanChoose)); } }
    public bool CanChoose => !IsOver && !IsGone && Why.Length == 0;
    /// It has a box, also for a moment in which it is off.
    public bool HasBox => Why.Length == 0 && !IsOver;
    public bool HasNoBox => !HasBox;
    public bool CanHide => !IsOver && !IsGone;
    public bool IsChosen { get; set { Set(ref field, value); Chosen?.Invoke(); } }
    public Action? Chosen { get; init; }
    /// What became of opening it.
    public string Answer { get; private set; } = "";
    /// As it came, so that a name in it can be hidden, and shown again, at any time.
    private string answer = "";
    public bool HasFailed { get; private set; }

    public void Say(string answer, bool isOver, bool hasFailed = false)
    {
        (this.answer, IsOver, HasFailed) = (answer, isOver, hasFailed);
        Answer = Worded();
        foreach (var name in new[] { nameof(Answer), nameof(Spoken), nameof(HideHelp), nameof(CanChoose), nameof(CanHide), nameof(HasBox), nameof(HasNoBox) }) Changed(name);
    }
    private string Worded() => HiddenNames.Said(answer, HasFailed ? Phrase.Of("It wasn’t opened.") : Phrase.Of("Opened in a terminal. Write to it to go on."));

    public void Show(StoppedSession its, bool isFirst, bool isLast, DateTimeOffset now, string room, DateTimeOffset? openedAt)
    {
        (Session, IsFirst, IsLast, OpenedAt, Answer) = (its, isFirst, isLast, openedAt, Worded());
        Notes = string.Join(" ", new[]
        {
            its.MovedTo.Length > 0 ? Phrase.Of($"Its folder is gone, so it opens in {HiddenNames.Folder(its.MovedTo)}.") : "", its.Later,
            openedAt is { } at && !IsOver ? Phrase.Of($"OmniGraft opened it {Wording.At(at, now)}, and nothing new is in it since. It may still be open there.") : "",
        }.Where(p => p.Length > 0));
        Why = HiddenNames.Said(its.WhyNot, Phrase.Of("It can’t be continued from here."));
        Title = its.Chat.Title is { Length: > 0 } title ? ChatModel.OneLine(HiddenNames.Own(title), 120) : Phrase.Of("Without a title");
        Place = string.Join(" · ", new[] { ChatsModel.TitleOf(its.Chat.Home), ChatsModel.NameOf(its.Chat.Project) }.Where(p => p.Length > 0));
        Facts = string.Join(" · ", new[]
        {
            its.Kind == StopKind.AtLimit ? Phrase.Of($"Stopped at a limit, {Wording.At(its.At, now)}") : Phrase.Of($"Cut off at work, {Wording.At(its.At, now)}"), room,
            its.Cache is { } cache && cache.IsKept(now) ? Phrase.Of($"its cached text runs out {Wording.In(cache.Until, now)}") : "",
        }.Where(p => p.Length > 0));
        var next = string.Join("\n", Title, Place, Facts, Why, Notes, Answer, isFirst, isLast);
        if (next == shown) return;
        shown = next;
        Changed("");
    }
}

/// <summary>Sessions that were cut off or stopped at a limit, and continuing those the person chooses. It follows the looks of the page Agents. Used from the UI thread only.</summary>
internal sealed class StoppedModel(IBackend backend, Func<IReadOnlyList<Account>> accounts, Func<DateTimeOffset> now) : Observable
{
    /// Reading the records is more work than asking which sessions are open, so it is done less often.
    internal static readonly TimeSpan LooksAgain = TimeSpan.FromMinutes(1);
    /// These apps can write a line of their own when they open a session that was cut off. That isn't yet a new stop.
    internal static readonly TimeSpan Opens = TimeSpan.FromMinutes(2);

    private IReadOnlyList<StoppedSession> last = [];
    private readonly List<StoppedRow> all = [];
    private DateTimeOffset? lookedAt;
    private HashSet<string> open = [];
    private bool isLooking;

    /// Whether its account has room again, in words, or "" when that isn't known.
    public Func<StoppedSession, string> RoomOf { get; init; } = _ => "";
    /// When conversations were opened in a terminal, by key. All windows share it.
    public Dictionary<string, DateTimeOffset> Resumed { get; init; } = [];
    /// Asks the person before one is opened again.
    public Func<string, bool> Confirm { get; set; } = _ => false;
    public ObservableCollection<StoppedRow> Rows { get; } = [];
    public bool IsEmpty => all.Count == 0;
    public bool HasRows => all.Count > 0;
    /// Without those that OmniGraft opened already.
    private int Waiting => last.Count(s => OpenedAt(s) is null);
    /// Whether the list has anything, so that those can still be reached.
    public bool HasStopped => last.Count > 0;
    /// Enough that choosing all of them at once saves something.
    public bool HasSeveral => Rows.Count(r => r is { CanChoose: true, OpenedAt: null }) > 1;
    /// The line on the page, or "" when there is none.
    public string Line { get; private set => Set(ref field, value); } = "";
    /// For a page without room for the line.
    public string ShortButton => Waiting == 0 ? Phrase.Of("_Stopped sessions…") : Phrase.Count(Waiting, $"_Continue 1 stopped session…", $"_Continue {Numbers.Count(Waiting):count} stopped sessions…");
    public string ShortLine => ShortButton.Replace("_", "");
    public bool IsBusy { get; private set { Set(ref field, value); Changed(nameof(CanContinue)); Changed(nameof(CanChoose)); } }
    public bool CanChoose => !IsBusy;
    private List<StoppedRow> Chosen => [.. Rows.Where(r => r is { IsChosen: true, CanChoose: true })];
    public bool CanContinue => !IsBusy && Chosen.Count > 0;
    public string ContinueText => Chosen.Count > 1 ? Phrase.Count(Chosen.Count, $"_Continue 1 session", $"_Continue {Numbers.Count(Chosen.Count):count} sessions") : Phrase.Of("_Continue");

    /// With every look at the open sessions. It looks itself once a minute, and at once when one of those has ended.
    public Task FollowAsync(IReadOnlyList<Agent> agents, CancellationToken cancel)
    {
        var keys = agents.Select(a => a.Key).ToHashSet();
        var hasEnded = !open.IsSubsetOf(keys);
        open = keys;
        return hasEnded || lookedAt is not { } at || now() - at >= LooksAgain || now() < at ? LookAsync(cancel) : Task.CompletedTask;
    }

    public async Task LookAsync(CancellationToken cancel = default)
    {
        if (isLooking || IsBusy) return;
        (isLooking, lookedAt) = (true, now());
        try
        {
            var from = accounts();
            var found = await Task.Run(() => backend.StoppedSessions(from, cancel), cancel);
            if (!cancel.IsCancellationRequested) Show(found);
        }
        // What is shown stays, and the next look can go well.
        catch (Exception e) when (e is not OutOfMemoryException) { }
        finally { isLooking = false; }
    }

    /// When it was opened from here or from its conversation, as long as nothing new is in its record. A tool that waits with a question of its own doesn't say yet what it has open.
    private DateTimeOffset? OpenedAt(StoppedSession its) => Resumed.TryGetValue(its.Chat.Key, out var at) && its.At <= at + (its.Kind == StopKind.CutOff && its.Chat.Home.Provider != Provider.Claude ? Opens : TimeSpan.Zero) ? at : null;

    private void Show(IReadOnlyList<StoppedSession> found)
    {
        // Those being opened stay where they are until their answer is there.
        if (IsBusy) return;
        last = found;
        foreach (var row in all) row.IsGone = last.All(s => s.Mark != row.Session.Mark);
        all.RemoveAll(r => r is { IsGone: true, Answer: "" });
        foreach (var its in last.Where(s => all.All(r => r.Session.Mark != s.Mark))) all.Add(new(its) { Chosen = Count });
        all.Sort((a, b) => b.Session.At.CompareTo(a.Session.At) is not 0 and var order ? order : string.CompareOrdinal(a.Session.Mark, b.Session.Mark));
        for (var i = Rows.Count - 1; i >= 0; i--) if (!all.Contains(Rows[i])) Rows.RemoveAt(i);
        for (var i = 0; i < all.Count; i++)
        {
            if (Rows.IndexOf(all[i]) is var at && at < 0) Rows.Insert(i, all[i]); else if (at != i) Rows.Move(at, i);
            var its = last.FirstOrDefault(s => s.Mark == all[i].Session.Mark) ?? all[i].Session;
            ShowRow(i, its);
        }
        Line = Waiting > 0 ? Phrase.Count(Waiting, $"1 session stopped in the middle of its work.", $"{Numbers.Count(Waiting):count} sessions stopped in the middle of their work.")
            : last.Count > 0 ? Phrase.Count(last.Count, $"1 stopped session was opened already.", $"{Numbers.Count(last.Count):count} stopped sessions were opened already.") : "";
        foreach (var name in new[] { nameof(IsEmpty), nameof(HasRows), nameof(HasStopped), nameof(HasSeveral), nameof(ShortLine) }) Changed(name);
        Count();
    }

    private void ShowRow(int at, StoppedSession its) => all[at].Show(its, at == 0, at == all.Count - 1, now(), its.Kind == StopKind.AtLimit ? RoomOf(its) : "", OpenedAt(its));

    public string ContinueSpoken => ContinueText.Replace("_", "");

    private void Count() { Changed(nameof(CanContinue)); Changed(nameof(ContinueText)); Changed(nameof(ContinueSpoken)); }

    /// The names were hidden, or can be seen again, or there is another clock.
    public void Rewrite()
    {
        if (!IsBusy) Show(last);
        // The list stays as it is until the answers are there.
        else for (var i = 0; i < all.Count; i++) ShowRow(i, all[i].Session);
    }
    /// The list is opened anew, with nothing chosen.
    public void Forget()
    {
        all.RemoveAll(r => r.IsGone);
        foreach (var row in all) { row.Say("", isOver: false); row.IsChosen = false; }
        Show(last);
    }

    public void ChooseAll()
    {
        if (IsBusy) return;
        foreach (var row in Rows.Where(r => r is { CanChoose: true, OpenedAt: null }).ToList()) row.IsChosen = true;
    }

    /// Opens each chosen one in a terminal of its own, and hands back what to say about all of them.
    public async Task<string> ContinueAsync()
    {
        var chosen = Chosen;
        if (IsBusy || chosen.Count == 0) return "";
        // Also one that was opened from its conversation a moment ago.
        var again = chosen.Where(r => OpenedAt(r.Session) is not null).ToList();
        if (again.Count > 0)
        {
            var known = again.Count == 1 ? Phrase.Of($"OmniGraft opened “{again[0].Title}” already, and nothing new is in it since.")
                : Phrase.Count(again.Count, $"OmniGraft opened 1 of these already, and nothing new is in it since.", $"OmniGraft opened {Numbers.Count(again.Count):count} of these already, and nothing new is in them since.");
            var first = Phrase.Of("Look for the terminal first: if a session goes on in two places at once, parts of it can be lost.");
            if (!Confirm($"{known} {first}\n\n{Phrase.Of(again.Count == 1 ? "Open it again?" : "Open them again?")}")) return "";
        }
        IsBusy = true;
        foreach (var row in chosen) row.Say(Phrase.Of("Opening…"), isOver: false);
        IReadOnlyList<string> said = [];
        try
        {
            var (sessions, from) = (chosen.Select(r => r.Session).ToList(), accounts());
            if (sessions.Count > 0) said = await Task.Run(() => backend.ContinueStopped(sessions, from));
        }
        catch (Exception e) when (e is not OutOfMemoryException) { said = [.. chosen.Select(_ => Problem.Describe(e, Phrase.Of("The terminal couldn’t be opened.")))]; }
        finally { IsBusy = false; }
        var opened = 0;
        foreach (var (row, why) in chosen.Zip(said))
        {
            if (why.Length == 0) { opened++; Resumed[row.Session.Chat.Key] = now(); }
            row.Say(why.Length > 0 ? why : row.Session.MovedTo is { Length: > 0 } folder ? Phrase.Of($"Opened in a terminal, in {folder}. Write to it to go on.") : Phrase.Of("Opened in a terminal. Write to it to go on."), isOver: why.Length == 0, hasFailed: why.Length > 0);
        }
        foreach (var row in chosen) row.IsChosen = false;
        Show(last);
        // What changed since then stands in the row, so that it can be chosen again knowing that.
        if (opened < chosen.Count) await LookAsync();
        return opened == chosen.Count ? Phrase.Count(opened, $"Opened in a terminal.", $"{Numbers.Count(opened):count} were opened, each in a terminal.", "conversations") : Phrase.Count(opened, $"1 of {Numbers.Count(chosen.Count)} were opened.", $"{Numbers.Count(opened):count} of {Numbers.Count(chosen.Count)} were opened.");
    }

    /// Off the list until it stops again. Nothing happens to the conversation.
    public async Task HideAsync(StoppedRow row)
    {
        if (IsBusy || !row.CanHide) return;
        try { await Task.Run(() => backend.HideStopped(row.Session)); }
        catch (Exception e) when (e is not OutOfMemoryException) { row.Say(Problem.Describe(e, Phrase.Of("It couldn’t be taken off the list.")), isOver: false); return; }
        all.Remove(row);
        Show([.. last.Where(s => s.Mark != row.Session.Mark)]);
    }
}
