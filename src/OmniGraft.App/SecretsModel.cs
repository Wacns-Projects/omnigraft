using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>What there is to look through. Unreadable is how many couldn't be listed and won't be come upon by the search itself, and Missing says which accounts have none here, with their names as they may be shown now.</summary>
internal sealed record AllChats(IReadOnlyList<Chat> Chats, int Unreadable, Func<string> Missing)
{
    /// The accounts whose folders are there, also those without a conversation in the list.
    public IReadOnlyList<Account> Homes { get; init; } = [];
}

/// <summary>A conversation that has a secret in it. It never knows the secret itself.</summary>
internal sealed class SecretRow(SecretHit hit, SecretGroup group, Func<DateTimeOffset> now, Func<bool> advises) : TalkRow
{
    public SecretHit Hit => hit;
    public SecretGroup Group => group;
    public string Title => ChatModel.OneLine(HiddenNames.Own(hit.Title), 300) is { Length: > 0 } title ? title
        : hit.Folder.Length > 0 && ChatsModel.NameOf(hit.Folder) is { Length: > 0 } folder ? hit.IsLoose ? Phrase.Of($"File in {folder}") : Phrase.Of($"Conversation in {folder}") : Phrase.Of(hit.IsLoose ? "File without a conversation" : "Conversation without a title");
    /// Over the first one of the same secret.
    public override string Heading => IsFirst ? group.Heading : "";
    public override bool IsFirst => group.Rows[0] == this;
    public override bool IsLast => group.Rows[^1] == this;
    public string Detail => string.Join(" · ", Parts(ChatsModel.TitleOf(hit.Chat.Home)));
    /// Under the first one of a secret where the window has no room for it below the list.
    public string Advice => IsFirst && advises() ? group.Advice : "";
    public string Spoken => string.Join(Phrase.Comma, Parts(ChatsModel.TitleOf(hit.Chat.Home).Replace(":", "")).Prepend(Title).Prepend(group.Heading));
    public override string ToString() => Spoken;

    private IEnumerable<string> Parts(string account) => new[]
    {
        account, hit.Chat.Helper is not null ? Phrase.Of($"Helper agent, {Where(isFirst: false)}") : hit.Chat.Version.Length > 0 ? Phrase.Of($"Another version, {Where(isFirst: false)}") : Where(isFirst: true),
        ChatsModel.TimeOf(hit.At, now()), hit.Times > 1 ? Phrase.Count(hit.Times, $"1 time", $"{Numbers.Count(hit.Times):count} times") : "",
    }.Where(p => p.Length > 0);

    /// With another beginning behind something else, where a language needs that. The name of an app stays as it is written.
    private string Where(bool isFirst) => hit.Aside.Length > 0 ? hit.SaysAside(isFirst) : hit.Step switch
    {
        StepKind.Prompt => Phrase.Of(isFirst ? "You" : "you", "where it was found"),
        StepKind.Reply => Providers.Label(hit.Chat.Home.Provider),
        StepKind.Thinking => Phrase.Of(isFirst ? "Thinking" : "thinking", "where it was found"),
        StepKind.Command => Phrase.Of(isFirst ? "Command" : "command", "where it was found"),
        StepKind.Result => Phrase.Of(isFirst ? "Output" : "output", "where it was found"),
        StepKind.Change => Phrase.Of(isFirst ? "File change" : "file change", "where it was found"),
        StepKind.Picture => Phrase.Of(isFirst ? "Picture" : "picture", "where it was found"),
        _ => Phrase.Of(isFirst ? "Note" : "note", "where it was found"),
    };

    public void WriteAgain() => Changed("");
}

/// <summary>One secret, in every conversation that has it.</summary>
internal sealed class SecretGroup(SecretHit first)
{
    public string Mark => first.Mark;
    public SecretKind Kind => first.Kind;
    public bool IsHarmless { get; set; }
    public List<SecretRow> Rows { get; } = [];
    /// What to do about it, in this order.
    public string Advice => (Kind.Key == "vault" ? Phrase.Of("First get a new one from whoever runs that Vault, and put it where the old one was used.")
        : Kind.Company.Length > 0 ? Phrase.Of($"First get a new one from {Kind.Company}, and put it where the old one was used.") : Phrase.Of("First get a new one where it comes from, and put it where the old one was used."))
        + " " + Phrase.Of("Then have the old one withdrawn there. Deleting the conversation doesn’t make it safe again.");
    public string Heading
    {
        get
        {
            var its = $"{Kind.Name}: {first.Shown}";
            if (Rows.Count > 1) its = Phrase.Count(Rows.Count, $"{its} (in 1 conversation)", $"{its} (in {Numbers.Count(Rows.Count):count} conversations)");
            return IsHarmless ? Phrase.Of($"{its}, marked as harmless") : its;
        }
    }
}

