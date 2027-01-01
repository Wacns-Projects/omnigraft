using System.Diagnostics;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A finding of the health check on screen, with its one next step.</summary>
internal sealed class HealthLine(HealthFinding its) : Observable
{
    private Func<string> answer = () => "";
    public HealthFinding Its => its;
    public string Title => HealthModel.Curly(its.Title);
    public string Meaning => HealthModel.Curly(its.Meaning);
    /// Which accounts it is about, as they are called on screen.
    public string About => string.Join(Phrase.Comma, its.Accounts.Select(HiddenNames.FullName)) is { Length: > 0 } names ? Wording.Capital(names) : "";
    public bool HasButton => Button.Length > 0;
    /// What to do in the place that the button opens, or without one.
    public string Beside => HealthModel.Curly(its.Step?.Beside ?? "");
    public string Button => its.Step?.Button ?? "";
    /// Several buttons can have the same words, also those of two accounts.
    public string Spoken => $"{Button.TrimEnd('…')}: {Title}{(About.Length > 0 ? Phrase.Comma + About : "")}";
    public string Help => $"{Meaning} {Beside}".Trim();
    public bool CanRemove => its.Removable.Count > 0 && !IsRemoved;
    public bool IsRemoved { get; set { field = value; Changed(nameof(CanRemove)); } }
    public bool CanClose => its.CanClose && !IsClosed;
    public bool IsClosed { get; set { field = value; Changed(nameof(CanClose)); } }
    /// An assistant may read without asking, and what it reads goes to its company: nothing where a key, a login or the password of a proxy can be. Sign-ins are in OmniGraft's folder too. It also needs the internet itself.
    public bool CanAsk => its is { Level: not HealthLevel.Fine, IsNearKeys: false, CanClose: false, Removable.Count: 0 }
        && its.Step?.Place is not (HealthPlace.OwnFolder or HealthPlace.File or HealthPlace.Variables or HealthPlace.AllVariables or HealthPlace.Network or HealthPlace.Proxy or HealthPlace.Internet);
    public string AskSpoken => Phrase.Of($"Ask an assistant: {Title}") + (About.Length > 0 ? Phrase.Comma + About : "");
    public string Prompt => HealthModel.Curly(ToolHelp.PromptFor(its, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));
    public string RemoveSpoken => Phrase.Of($"Remove: {Title}");
    public string Answer => answer();
    public void Say(Func<string> text) { answer = text; Changed(nameof(Answer)); }
    public void NamesChanged() => Changed("");
}

/// <summary>A key that was removed, on screen.</summary>
internal sealed class RemovedKeyLine(RemovedKey its, Func<DateTimeOffset> now) : Observable
{
    private string answer = "";
    public string Name => its.Name;
    public DateTimeOffset When => its.At;
    public string At => Phrase.Of($"Removed {Wording.At(its.At, now())}");
    public string Spoken => Phrase.Of($"Put back {Name}");
    public string Answer { get => answer; set => Set(ref answer, value); }
}

/// <summary>The health check of Help and about. It runs only when the person starts it. It repairs nothing by itself, and removes a saved key only when that is chosen.</summary>
internal sealed class HealthModel(IBackend backend, Func<DateTimeOffset> now, Action<LogEntry> log, CancellationToken quitting) : Observable
{
    private CancellationTokenSource? stop;
    private IReadOnlyList<HealthLine> lines = [];
    // Asked for whenever it is read, as another clock can be chosen. Null until the first check.
    private Func<string>? status;

    /// Raised when a check has ended, with what to read out.
    public event Action<string>? Ended;

    public Func<InternetChoice> Choice { get; init; } = () => new();
    /// What it is going to ask on the internet, or why it asks nothing.
    public string Asks => Curly(HealthCheck.AsksWith(Choice()));
    public void InternetChanged() => Changed(nameof(Asks));

