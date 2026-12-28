using System.Collections.ObjectModel;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A program that an agent left running, with what it started.</summary>
internal sealed class LeftRow(LeftProgram program) : Observable
{
    private string shown = "";
    public LeftProgram Program { get; private set; } = program;
    public string Title { get; private set; } = "";
    public string Place { get; private set; } = "";
    public string Facts { get; private set; } = "";
    /// Why it can't be stopped here, or "".
    public string Why { get; private set; } = "";
    public bool IsFirst { get; private set; }
    public bool IsLast { get; private set; }
    public string Spoken => Phrase.Of($"Stop {Title}");
    /// It has ended, and stays for its answer until the list is opened again.
    public bool IsOver { get; private set; }
    /// It isn't in the list any more, and is only here for its answer.
    public bool IsGone { get; set { Set(ref field, value); Changed(nameof(CanStop)); } }
    public bool CanStop => !IsOver && !IsGone && Why.Length == 0;
    /// Off while one is being stopped.
    public bool IsReady { get; set => Set(ref field, value); } = true;
    /// What became of stopping it.
    public string Answer { get; private set => Set(ref field, value); } = "";

    public void Say(string answer, bool isOver)
    {
        (Answer, IsOver) = (answer, isOver);
        Changed(nameof(CanStop));
    }

    public void Show(LeftProgram program, bool isFirst, bool isLast, DateTimeOffset now)
    {
        (Program, IsFirst, IsLast, Why) = (program, isFirst, isLast, program.WhyNot);
        Title = program.Short(LeftModel.Shown);
        Place = string.Join(" · ", new[]
        {
            program.Home is { } home ? ChatsModel.TitleOf(home) : Providers.Label(program.App), program.Folder.Length > 0 ? ChatsModel.NameOf(program.Folder) : "",
            program.Title.Length > 0 ? $"“{ChatModel.OneLine(HiddenNames.Own(program.Title), 60)}”" : "",
        }.Where(p => p.Length > 0));
        Facts = string.Join(" · ", new[]
        {
            Phrase.Of($"Since {Wording.At(program.Id.Started, now)}"), StorageModel.Size(program.Memory), LeftModel.PortsOf(program.Ports), program.Parts.Count > 1 ? Phrase.Count(program.Parts.Count, $"1 program", $"{Numbers.Count(program.Parts.Count):count} programs") : "",
        }.Where(p => p.Length > 0).Select((p, i) => i == 0 ? p : p.Replace(' ', '\u00A0'))); // A number stays with its word.
        var next = string.Join("\n", Title, Place, Facts, Why, isFirst, isLast);
        if (next == shown) return;
        shown = next;
        Changed("");
    }
}

/// <summary>What still runs of sessions that have ended. It follows the looks of the page Agents and takes none by itself. Used from the UI thread only.</summary>
internal sealed class LeftModel(IBackend backend, Func<IReadOnlyList<Account>> accounts, Func<DateTimeOffset> now) : Observable
{
    private IReadOnlyList<LeftProgram> last = [];
    private readonly List<LeftRow> all = [];
    /// Those that can be stopped, and those that can't be, with the reason.
    public ObservableCollection<LeftRow> Sure { get; } = [];
    public ObservableCollection<LeftRow> Unsure { get; } = [];
    public bool HasSure => Sure.Count > 0;
    public bool HasUnsure => Unsure.Count > 0;
    public bool IsEmpty => all.Count == 0;
    public bool HasRows => all.Count > 0;
    public bool HasLeft => last.Count > 0;
    /// The line on the page, or "" when nothing is left.
    public string Line { get; private set => Set(ref field, value); } = "";
    /// For a page without room for the line.
    public string ShortButton => Phrase.Count(last.Count, $"1 program _left running…", $"{Numbers.Count(last.Count):count} programs _left running…");
    /// The same without the mark of its key.
    public string ShortLine => ShortButton.Replace("_", "");
    public bool IsBusy { get; private set; }

    /// Called on another thread. Null when it couldn't be read, and then what is shown stays.
    public IReadOnlyList<LeftProgram>? Read(IReadOnlyList<Account> all)
    {
        try { return backend.LeftPrograms(all); }
        catch (Exception e) when (e is not (OutOfMemoryException or OperationCanceledException)) { return null; }
    }
    public async Task LookAsync()
    {
        var from = accounts();
        Show(await Task.Run(() => Read(from)));
    }

