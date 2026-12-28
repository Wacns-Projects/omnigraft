using System.Collections.Concurrent;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A file in the list. What became of it comes later.</summary>
internal sealed class MadeRow(MadeFile file, string heading, Func<string> time, bool isFirst, bool isLast) : TalkRow
{
    public MadeFile File => file;
    public MadeLook? Look { get; private set; }
    public string Name { get; } = HiddenNames.Folder(file.Name);
    /// Over the first one of a folder, otherwise "".
    public override string Heading => heading;
    public override bool IsFirst => isFirst;
    public override bool IsLast => isLast;

    private string State => Look?.State switch
    {
        null => Phrase.Of("Looking…"),
        MadeState.Same => Phrase.Of("Not changed since"),
        MadeState.Changed => Phrase.Of("Changed since"),
        MadeState.There => Phrase.Of("Still there"),
        MadeState.Gone => Phrase.Of("Not there"),
        MadeState.NoDrive => Phrase.Of("Its drive isn’t connected"),
        MadeState.Network => Phrase.Of("On another computer, not looked at"),
        MadeState.LinuxOff => Phrase.Of("Linux isn’t running, not looked at"),
        MadeState.Closed => Phrase.Of("Windows doesn’t let OmniGraft look at it"),
        _ when file.IsClear => Phrase.Of("Not known, as a link leads there"),
        _ => Phrase.Of("Its path can’t be used"),
    };

    private IEnumerable<string> Parts => new[] { time(), State }.Where(p => p.Length > 0);
    public string Detail => string.Join(" · ", Parts);
    public string Spoken => string.Join(Phrase.Comma, new[] { Name, heading }.Where(p => p.Length > 0).Concat(Parts));
    public override string ToString() => Spoken;

    private bool MayBeThere => Look?.State is null or MadeState.Same or MadeState.Changed or MadeState.There or MadeState.Network;
    public bool CanOpen => file.OpensDirectly && MayBeThere;
    public bool CanShow => file.IsClear && (MayBeThere || Look!.State is MadeState.Gone or MadeState.Closed);

    /// The whole path of the chosen one. One that can't be used stands there as the record has it.
    public string Path { get; } = Phrase.Apart(HiddenNames.Folder(file.Path));
    /// Why something can't be done, or what happens first. "" when there is nothing to say.
    public string Why => Look?.State switch
    {
        _ when !file.IsClear => Phrase.Of("The conversation names this file in a way that isn’t complete or safe to use, so OmniGraft leaves it alone."),
        MadeState.Unclear => Phrase.Of("There is a link in its path that OmniGraft can’t follow for sure, so it leaves the file alone."),
        MadeState.Gone => Phrase.Of("The file isn’t there. It may have been moved, renamed or deleted, or the conversation comes from another PC. “Show in folder” shows the nearest folder that is left."),
        MadeState.NoDrive => Phrase.Of("Connect the drive, then choose “Look again”."),
        MadeState.LinuxOff => Phrase.Of("Start Linux, then choose “Look again”."),
        MadeState.Closed => Phrase.Of("The file may belong to another person on this PC."),
        MadeState.Network => Phrase.Of($"It is on {HiddenNames.Folder(Look!.Computer)}. OmniGraft connects to it only after you agree."),
        _ when !file.OpensDirectly => Phrase.Of("Only texts, pictures, PDF and Office files open from here. Others are only shown in their folder, as Windows could run them."),
        _ => "",
    };

    public void Show(MadeLook? look) { Look = look; Changed(""); }
    public void TimesChanged() => Changed("");
}

/// <summary>The files that one conversation wrote or changed. They are looked at while the list is open, and nothing is saved. Used from the UI thread only.</summary>
internal sealed class MadeFilesModel : Observable
{
    private readonly IBackend backend;
    private readonly DateTimeOffset now;
    private readonly bool hasHelpers, startsMidway, hasGaps;
    private readonly CancellationTokenSource closed = new();
    private IReadOnlySet<string> allowed = new HashSet<string>();
    private Task<bool> looking = Task.FromResult(false);
    private int folders;
    private bool isLookingAgain;