    public bool IsRunning => stop is not null;
    public string Button => Phrase.Of(IsRunning ? "Stop" : "Check now");
    public string ButtonSpoken => Phrase.Of(IsRunning ? "Stop checking" : "Check for problems now");
    public string Status { get => status?.Invoke() ?? Phrase.Of("Looks at your apps, OmniGraft’s files, the disk, saved keys, the internet and the clock. It changes nothing."); private set => Say(() => value); }
    private void Say(Func<string> words) { status = words; TimesChanged(); }
    public void TimesChanged() { Changed(nameof(Status)); Changed(nameof(HasNews)); }
    /// Until the first check, the line only says what it is for, and that is no message to copy.
    public bool HasNews => status is not null;

    public IReadOnlyList<HealthLine> NeedsYou => Of(HealthLevel.NeedsYou);
    public IReadOnlyList<HealthLine> WorthKnowing => Of(HealthLevel.WorthKnowing);
    public IReadOnlyList<HealthLine> Fine => Of(HealthLevel.Fine);
    public bool AnyNeedsYou => NeedsYou.Count > 0;
    public bool AnyWorthKnowing => WorthKnowing.Count > 0;
    public bool AnyFine => Fine.Count > 0;
    public string FineText => Phrase.Count(Fine.Count, $"1 thing is fine", $"{Numbers.Count(Fine.Count):count} things are fine");
    private List<HealthLine> Of(HealthLevel level) => lines.Where(l => l.Its.Level == level).ToList();

    public async Task CheckOrStopAsync()
    {
        if (stop is not null) { stop.Cancel(); return; }
        using var mine = stop = CancellationTokenSource.CreateLinkedTokenSource(quitting);
        // What was found before may not be true any more.
        lines = [];
        Status = Phrase.Of("Checking…");
        Changed("");
        var running = true;
        var progress = new Progress<(int Done, int Total)>(p => { if (running) Status = Phrase.Of($"Checking… {p.Done} of {p.Total} done"); });
        try
        {
            var result = await backend.CheckHealthAsync(done => ((IProgress<(int, int)>)progress).Report((done, HealthCheck.Count)), e => log(new(LogEvent.CheckFailed, Error: e)), mine.Token);
            lines = result.Findings.Select(f => new HealthLine(f)).ToList();
            var (at, found) = (now(), Found());
            if (result.WasStopped) Status = $"{Phrase.Of($"Stopped. {result.Done} of {result.Total} checks were done.")} {found}".TrimEnd();
            else Say(() => $"{(found.Length > 0 ? found : Phrase.Of("Nothing is wrong."))} {Phrase.Of($"Checked at {ClockTime.Text(Wording.Here(at, at))}.")}");
            log(new(LogEvent.HealthChecked, Number: NeedsYou.Count));
        }
        catch (Exception e) when (e is not OutOfMemoryException) { Status = Problem.Describe(e, Phrase.Of("The check couldn’t be made.")); }
        finally { running = false; stop = null; }
        Changed("");
        Ended?.Invoke(Spoken());
    }

    private string Found()
    {
        var (needs, worth) = (NeedsYou.Count, WorthKnowing.Count);
        if (needs > 0 && worth > 0) return Phrase.Of($"{Phrase.Count(needs, $"1 thing needs you", $"{Numbers.Count(needs):count} things need you")}, {Phrase.Count(worth, $"1 thing is worth knowing", $"{Numbers.Count(worth):count} things are worth knowing")}.");
        return needs > 0 ? Phrase.Count(needs, $"1 thing needs you.", $"{Numbers.Count(needs):count} things need you.")
            : worth > 0 ? Phrase.Count(worth, $"1 thing is worth knowing.", $"{Numbers.Count(worth):count} things are worth knowing.") : "";
    }

    /// How it went, and what needs the person, as that stands below in cards of its own.
    private string Spoken() => string.Join(" ", new[] { Status }
        .Concat(NeedsYou.Take(3).Select(l => Phrase.Of($"Needs you: {l.Title}.")))
        .Concat(WorthKnowing.Take(NeedsYou.Count > 0 ? 0 : 1).Select(l => Phrase.Of($"Worth knowing: {l.Title}."))));

