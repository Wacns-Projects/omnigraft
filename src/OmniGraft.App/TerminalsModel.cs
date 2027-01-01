using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using OmniGraft.Core;

namespace OmniGraft.App;

internal enum TerminalState { Waits, Starts, Runs, Ended }

/// <summary>One terminal in the window.</summary>
internal sealed class TerminalTab(int id, Account? account, ProcessStartInfo plan) : Observable
{
    private string title = "", side = "";
    private TerminalState state;

    public int Id { get; } = id;
    public Account? Account { get; } = account;
    public ProcessStartInfo Plan { get; } = plan;
    public ITerminalRun? Its { get; set; }
    public (int Columns, int Rows) Size { get; set; }
    /// What it said and the page doesn't have yet.
    public StringBuilder Said { get; } = new();
    public bool IsTold { get; set; }
    /// Characters that the page has and hasn't drawn yet.
    public int Sent { get; set; }
    /// Of those, what was drawn before the program was known here.
    public int Early { get; set; }
    public int? Code { get; set; }

    public string Name => Account is { } its ? HiddenNames.WithApp(its) : "PowerShell";
    /// What the program calls it. That can be the name of its file, which says nothing.
    public string Title
    {
        get => HiddenNames.Own(title);
        set { title = value.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || value == Name ? "" : value; Changed(""); }
    }
    public TerminalState State { get => state; set { state = value; Changed(""); } }
    /// "" unless two are shown.
    public string Side { get => side; set { if (side == value) return; side = value; Changed(""); } }
    public bool IsRunning => state == TerminalState.Runs;
    /// A session of an app always does something. PowerShell only when another program runs in it.
    public bool IsInUse => state == TerminalState.Starts || IsRunning && (Account is not null || Its!.HasMore);

    public string Label => Title.Length > 0 ? $"{Name}: {Title}" : Name;
    public string Note => state != TerminalState.Ended ? Side : Side.Length > 0 ? $"{Side}{Phrase.Comma}{HowEnded}" : HowEnded;
    private string HowEnded => Code is null or 0 ? Phrase.Of("ended", "a terminal") : Phrase.Of($"ended with code {Code}", "a terminal");
    public string Spoken => Note.Length > 0 ? $"{Label}{Phrase.Comma}{Note}" : Label;
    public string CloseName => Phrase.Of($"Close {Label}");
    public void NamesChanged() => Changed("");
    public override string ToString() => Spoken;
}

/// <summary>How the page looks. Its names are those that the page reads.</summary>
internal sealed record TerminalLook(string Font, double Size, string TextFont, double Small, IReadOnlyDictionary<string, string> Colours, string Quiet, string Line, string Accent, double Contrast, bool Blinks, bool Reader, int Build);

/// <summary>The terminals in OmniGraft and all that may go in and out of them. The page only draws: it asks here for everything else. Used from the UI thread only.</summary>
internal sealed class TerminalsModel(IBackend backend, Action<Account> refuse) : Observable
{
    public const int Most = 20;
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private readonly SynchronizationContext ui = SynchronizationContext.Current ?? new();
    private int last;
    private bool isReady;
    private string problem = "";
    private TerminalLook? look;

    public ObservableCollection<TerminalTab> Tabs { get; } = [];
    public TerminalTab? Left { get; private set; }
    public TerminalTab? Right { get; private set; }
    public TerminalTab? Active { get; private set; }
    public bool IsSplit => Right is not null;
    public bool CanSplit => Tabs.Count > 1;
    public bool IsEmpty => Tabs.Count == 0;
    public string Problem { get => problem; set => Set(ref problem, value); }

    public int Running => Tabs.Count(t => t.State is TerminalState.Starts or TerminalState.Runs);
    public int InUse => Tabs.Count(t => t.IsInUse);
    /// On the page Agents.
    public string Line => Running is 0 ? Phrase.Of("No terminal is open in OmniGraft") : Phrase.Count(Running, $"1 terminal is open in OmniGraft", $"{Numbers.Count(Running):count} terminals are open in OmniGraft");
    /// OmniGraft ends, which was asked already.
    public bool IsEnding { get; set; }