/// <summary>Looks for keys and passwords in the conversations when asked, and forgets what it found when its window closes. Used from the UI thread only.</summary>
internal sealed class SecretsModel(IBackend backend, Func<Task<AllChats>> list, Func<DateTimeOffset> now, CancellationToken quitting) : Observable
{
    private static readonly TimeSpan SaysEvery = TimeSpan.FromSeconds(5);

    private readonly CancellationTokenSource closed = CancellationTokenSource.CreateLinkedTokenSource(quitting);
    /// In the order they were found, which is about the newest first, so that nothing moves under the mouse.
    private readonly List<SecretGroup> groups = [];
    private CancellationTokenSource? asked;
    /// The one that was chosen for the person, until they choose.
    private SecretRow? offered;
    private SecretMarks marks = SecretMarks.New();
    private bool looking, stopped, showsHarmless;
    private double part;
    private int count;
    private SecretGaps gaps;
    private Func<string> problem = () => "", answer = () => "", missing = () => "";

    /// Something to read out: how far it is, or what came of it.
    public event Action? Told;

    public ObservableCollection<SecretRow> Rows { get; } = [];
    public SecretRow? Selected { get; set { if (field == value) return; field = value; Changed(""); } }
    public bool HasRows => Rows.Count > 0;
    public bool HasLooked { get; private set; }
    public bool IsLooking => looking;
    public string LookText => Phrase.Of(looking ? "S_top" : HasLooked ? "_Look again" : "_Look now");
    public double Percent => part * 100;
    public string Problem => problem();
    /// What came of marking one, beside the button.
    public string Answer => answer();

    private IEnumerable<SecretGroup> Shown => groups.Where(g => showsHarmless || !g.IsHarmless);
    private int Harmless => groups.Count(g => g.IsHarmless);
    public bool HasHarmless => Harmless > 0;
    public string HarmlessText => Phrase.Of($"_Show those marked as harmless ({Numbers.Count(Harmless)})");
    public bool ShowsHarmless { get => showsHarmless; set { if (showsHarmless == value) return; showsHarmless = value; ShowRows(); } }

    public string Status
    {
        get
        {
            var open = groups.Where(g => !g.IsHarmless).ToList();
            var soFar = open.Count == 0 ? Phrase.Of("Nothing found so far.") : Phrase.Count(open.Count, $"1 key or password found so far.", $"{Numbers.Count(open.Count):count} keys and passwords found so far.");
            var at = $"{Math.Floor(Math.Clamp(part, 0, 0.99) * 100):0}%";
            if (looking) return $"{Phrase.Of($"Looking: {at}.")} {soFar}";
            if (!HasLooked) return "";
            if (stopped) return $"{Phrase.Of($"Stopped at {at}.")} {soFar}";
            return string.Join(" ", new[]
            {
                open.Count > 0 ? Phrase.Count(open.Count, $"1 key or password found.", $"{Numbers.Count(open.Count):count} keys and passwords found.")
                    : count == 0 ? Phrase.Of("There are no conversations to look through.") : Phrase.Of(HasHarmless ? "Nothing found but what you marked as harmless." : "Nothing found."),
                gaps.Unread == 0 ? "" : Phrase.Count(gaps.Unread, $"1 file or folder couldn’t be read to the end.", $"{Numbers.Count(gaps.Unread):count} files or folders couldn’t be read to the end."),
                gaps.Links == 0 ? "" : Phrase.Count(gaps.Links, $"1 link to another folder wasn’t followed.", $"{Numbers.Count(gaps.Links):count} links to other folders weren’t followed."),
                missing(),
                open.Count == 0 && count > 0 ? Phrase.Of("There may still be some: only known kinds are found, and what looks like an example is left out.") : "",
            }.Where(t => t.Length > 0));
        }
    }

    /// What to do about the chosen one.
    public string Advice => Selected is { } row && !AdvisesInList ? row.Group.Advice : "";
    public bool AdvisesInList { get; set { if (field == value) return; field = value; WriteAgain(); } }
    public string OpenText => Phrase.Of(Selected?.Hit.IsLoose == true ? "Show _file" : "_Open conversation");
    public string OpenTip => Phrase.Of(Selected?.Hit.IsLoose == true ? "Show the file in its folder (Enter)" : "Read the conversation at this place, as it is saved (Enter)");
    public string OpenName => Phrase.Of(Selected?.Hit.IsLoose == true ? "Show the file in its folder" : "Open the conversation at this place");
    public string MarkText => Phrase.Of(Selected?.Group.IsHarmless == true ? "Not _harmless after all" : "Mark as _harmless");

    /// Begins, or stops what is going on.
    public Task LookOrStopAsync()
    {
        if (!looking) return LookAsync();
        asked?.Cancel();
        return Task.CompletedTask;
    }