    public IReadOnlyList<RemovedKeyLine> Removed { get; private set; } = [];
    public bool AnyRemoved => Removed.Count > 0;

    /// What was removed before, for the way back. Without it only that card is missing.
    public async Task LookIntoRemovedAsync()
    {
        try { Removed = [.. (await Task.Run(backend.RemovedKeys)).Select(k => new RemovedKeyLine(k, now))]; }
        catch (Exception e) when (e is not OutOfMemoryException) { Removed = []; }
        Changed(nameof(Removed));
        Changed(nameof(AnyRemoved));
    }

    public static string RemoveQuestion(HealthLine line) => Phrase.Count(line.Its.Removable.Count, $"Remove {string.Join(Phrase.Comma, line.Its.Removable)} from your Windows variables? OmniGraft keeps it encrypted on this PC, and you can put it back here. Programs that need it stop working with it.",
        $"Remove {string.Join(Phrase.Comma, line.Its.Removable)} from your Windows variables? OmniGraft keeps them encrypted on this PC, and you can put them back here. Programs that need them stop working with them.");

    public async Task RemoveAsync(HealthLine line)
    {
        try
        {
            await Task.Run(() => backend.RemoveKeys(line.Its.Removable));
            line.IsRemoved = true;
            line.Say(() => Phrase.Of("Removed. Programs that are open keep it until you open them again, OmniGraft too."));
        }
        catch (Exception e) when (e is not OutOfMemoryException) { line.Say(() => Problem.Describe(e, Phrase.Of("It couldn’t be removed."))); }
        await LookIntoRemovedAsync();
    }

    public static string CloseQuestion(HealthLine line) => Phrase.Of($"Leave the folders of {line.About} to your Windows user only? Other users of this PC, and programs that run as them, can’t open them any more. Administrators still can. To undo it, change the rights in the folder’s properties in Windows.");

    public async Task CloseAsync(HealthLine line)
    {
        line.Say(() => Phrase.Of("Changing the rights… With many files this takes a while."));
        try
        {
            await Task.Run(() => backend.CloseLogins(line.Its.Accounts));
            line.IsClosed = true;
            line.Say(() => Phrase.Of("Done. Other Windows users can’t read them any more."));
        }
        catch (Exception e) when (e is not OutOfMemoryException) { line.Say(() => HiddenNames.Said(Problem.Describe(e, Phrase.Of("The rights couldn’t be changed.")), Phrase.Of("The rights couldn’t be changed."))); }
    }

    public async Task<bool> PutBackAsync(RemovedKeyLine line)
    {
        line.Answer = "";
        try { await Task.Run(() => backend.PutKeyBack(line.Name, line.When)); }
        catch (Exception e) when (e is not OutOfMemoryException) { line.Answer = Problem.Describe(e, Phrase.Of("It couldn’t be put back.")); return false; }
        await LookIntoRemovedAsync();
        return true;
    }

    /// Steps that lead to another place of the window are the page's.
    public async Task GoAsync(HealthLine line)
    {
        line.Say(() => "");
        try { await Task.Run(() => backend.ShowHealthPlace(line.Its.Step!.Place, line.Its.File)); }
        catch (Exception e) when (e is not OutOfMemoryException) { line.Say(() => $"{HiddenNames.Said(Problem.Describe(e, Phrase.Of("It couldn’t be opened.")), Phrase.Of("It couldn’t be opened."))} {Curly(line.Its.Step!.Tell)}"); }
    }

    public void NamesChanged() { foreach (var line in lines) line.NamesChanged(); }

    /// Core and the command write straight ones.
    internal static string Curly(string text)
    {
        var made = text.ToCharArray();
        for (var i = 0; i < made.Length; i++) if (made[i] == '\'') made[i] = i == 0 || made[i - 1] is ' ' or '(' ? '‘' : '’';
        return new(made);
    }
}