    // Set by the window.
    /// Gives the page a message.
    public Action<string>? Send { get; set; }
    public Func<string, bool> Asks { get; set; } = _ => false;
    public Func<string?> ReadClipboard { get; set; } = () => null;
    public Action<string> WriteClipboard { get; set; } = _ => { };
    public Action<string> OpenLink { get; set; } = _ => { };
    /// A right click, and whether something is chosen.
    public event Action<bool>? MenuWanted;
    /// The keyboard leaves the page.
    public event Action? LeftPage;
    /// What the page itself had trouble with.
    public event Action<string>? Fault;

    private void Tell(object message) { if (isReady) Send?.Invoke(JsonSerializer.Serialize(message, Json)); }

    /// Returns what is wrong, or null.
    public async Task<string?> OpenAsync(Account? account, string? folder = null)
    {
        Problem = "";
        try
        {
            if (Tabs.Count >= Most) throw new GraftException(Phrase.Of($"{Numbers.Count(Most)} terminals are open already. Close one first."));
            if (account is not null) refuse(account);
            var plan = await Task.Run(() => backend.TerminalPlan(account, folder));
            var tab = new TerminalTab(++last, account, plan);
            Tabs.Add(tab);
            Tell(new { type = "open", id = tab.Id });
            Select(tab);
            return null;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return App.Problem.Describe(e, Phrase.Of("The terminal couldn’t be opened.")); }
    }

    public void Select(TerminalTab tab)
    {
        if (!Tabs.Contains(tab)) return;
        if (tab != Left && tab != Right) { if (IsSplit && Active == Right) Right = tab; else Left = tab; }
        Active = tab;
        Shown();
    }

    public void SelectNext(int step) { if (Active is { } its && Tabs.Count > 1) Select(Tabs[(Tabs.IndexOf(its) + step + Tabs.Count) % Tabs.Count]); }

    public void SwitchSplit()
    {
        if (IsSplit) (Left, Right) = (Active, null);
        else if (Active is { } its && Tabs.Count > 1) (Left, Right) = (its, Tabs[(Tabs.IndexOf(its) + 1) % Tabs.Count]);
        Shown();
    }

    private void Shown()
    {
        // Not left and right, as a narrow window shows them one below the other.
        foreach (var tab in Tabs) tab.Side = !IsSplit ? "" : tab == Left ? Phrase.Of("first", "a place") : tab == Right ? Phrase.Of("second", "a place") : "";
        TellShown();
        Changed("");
    }
    private void TellShown() =>
        Tell(new { type = "show", panes = new[] { Left, Right }.OfType<TerminalTab>().Select(t => new { id = t.Id, name = t.Label }), active = Active?.Id ?? 0 });

    public void TakeKeyboard() => Tell(new { type = "focus" });
    public void Copy() => Tell(new { type = "copy", id = Active?.Id ?? 0 });
    public void SelectAll() => Tell(new { type = "all", id = Active?.Id ?? 0 });

    public TerminalLook? Look { get => look; set { look = value; if (value is not null) Tell(new { type = "look", look = value }); } }

    /// Whatever the page says is looked at anew, as what runs in a terminal can have a say in it.
    public void Heard(string message)
    {
        try
        {
            using var read = JsonDocument.Parse(message);
            var its = read.RootElement;
            var type = its.GetProperty("type").GetString();
            string Text() => its.GetProperty("text").GetString() ?? "";
            int Number(string name) => its.GetProperty(name).GetInt32();
            switch (type)
            {
                case "ready": Ready(); return;
                case "key": Key(Text()); return;
                case "copy": if (Text() is { Length: > 0 } chosen) WriteClipboard(chosen); return;
                case "link": Follow(Text()); return;
                case "fault": Fault?.Invoke(Text()); return;
            }
            if (Tabs.FirstOrDefault(t => t.Id == Number("id")) is not { } tab) return;
            switch (type)
            {
                case "opened": Opened(tab, Number("columns"), Number("rows")); break;
                case "resize": tab.Size = (Number("columns"), Number("rows")); tab.Its?.Resize(tab.Size.Columns, tab.Size.Rows); break;
                case "input": if (tab.IsRunning) tab.Its!.Write(Text()); break;
                // Old reports of the mouse, one byte for each sign. Those that aren't a letter of ASCII can't be told from text any more, and programs have asked for the new ones for years.
                case "binary": if (tab.IsRunning && Text() is var bytes && bytes.All(char.IsAscii)) tab.Its!.Write(bytes); break;
                case "ack": Drawn(tab, Number("count")); break;
                case "title": tab.Title = TerminalText.Title(Text()); if (IsSplit && (tab == Left || tab == Right)) TellShown(); break;
                case "active": if (tab != Active && (tab == Left || tab == Right)) { Active = tab; Shown(); } break;
                case "menu": MenuWanted?.Invoke(its.GetProperty("selected").GetBoolean()); break;
                case "paste": Paste(tab, its.GetProperty("bracketed").GetBoolean()); break;
            }
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException) { }
    }