    public MadeFilesModel(IBackend backend, string title, IReadOnlyList<MadeFile> files, string project, bool hasHelpers, Func<DateTimeOffset> now, bool startsMidway = false, bool hasGaps = false)
    {
        (this.backend, Title, this.hasHelpers, this.startsMidway, this.hasGaps, this.now) = (backend, title, hasHelpers, startsMidway, hasGaps, now());
        var rows = new List<MadeRow>();
        foreach (var group in files.GroupBy(f => f.IsClear ? f.Folder : null, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key is null))
        {
            folders++;
            var its = group.ToList();
            for (var i = 0; i < its.Count; i++)
            {
                var file = its[i];
                rows.Add(new(file, i == 0 ? HeadingOf(group.Key, project) : "", () => file.Written is { } at ? ChatsModel.TimeOf(at, this.now) : "", i == 0, i == its.Count - 1));
            }
        }
        Rows = rows;
        selected = rows.FirstOrDefault();
    }

    /// Inside the project from its name on, as the rest is the same for all. Otherwise the whole folder.
    private static string HeadingOf(string? folder, string project)
    {
        if (folder is null) return Phrase.Of("Without a usable path");
        project = project.Replace('/', '\\').TrimEnd('\\');
        var isInside = project.LastIndexOf('\\') > 2 && (folder + '\\').StartsWith(project + '\\', StringComparison.OrdinalIgnoreCase);
        var shown = HiddenNames.Folder(folder);
        // Cut only after hiding, so that a name is known by all that stands before it.
        var before = HiddenNames.Folder(project);
        return Phrase.Apart(isInside && shown.StartsWith(before, StringComparison.OrdinalIgnoreCase) ? shown[(before.LastIndexOf('\\') + 1)..] : shown);
    }

    public string Title { get; }
    public IReadOnlyList<MadeRow> Rows { get; }
    private MadeRow? selected;
    public MadeRow? Selected { get => selected; set { Set(ref selected, value); Said = ""; Changed(""); } }

    public bool CanOpen => !IsBusy && Selected?.CanOpen == true;
    public bool CanShow => !IsBusy && Selected?.CanShow == true;
    public string Path => Selected?.Path ?? "";
    public string Why => Selected?.Why ?? "";
    private bool IsBusy { get; set; }
    /// How the last click ended.
    public string Said { get; private set => Set(ref field, value); } = "";

    public string Status
    {
        get
        {
            var done = Rows.Count(r => r.Look is not null);
            if (done < Rows.Count) return Phrase.Of($"Looked at {Numbers.Count(done)} of {Numbers.Count(Rows.Count)}.");
            var (gone, changed) = (Rows.Count(r => r.Look!.State == MadeState.Gone), Rows.Count(r => r.Look!.State == MadeState.Changed));
            return string.Join(" ", new[]
            {
                Phrase.Count(Rows.Count, $"1 file.", $"{Numbers.Count(Rows.Count):count} files."),
                changed > 0 ? Phrase.Of($"Changed since: {Numbers.Count(changed)}.") : "",
                gone > 0 ? Phrase.Of($"Not there: {Numbers.Count(gone)}.") : "",
            }.Where(t => t.Length > 0));
        }
    }

    public string Note => string.Join(" ", new[]
    {
        Phrase.Of("Files that a command made or changed can be missing here."),
        hasHelpers ? Phrase.Of("Those of helper agents are in their own conversations.") : "",
        startsMidway ? Phrase.Of("Those of the earlier part that wasn’t found are missing too.") : "",
        hasGaps ? Phrase.Of("A part of the conversation was too large to read, and its files can be missing too.") : "",
    }.Where(t => t.Length > 0));

    /// Another clock or form of numbers was chosen.
    public void TimesChanged() { foreach (var row in Rows) row.TimesChanged(); Changed(nameof(Status)); }

    public Task<bool> LookAsync() => LookAsync(Rows);