    public async Task LookAsync()
    {
        if (looking || closed.IsCancellationRequested) return;
        using var mine = CancellationTokenSource.CreateLinkedTokenSource(closed.Token);
        asked = mine;
        (looking, HasLooked, stopped, part, gaps, count) = (true, true, false, 0, default, 0);
        (problem, answer, missing) = (() => "", () => "", () => "");
        groups.Clear();
        ShowRows();
        Told?.Invoke();
        var (cancel, found, progress) = (mine.Token, new ConcurrentQueue<IReadOnlyList<SecretHit>>(), new Share());
        void Take()
        {
            while (found.TryDequeue(out var hits)) foreach (var hit in hits) Add(hit);
            part = progress.Value;
            Changed("");
        }
        try
        {
            var all = await list().WaitAsync(cancel);
            var chats = all.Chats;
            (count, missing) = (chats.Count, all.Missing);
            // Everything is shown then, and marking says what is wrong.
            try { marks = await Task.Run(backend.SecretMarks, cancel); }
            catch (GraftException e) { marks = SecretMarks.New(); problem = () => App.Problem.Describe(e, Phrase.Of("What you marked as harmless can’t be read, so everything is shown.")); }
            var work = Task.Run(() => backend.FindSecrets(all.Homes, chats, marks, found.Enqueue, progress, cancel), cancel);
            var said = now();
            while (!work.IsCompleted)
            {
                await Task.WhenAny(work, Task.Delay(100, cancel));
                if (cancel.IsCancellationRequested) break;
                Take();
                if (now() - said < SaysEvery || work.IsCompleted) continue;
                said = now();
                Told?.Invoke();
            }
            gaps = await work + all.Unreadable;
        }
        catch (Exception) when (cancel.IsCancellationRequested) { stopped = true; }
        catch (Exception e) { (stopped, problem) = (true, () => App.Problem.Describe(e, Phrase.Of("The search couldn’t be finished."))); }
        (asked, looking) = (null, false);
        if (closed.IsCancellationRequested) return;
        Take();
        Told?.Invoke();
    }

    private void Add(SecretHit hit)
    {
        var group = groups.Find(g => g.Mark == hit.Mark);
        if (group is null) groups.Add(group = new(hit) { IsHarmless = marks.Harmless.Contains(hit.Mark) });
        var row = new SecretRow(hit, group, now, () => AdvisesInList);
        // The newest first among those of the same secret.
        var at = group.Rows.TakeWhile(r => r.Hit.At >= hit.At).Count();
        var isShown = showsHarmless || !group.IsHarmless;
        var first = isShown && group.Rows.Count > 0 ? Rows.IndexOf(group.Rows[0]) : Rows.Count;
        group.Rows.Insert(at, row);
        if (!isShown) return;
        Rows.Insert(first + at, row);
        foreach (var other in group.Rows) other.WriteAgain();
        // It stays with the first one, unless the person chose.
        if (Selected is null || Selected == offered) Selected = offered = Rows[0];
    }

    /// The person knows that this one can't do any harm, such as one of an exercise. Or they were wrong about that.
    public void MarkOrUnmark()
    {
        if (Selected?.Group is not { } group) return;
        try
        {
            marks = backend.MarkSecret(marks, group.Mark, !group.IsHarmless);
            group.IsHarmless = !group.IsHarmless;
            var its = group.IsHarmless;
            answer = () => Phrase.Of(!its ? "It counts again." : showsHarmless ? "Marked. It is left out from now on." : "Marked, and left out from now on. The box above the list shows it again.");
        }
        catch (Exception e) when (e is GraftException or System.IO.IOException or UnauthorizedAccessException) { answer = () => App.Problem.Describe(e, Phrase.Of("That didn’t work.")); }
        ShowRows();
    }

    /// For a file that belongs to no conversation.
    public void ShowFile(SecretRow row)
    {
        try { backend.ShowSecretFile(row.Hit.Chat.File); answer = () => ""; }
        catch (Exception e) when (e is GraftException or System.ComponentModel.Win32Exception) { answer = () => App.Problem.Describe(e, Phrase.Of("The file can’t be shown.")); }
        Changed("");
    }

    private void ShowRows()
    {
        var (chosen, at) = (Selected, Selected is null ? -1 : Rows.IndexOf(Selected));
        Rows.Clear();
        foreach (var row in Shown.SelectMany(g => g.Rows)) { Rows.Add(row); row.WriteAgain(); }
        Selected = chosen is not null && Rows.Contains(chosen) ? chosen : Rows.Count > 0 ? Rows[Math.Clamp(at, 0, Rows.Count - 1)] : null;
        Changed("");
    }

    /// Names were hidden or shown, or another clock was chosen.
    public void WriteAgain() { foreach (var row in Rows) row.WriteAgain(); Changed(""); }

    public void Close()
    {
        closed.Cancel();
        groups.Clear();
        Rows.Clear();
    }

    private sealed class Share : IProgress<double>
    {
        private double part;
        public double Value => Volatile.Read(ref part);
        public void Report(double value) => Volatile.Write(ref part, value);
    }
}