    private void Ready()
    {
        // One that was there before is gone, with all it hadn't drawn yet.
        PageLost();
        isReady = true;
        if (look is not null) Look = look;
        foreach (var tab in Tabs)
        {
            Tell(new { type = "open", id = tab.Id });
            Flush(tab);
            if (tab.State == TerminalState.Ended) Tell(new { type = "ended", id = tab.Id });
        }
        TellShown();
        TakeKeyboard();
    }

    /// The programs go on. They pause when they have said much, until there is a page again.
    public void PageLost()
    {
        isReady = false;
        foreach (var tab in Tabs) Drawn(tab, tab.Sent);
    }

    private void Opened(TerminalTab tab, int columns, int rows)
    {
        tab.Size = (columns, rows);
        if (tab.State == TerminalState.Waits) { _ = StartAsync(tab); return; }
        if (tab.Its is not { } its) return;
        // A new page is empty. Windows has a program draw all of it again when the size changes.
        its.Resize(columns, rows + 1);
        its.Resize(columns, rows);
    }

    private async Task StartAsync(TerminalTab tab)
    {
        tab.State = TerminalState.Starts;
        Counted();
        var size = tab.Size;
        try
        {
            var its = await Task.Run(() => backend.StartTerminal(tab.Plan, size.Columns, size.Rows, text => Said(tab, text)));
            // Closed meanwhile.
            if (!Tabs.Contains(tab)) { await its.CloseAsync(); return; }
            (tab.Its, tab.State) = (its, TerminalState.Runs);
            its.Acknowledge(tab.Early);
            if (tab.Size != size) its.Resize(tab.Size.Columns, tab.Size.Rows);
            Counted();
            tab.Code = await its.Ended;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { Problem = App.Problem.Describe(e, Phrase.Of("The terminal couldn’t be started.")); }
        if (!Tabs.Contains(tab)) return;
        Flush(tab);
        tab.State = TerminalState.Ended;
        Tell(new { type = "ended", id = tab.Id });
        Counted();
    }

    private void Counted() { Changed(nameof(Running)); Changed(nameof(Line)); }

    /// On the thread that reads. Much that comes at once goes to the page at once.
    private void Said(TerminalTab tab, string text)
    {
        lock (tab.Said)
        {
            tab.Said.Append(text);
            if (tab.IsTold) return;
            tab.IsTold = true;
        }
        ui.Post(_ => Flush(tab), null);
    }

    private void Flush(TerminalTab tab)
    {
        string text;
        lock (tab.Said)
        {
            tab.IsTold = false;
            if (!isReady || tab.Said.Length == 0) return;
            text = tab.Said.ToString();
            tab.Said.Clear();
        }
        tab.Sent += text.Length;
        Tell(new { type = "output", id = tab.Id, text });
    }

    private static void Drawn(TerminalTab tab, int count)
    {
        count = Math.Clamp(count, 0, tab.Sent);
        tab.Sent -= count;
        if (tab.Its is { } its) its.Acknowledge(count); else tab.Early += count;
    }

    private void Key(string key)
    {
        if (key == "next") SelectNext(1);
        else if (key == "previous") SelectNext(-1);
        else if (key == "leave") { LeftPage?.Invoke(); return; }
        TakeKeyboard();
    }

    private void Follow(string text)
    {
        if (TerminalText.Link(text) is not { } link) { Problem = Phrase.Of("That isn’t the address of a web page, so it wasn’t opened."); return; }
        if (Asks(Phrase.Of($"Open this page in your browser? A program in the terminal wrote its address.\n\n{link}"))) OpenLink(link);
    }

    public void Paste() { if (Active is { IsRunning: true } tab) Tell(new { type = "wish", id = tab.Id }); }

    private void Paste(TerminalTab tab, bool isBracketed)
    {
        Problem = "";
        if (!tab.IsRunning || ReadClipboard() is not { Length: > 0 } copied) return;
        if (copied.Length > TerminalText.LongestPaste) { Problem = Phrase.Of("The copied text is too long for a terminal. Save it in a file instead."); return; }
        if (TerminalText.Pasted(copied) is not { Length: > 0 } text) return;
        var lines = TerminalText.Lines(text);
        // PowerShell never takes several lines as one. What ran in it before, such as ssh, can have left the terminal saying so.
        isBracketed &= tab.Account is not null;
        if (lines > 1 && !isBracketed)
        {
            var first = string.Join("\n", text.Split('\n').Take(5).Select(l => ChatModel.OneLine(l, 80)));
            var question = Phrase.Count(lines, $"Paste 1 line?", $"Paste {Numbers.Count(lines):count} lines? This program may run each of them at once, except the last.");
            if (!Asks($"{question}\n\n{first}{(lines > 5 ? "\n…" : "")}")) return;
        }
        Tell(new { type = "paste", id = tab.Id, text, bracketed = isBracketed && lines > 1 });
        TakeKeyboard();
    }

    /// Only typed. Enter is up to the person.
    public void Type(SavedCommand command)
    {
        if (Active is not { IsRunning: true } tab) { Problem = Phrase.Of("Open a terminal first. The command is typed into it."); return; }
        Problem = "";
        tab.Its!.Write(TerminalText.OneLine(command.Text));
        TakeKeyboard();
    }

    private static string CutOff => Phrase.Of("What runs in it is cut off. Saved conversations stay, and so do programs with a window of their own.");

    /// False when the person wants to keep it.
    public async Task<bool> CloseAsync(TerminalTab tab)
    {
        if (tab.IsInUse && !Asks($"{Phrase.Of($"Close the terminal “{tab.Name}”?")}\n\n{CutOff}")) return false;
        await EndAsync(tab);
        return true;
    }

    /// Before the window goes. True when nothing is lost by it or the person agrees.
    public bool MayCloseAll() => IsEnding || InUse is 0 || Asks($"{Phrase.Count(InUse, $"Close this window? 1 terminal in it is in use.", $"Close this window? {Numbers.Count(InUse):count} terminals in it are in use.")}\n\n{Phrase.Of("What runs in them is cut off. Saved conversations stay, and so do programs with a window of their own.")}");
    public Task CloseAllAsync() => Task.WhenAll(Tabs.ToList().Select(EndAsync));
    /// Until all that was closed has ended.
    public Task EndedAsync() => Task.WhenAll(closing.ToList());

    private Task EndAsync(TerminalTab tab)
    {
        var at = Tabs.IndexOf(tab);
        if (at < 0) return Task.CompletedTask;
        Tabs.RemoveAt(at);
        Tell(new { type = "close", id = tab.Id });
        if (tab == Left || tab == Right)
        {
            (Left, Right) = (IsSplit ? tab == Left ? Right : Left : Tabs.Count > 0 ? Tabs[Math.Min(at, Tabs.Count - 1)] : null, null);
            Active = Left;
        }
        Shown();
        // Its programs have some seconds to end by themselves, and nobody has to wait for that.
        var ends = tab.Its?.CloseAsync() ?? Task.CompletedTask;
        closing.RemoveAll(t => t.IsCompleted);
        closing.Add(ends);
        return ends;
    }
    private readonly List<Task> closing = [];

    /// OmniGraft ends. What doesn't end in time is ended by Windows with it.
    public void End()
    {
        IsEnding = true;
        var all = Tabs.Select(t => t.Its?.CloseAsync()).OfType<Task>().Concat(closing).ToArray();
        if (all.Length > 0) Task.WaitAll(all, TimeSpan.FromSeconds(7));
    }

    /// The terminal that this program runs in.
    public TerminalTab? TabOf(int process) => process > 0 ? Tabs.FirstOrDefault(t => t.IsRunning && t.Its!.Has(process)) : null;

    public Task<IReadOnlyList<SavedCommand>> CommandsAsync() => Task.Run(backend.LoadCommands);
    /// Returns what is wrong, or null.
    public async Task<string?> SaveCommandsAsync(IReadOnlyList<SavedCommand> list)
    {
        try { await Task.Run(() => backend.SaveCommands(list)); return null; }
        catch (Exception e) when (e is not OutOfMemoryException) { return App.Problem.Describe(e, Phrase.Of("The saved commands couldn’t be saved.")); }
    }
    public string PageFolder => backend.TerminalPageFolder;
}
