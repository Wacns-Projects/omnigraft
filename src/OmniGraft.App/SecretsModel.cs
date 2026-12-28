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
        : hit.Folder.Length > 0 && ChatsModel.NameOf(hit.Folder) is { Length: > 0 } folder ? hit.IsLoose ? $"File in {folder}" : $"Conversation in {folder}" : hit.IsLoose ? "File without a conversation" : "Conversation without a title";
    /// Over the first one of the same secret.
    public override string Heading => IsFirst ? group.Heading : "";
    public override bool IsFirst => group.Rows[0] == this;
    public override bool IsLast => group.Rows[^1] == this;
    public string Detail => string.Join(" · ", Parts(ChatsModel.TitleOf(hit.Chat.Home)));
    /// Under the first one of a secret where the window has no room for it below the list.
    public string Advice => IsFirst && advises() ? group.Advice : "";
    public string Spoken => string.Join(", ", Parts(ChatsModel.TitleOf(hit.Chat.Home).Replace(":", "")).Prepend(Title).Prepend(group.Heading));
    public override string ToString() => Spoken;

    private IEnumerable<string> Parts(string account) => new[]
    {
        account, Capital(string.Join(", ", new[] { hit.Chat.Helper is not null ? "helper agent" : hit.Chat.Version.Length > 0 ? "another version" : "", Where }.Where(w => w.Length > 0))),
        ChatsModel.TimeOf(hit.At, now()), hit.Times > 1 ? $"{Numbers.Count(hit.Times)} times" : "",
    }.Where(p => p.Length > 0);

    /// “You” stays as it is written behind something else too.
    private string Where => hit.Aside.Length > 0 ? hit.Aside : ChatsModel.LabelOf(new(hit.Step, "", "", hit.Place), hit.Chat) is var label && hit.Step is StepKind.Reply ? label : label.ToLowerInvariant();
    private static string Capital(string text) => char.ToUpperInvariant(text[0]) + text[1..];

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
    public string Advice => $"First get a new one {(Kind.Maker.Length > 0 ? "from " + Kind.Maker : "where it comes from")}, and put it where the old one was used. Then have the old one withdrawn there. Deleting the conversation doesn’t make it safe again.";
    public string Heading => $"{Kind.Name}: {first.Shown}{(Rows.Count > 1 ? $" (in {Numbers.Count(Rows.Count)} conversations)" : "")}{(IsHarmless ? ", marked as harmless" : "")}";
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
    public string LookText => looking ? "S_top" : HasLooked ? "_Look again" : "_Look now";
    public double Percent => part * 100;
    public string Problem => problem();
    /// What came of marking one, beside the button.
    public string Answer => answer();

    private IEnumerable<SecretGroup> Shown => groups.Where(g => showsHarmless || !g.IsHarmless);
    private int Harmless => groups.Count(g => g.IsHarmless);
    public bool HasHarmless => Harmless > 0;
    public string HarmlessText => $"_Show those marked as harmless ({Numbers.Count(Harmless)})";
    public bool ShowsHarmless { get => showsHarmless; set { if (showsHarmless == value) return; showsHarmless = value; ShowRows(); } }

    public string Status
    {
        get
        {
            var open = groups.Where(g => !g.IsHarmless).ToList();
            var found = open.Count == 0 ? "Nothing found" : $"{(open.Count == 1 ? "1 key or password" : $"{Numbers.Count(open.Count)} keys and passwords")} found";
            var at = $"{Math.Floor(Math.Clamp(part, 0, 0.99) * 100):0}%";
            if (looking) return $"Looking: {at}. {found} so far.";
            if (!HasLooked) return "";
            if (stopped) return $"Stopped at {at}. {found} so far.";
            var missed = (gaps.Unread == 0 ? "" : gaps.Unread == 1 ? " 1 file or folder couldn’t be read to the end." : $" {Numbers.Count(gaps.Unread)} files or folders couldn’t be read to the end.")
                + (gaps.Links == 0 ? "" : gaps.Links == 1 ? " 1 link to another folder wasn’t followed." : $" {Numbers.Count(gaps.Links)} links to other folders weren’t followed.")
                + (missing() is { Length: > 0 } others ? " " + others : "");
            return open.Count > 0 ? $"{found}.{missed}"
                : count == 0 ? $"There are no conversations to look through.{missed}"
                : $"{found}{(HasHarmless ? " but what you marked as harmless" : "")}.{missed} There may still be some: only known kinds are found, and what looks like an example is left out.";
        }
    }

    /// What to do about the chosen one.
    public string Advice => Selected is { } row && !AdvisesInList ? row.Group.Advice : "";
    public bool AdvisesInList { get; set { if (field == value) return; field = value; WriteAgain(); } }
    public string OpenText => Selected?.Hit.IsLoose == true ? "Show _file" : "_Open conversation";
    public string OpenTip => Selected?.Hit.IsLoose == true ? "Show the file in its folder (Enter)" : "Read the conversation at this place, as it is saved (Enter)";
    public string OpenName => Selected?.Hit.IsLoose == true ? "Show the file in its folder" : "Open the conversation at this place";
    public string MarkText => Selected?.Group.IsHarmless == true ? "Not _harmless after all" : "Mark as _harmless";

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
            catch (GraftException e) { marks = SecretMarks.New(); problem = () => App.Problem.Describe(e, "What you marked as harmless can’t be read, so everything is shown."); }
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
        catch (Exception e) { (stopped, problem) = (true, () => App.Problem.Describe(e, "The search couldn’t be finished.")); }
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
            answer = () => its ? showsHarmless ? "Marked. It is left out from now on." : "Marked, and left out from now on. The box above the list shows it again." : "It counts again.";
        }
        catch (Exception e) when (e is GraftException or System.IO.IOException or UnauthorizedAccessException) { answer = () => App.Problem.Describe(e, "That didn’t work."); }
        ShowRows();
    }

    /// For a file that belongs to no conversation.
    public void ShowFile(SecretRow row)
    {
        try { backend.ShowSecretFile(row.Hit.Chat.File); answer = () => ""; }
        catch (Exception e) when (e is GraftException or System.ComponentModel.Win32Exception) { answer = () => App.Problem.Describe(e, "The file can’t be shown."); }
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