internal partial interface IBackend
{
    /// Looks at this PC and asks the pages in HealthCheck.Addresses, without a sign-in.
    Task<HealthResult> CheckHealthAsync(Action<int> done, Action<Exception> failed, CancellationToken cancel);
    /// Opens a page of Windows, or a folder. It changes nothing.
    void ShowHealthPlace(HealthPlace place, string? file);
    /// Takes the rights to the accounts' folders from other Windows users.
    void CloseLogins(IReadOnlyList<Account> accounts);
    IReadOnlyList<RemovedKey> RemovedKeys();
    /// Out of the person's Windows variables, with a way back.
    void RemoveKeys(IReadOnlyList<string> names);
    void PutKeyBack(string name, DateTimeOffset at);
    /// Never waits, and never fails.
    void Log(LogEntry entry);
    /// Another number than before means that a line logged since then may be gone, or was never written.
    int LogRound { get; }
    /// Ends once what was logged is written, or soon.
    void EndLog();
    void ShowLogFolder();
    IReadOnlyList<string> LastOfLog(int lines);
}

internal sealed partial class LiveBackend
{
    private readonly ProblemLog problems = new(AccountStore.DefaultRoot, "app");
    private static readonly TimeSpan LogMayTake = TimeSpan.FromSeconds(1);

    public Task<HealthResult> CheckHealthAsync(Action<int> done, Action<Exception> failed, CancellationToken cancel) => HealthCheck.RunAsync(HealthSources.OfThisPc(() => store), done, cancel, failed);

    public void CloseLogins(IReadOnlyList<Account> accounts) { foreach (var account in accounts) LoginGuard.Close(account); }
    private RemovedKeys KeysOut => new(store.Root, new WindowsVariables());
    public IReadOnlyList<RemovedKey> RemovedKeys() => KeysOut.All();
    public void RemoveKeys(IReadOnlyList<string> names) => KeysOut.Remove(names, DateTimeOffset.Now);
    public void PutKeyBack(string name, DateTimeOffset at) => KeysOut.PutBack(name, at);

    public void ShowHealthPlace(HealthPlace place, string? file)
    {
        if (place is HealthPlace.OwnFolder) { ShowLeftFolder(store.Root); return; }
        if (place is HealthPlace.File) { Select(file!); return; }
        var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        using var process = Process.Start(place switch
        {
            // The first is only for the person's own ones. Windows asks for an administrator before the second.
            HealthPlace.Variables => new ProcessStartInfo(System.IO.Path.Combine(system, "rundll32.exe"), "sysdm.cpl,EditEnvironmentVariables"),
            HealthPlace.AllVariables => new ProcessStartInfo(System.IO.Path.Combine(system, "SystemPropertiesAdvanced.exe")) { UseShellExecute = true },
            _ => new ProcessStartInfo(place switch
            {
                HealthPlace.Network => "ms-settings:network-status", HealthPlace.Proxy => "ms-settings:network-proxy", HealthPlace.Clock => "ms-settings:dateandtime",
                HealthPlace.StartupApps => "ms-settings:startupapps", _ => throw new ArgumentOutOfRangeException(nameof(place)),
            }) { UseShellExecute = true },
        });
    }

    /// Explorer has rules of its own for quotes.
    private static void Select(string file)
    {
        if (!System.IO.File.Exists(file)) throw new GraftException(Phrase.Of("The file isn’t there any more."));
        using var process = Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{file}\""));
    }

    public void Log(LogEntry entry) => problems.Add(entry);
    public int LogRound => problems.Round;
    public void EndLog() => problems.Flush(LogMayTake);

    public void ShowLogFolder()
    {
        problems.Flush(LogMayTake);
        if (System.IO.File.Exists(problems.Place)) Select(problems.Place);
        else throw new GraftException(Phrase.Of("Nothing has been written yet."));
    }

    public IReadOnlyList<string> LastOfLog(int lines) { problems.Flush(LogMayTake); return problems.Last(lines); }
}