    /// When nothing changed, only this shows that there was a look. False when one that was asked for is still under way, too.
    public async Task<bool> LookAgainAsync()
    {
        if (isLookingAgain) return false;
        var looking = Phrase.Of("Looking…");
        (isLookingAgain, Said) = (true, looking);
        var isOver = false;
        try { return isOver = await LookAsync(Rows); }
        finally
        {
            isLookingAgain = false;
            // What a button did meanwhile stays.
            if (Said == looking) Said = isOver ? Phrase.Of("Looked again.") : "";
        }
    }

    /// False when it was closed, or another look began meanwhile.
    private async Task<bool> LookAsync(IReadOnlyList<MadeRow> rows)
    {
        var mine = looking = LookAsync(looking, rows);
        return await mine && mine == looking;
    }

    private async Task<bool> LookAsync(Task<bool> before, IReadOnlyList<MadeRow> rows)
    {
        await before;
        var (found, cancel, may) = (new ConcurrentQueue<(MadeRow Row, MadeLook Look)>(), closed.Token, allowed);
        try
        {
            var work = Task.Run(() =>
            {
                foreach (var row in rows)
                {
                    cancel.ThrowIfCancellationRequested();
                    found.Enqueue((row, backend.LookAtMade(row.File, may)));
                }
            }, cancel);
            while (true)
            {
                var over = work.IsCompleted;
                var any = false;
                while (found.TryDequeue(out var one)) { any = true; one.Row.Show(one.Look); }
                if (any) TellAll();
                if (over) break;
                // All that came meanwhile at once, or many answers would keep the window busy.
                await Task.WhenAny(work, Task.Delay(100, cancel));
                if (cancel.IsCancellationRequested) return false;
            }
            await work;
            return true;
        }
        catch (OperationCanceledException) { return false; }
    }

    private void TellAll()
    {
        foreach (var name in new[] { nameof(Status), nameof(CanOpen), nameof(CanShow), nameof(Why) }) Changed(name);
    }

    /// Looks at the chosen file once more, then opens it or shows it in Explorer. Asks before anything is asked of another computer, and before a name that is hidden here is shown elsewhere.
    public async Task ActAsync(bool opens, Func<string, bool> agrees, Func<bool> mayShowReal)
    {
        if (IsBusy || Selected is not { } row || !(opens ? row.CanOpen : row.CanShow)) return;
        (IsBusy, Said) = (true, "");
        TellAll();
        var said = "";
        try
        {
            var before = allowed;
            var look = await Task.Run(() => backend.LookAtMade(row.File, allowed));
            // One computer can lead to another.
            while (look.State == MadeState.Network)
            {
                row.Show(look);
                if (allowed.Contains(look.Computer) || !agrees(Question(row, look.Computer))) return;
                allowed = new HashSet<string>(allowed) { look.Computer };
                look = await Task.Run(() => backend.LookAtMade(row.File, allowed));
            }
            row.Show(look);
            if (allowed != before) _ = LookAsync(Rows.Where(r => r != row && r.Look?.State == MadeState.Network && allowed.Contains(r.Look.Computer)).ToList());
            if (closed.IsCancellationRequested) return;
            // What became of it stands beside the buttons.
            if (!(opens ? row.CanOpen : row.CanShow)) return;
            // A link can lead to a place with a name that the path itself doesn't have.
            if ((HiddenNames.Folder(row.File.Path) != row.File.Path || HiddenNames.Folder(look.Real) != look.Real) && !mayShowReal()) return;
            await Task.Run(() => { if (opens) backend.OpenMade(row.File, allowed); else backend.ShowMade(row.File, allowed); });
            said = opens ? Phrase.Of("Opened.") : Phrase.Of("Shown in Explorer.");
        }
        catch (Exception e) { said = Problem.Describe(e, opens ? Phrase.Of("The file couldn’t be opened.") : Phrase.Of("The file couldn’t be shown.")); }
        finally
        {
            IsBusy = false;
            TellAll();
            if (Selected == row) Said = said;
        }
    }

    private static string Question(MadeRow row, string computer) => Phrase.Of(
        $"“{row.Name}” is on another computer: {HiddenNames.Folder(computer)}\n\nWindows connects to it for this, and may sign in there with your Windows name and a proof of your password. The conversation chose this address, so go on only if you know it.\n\nConnect?");

    public void Close() => closed.Cancel();
}