    public void Show(IReadOnlyList<LeftProgram>? found)
    {
        // The one being stopped stays where it is until its answer is there.
        if (found is null || IsBusy) return;
        last = found;
        foreach (var row in all) row.IsGone = found.All(p => p.Id != row.Program.Id);
        // One with an answer stays until the list is opened again, whatever the answer is.
        all.RemoveAll(r => r is { IsGone: true, Answer: "" });
        foreach (var its in found.Where(p => all.All(r => r.Program.Id != p.Id))) all.Add(new(its));
        // The newest first, as they come.
        all.Sort((a, b) => b.Program.Id.Started.CompareTo(a.Program.Id.Started) is not 0 and var order ? order : a.Program.Id.Number.CompareTo(b.Program.Id.Number));
        LeftProgram Now(LeftRow row) => found.FirstOrDefault(p => p.Id == row.Program.Id) ?? row.Program;
        Fill(Sure, [.. all.Where(r => Now(r).WhyNot.Length == 0)]);
        Fill(Unsure, [.. all.Where(r => Now(r).WhyNot.Length > 0)]);
        var ports = found.SelectMany(p => p.Ports).Distinct().Order().ToList();
        var uses = string.Join(Phrase.Comma, new[] { StorageModel.Size(found.Sum(p => p.Memory)), PortsOf(ports) }.Where(u => u.Length > 0));
        Line = found.Count == 0 ? "" : Phrase.Count(found.Count, $"1 program still runs from a session that has ended: {uses}.", $"{Numbers.Count(found.Count):count} programs still run from sessions that have ended: {uses}.");
        foreach (var name in new[] { nameof(HasSure), nameof(HasUnsure), nameof(IsEmpty), nameof(HasRows), nameof(HasLeft), nameof(ShortLine) }) Changed(name);

        void Fill(ObservableCollection<LeftRow> rows, List<LeftRow> wanted)
        {
            for (var i = rows.Count - 1; i >= 0; i--) if (!wanted.Contains(rows[i])) rows.RemoveAt(i);
            for (var i = 0; i < wanted.Count; i++)
            {
                if (rows.IndexOf(wanted[i]) is var at && at < 0) rows.Insert(i, wanted[i]); else if (at != i) rows.Move(at, i);
                wanted[i].Show(Now(wanted[i]), i == 0, i == wanted.Count - 1, now());
            }
        }
    }

    /// The names were hidden, or can be seen again, or there is another clock.
    public void Rewrite() => Show(last);
    /// The list is opened anew.
    public void Forget()
    {
        all.RemoveAll(r => r.IsOver || r.IsGone);
        foreach (var row in all) row.Say("", isOver: false);
        Show(last);
    }

    internal static string PortsOf(IReadOnlyList<int> ports) => ports.Count switch
    {
        0 => "", 1 => Phrase.Of($"port {ports[0]}"), 2 => Phrase.Of($"ports {ports[0]} and {ports[1]}"), 3 => Phrase.Of($"ports {ports[0]}, {ports[1]} and {ports[2]}"),
        var n => Phrase.Count(n - 2, $"ports {ports[0]}, {ports[1]} and 1 more", $"ports {ports[0]}, {ports[1]} and {Numbers.Count(n - 2):count} more"),
    };

    /// These are names of files, in which a name can be a part of a longer word.
    internal static string Shown(LeftPart part) => part.Script.Length > 0 ? $"{HiddenNames.Folder(part.Name)} ({HiddenNames.Folder(part.Script)})" : HiddenNames.Folder(part.Name);

    /// Names every program that ends, and first the apps that may use them.
    public string QuestionOf(LeftProgram its)
    {
        var since = Wording.At(its.Id.Started, now());
        return string.Join("\n\n", new[]
        {
            its.Doubt, Phrase.Of($"Stop {Shown(its.Parts[0])}?"),
            string.Join(" ", its.Folder.Length > 0 ? Phrase.Of($"An agent started it for {ChatsModel.NameOf(its.Folder)}, and it runs since {since}.") : Phrase.Of($"An agent started it, and it runs since {since}."),
                Phrase.Of("OmniGraft looked for its session, agents in the same folder and connections and found none, but it can’t see every use."), Phrase.Of(its.Parts.Count > 1 ? "What isn’t saved in these programs is lost." : "What isn’t saved in it is lost.")),
            its.Parts.Count > 1 ? Phrase.Count(its.Parts.Count, $"This 1 program ends: {string.Join(Phrase.Comma, its.Each(Shown))}.", $"These {Numbers.Count(its.Parts.Count):count} programs end: {string.Join(Phrase.Comma, its.Each(Shown))}.") : "",
        }.Where(t => t.Length > 0));
    }

    public Func<string, bool> Confirm { get; set; } = _ => false;
    /// False when the person didn't agree.
    public async Task<bool> StopAsync(LeftRow row)
    {
        if (IsBusy || !row.CanStop) return false;
        // Another one can stand there after the question.
        var (chosen, from) = (row.Program, accounts());
        if (!Confirm(QuestionOf(chosen))) return false;
        IsBusy = true;
        foreach (var its in all) its.IsReady = false;
        row.Say(Phrase.Of("Stopping…"), isOver: false);
        var said = new LeftResult(LeftEnd.Partly);
        try
        {
            said = await Task.Run(() => backend.StopLeft(chosen, from));
            // Another program has come in, or an app was opened, and nothing ends that no question named.
            while (said is { End: LeftEnd.Changed, Now: { } more })
            {
                var news = more.News(chosen);
                chosen = more;
                if (!Confirm($"{news}\n\n{QuestionOf(chosen)}")) break;
                said = new(LeftEnd.Partly);
                said = await Task.Run(() => backend.StopLeft(chosen, from));
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException) { }
        finally
        {
            IsBusy = false;
            foreach (var its in all) its.IsReady = true;
        }
        row.Say(said switch
        {
            { End: LeftEnd.Stopped } => Phrase.Of(chosen.Parts.Count > 1 ? "They were stopped." : "It was stopped."), { End: LeftEnd.Gone } => Phrase.Of("It had ended already."), { End: LeftEnd.Changed } => Phrase.Of("Nothing was stopped."), { End: LeftEnd.Refused } => $"{Phrase.Of("It wasn’t stopped.")} {said.Why}",
            { Still.Count: > 0 } => Phrase.Of($"Still running: {string.Join(Phrase.Comma, said.Still.Select(Shown).Distinct())}. End it in Windows’ Task Manager."), _ => Phrase.Of("It couldn’t be stopped. End it in Windows’ Task Manager."),
        }, said.End is LeftEnd.Stopped or LeftEnd.Gone);
        await LookAsync();
        return true;
    }
}
