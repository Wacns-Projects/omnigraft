using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>An account of another app that can take the conversation. Problem is why no terminal of it can open, and Caution what to know about how it starts.</summary>
internal sealed record HandOverTarget(Account Account, string Name, string Problem = "", string Caution = "") { public override string ToString() => Name; }

/// <summary>How much goes along: the last prompts with what followed them, or all for 0.</summary>
internal sealed record HandOverPart(int Prompts, string Text) { public override string ToString() => Text; }

/// <summary>Continues a conversation in another app: a record to read is saved in the folder of the project, a first message is copied, and a terminal is opened there. The person sends it.
/// Until HandOverAsync nothing is written, copied or opened. Used from the UI thread only.</summary>
internal sealed class HandOverModel : Observable
{
    /// More than this leaves little room for the work, or doesn't fit at all.
    internal const int Many = 100_000;
    private static readonly int[] Parts = [20, 5];

    private readonly IBackend backend;
    private readonly Chat chat;
    private readonly IReadOnlyList<StepRow> rows;
    private readonly HandOverLoss all;
    private readonly Func<DateTimeOffset> now;
    private readonly CancellationTokenSource closed = new();
    /// The prompts and replies with their whole text.
    private IReadOnlyList<ChatStep> said = [];
    private string text = "", name = "";
    private bool isRead, isSaved, isWorking, isLookingAtFolder;
    /// Where the last record is, and those before it.
    private string savedAs = "";
    private readonly List<string> left = [];
    private int looks;

    /// <param name="rows">The steps of the latest version.</param>
    public HandOverModel(IBackend backend, Chat chat, IReadOnlyList<StepRow> rows, int inOtherVersions, bool startsMidway, Func<DateTimeOffset> now)
    {
        (this.backend, this.chat, this.rows, this.now) = (backend, chat, rows, now);
        int Of(StepKind kind) => rows.Count(r => r.Step.Kind == kind);
        all = new(Of(StepKind.Command) + Of(StepKind.Result), Of(StepKind.Change), Of(StepKind.Picture), Of(StepKind.Thinking), rows.Count(r => r.Step.Kind == StepKind.Note && !r.Step.IsTyped), inOtherVersions, StartsMidway: startsMidway);
        folder = chat.Folder;
    }

    private string From => Providers.Label(chat.Home.Provider);

    public string State { get; private set => Set(ref field, value); } = "";
    public string Answer { get; private set => Set(ref field, value); } = "";

    public IReadOnlyList<HandOverTarget> Targets { get; private set; } = [];
    /// Why the button is off, when that is because of the account.
    public string TargetsText => !isRead ? "" : Target is not null ? Target.Problem : Targets.Count == 0 ? Phrase.Of("There is no account of another app yet. Add one under Accounts first.") : Phrase.Of("Choose the account that goes on with it.");
    public HandOverTarget? Target { get; set { if (field == value) return; field = value; (IsDone, Answer) = (false, ""); Changed(""); } }
    public string StartCaution => Target?.Caution ?? "";

    public IReadOnlyList<HandOverPart> Amounts { get; private set; } = [];
    private HandOverPart? amount;
    public HandOverPart? Amount { get => amount; set { if (value is null || value == amount) return; amount = value; Make(); } }

    private string folder;
    public string FolderText => HiddenNames.Folder(folder);
    public string FolderProblem { get; private set => Set(ref field, value); } = "";

    /// What the other app doesn't get.
    public IReadOnlyList<string> Lost { get; private set; } = [];
    public string Size { get; private set; } = "";
    public string Caution { get; private set; } = "";
    public string SecretsText { get; private set; } = "";
    /// What is written, or its beginning when that is very long.
    public string Preview { get; private set; } = "";
    public string PreviewText { get; private set; } = "";
    public string Message { get; private set; } = "";
    /// They aren't deleted, as a message that was sent already can need them.
    public string LeftText => left.Count == 0 ? "" : Phrase.Count(left.Count, $"An earlier record is still there: {Paths}. Delete it if the other app shouldn’t find it.",
        $"{Numbers.Count(left.Count):count} earlier records are still there: {Paths}. Delete them if the other app shouldn’t find them.");
    private string Paths => string.Join(", ", left.Select(HiddenNames.Folder));

    public bool IsWorking { get => isWorking; private set { isWorking = value; Changed(nameof(IsWorking)); Changed(nameof(CanChange)); Changed(nameof(CanHandOver)); } }
    public bool CanChange => isRead && !isWorking;
    public bool IsDone { get; private set; }
    public bool CanHandOver => isRead && !isLooking && !isLookingAtFolder && !isWorking && !IsDone && Target is { Problem.Length: 0 } && said.Count > 0 && folder.Length > 0 && FolderProblem.Length == 0;

    public async Task LoadAsync()
    {
        State = Phrase.Of("Reading the conversation…");
        try
        {
            var wanted = rows.Where(r => (r.Step.Kind is StepKind.Prompt or StepKind.Reply || r.Step.IsTyped) && r.Step.Text.Length > 0).Select(r => r.Step).ToList();
            var (accounts, whole, place) = await Task.Run(() => (Offered(), Whole(wanted), OwnFolder()));
            if (closed.IsCancellationRequested) return;
            said = whole;
            Targets = [.. accounts.Select(a => new HandOverTarget(a.Account, HiddenNames.FullName(a.Account), a.Problem, a.Caution))];
            Changed(nameof(Targets));
            Target = Targets.Count == 1 ? Targets[0] : null;
            var prompts = said.Count(s => s.Kind == StepKind.Prompt);
            Amounts = [new(0, Phrase.Of("The whole conversation")), .. Parts.Where(p => p < prompts).Select(p => new HandOverPart(p, Phrase.Of($"The last {Numbers.Count(p)} prompts and what followed")))];
            // The lists come before the choices, or the boxes would lose those.
            Changed(nameof(Amounts));
            amount = Amounts[0];
            (isRead, State) = (true, said.Count == 0 ? Phrase.Of("There are no prompts or replies in this conversation, so there is nothing to hand over.") : "");
            Make();
            await UseFolderAsync(place);
        }
        catch (OperationCanceledException) when (closed.IsCancellationRequested) { }
        catch (Exception e) { State = Problem.Describe(e, Phrase.Of("The conversation couldn’t be read, so it can’t be handed over.")); }
    }

    /// An account of the same app goes on with the conversation itself, which loses nothing. What was exported can't go on anywhere.
    private List<(Account Account, string Problem, string Caution)> Offered()
    {
        var problems = new Dictionary<Provider, string?>();
        string? ProblemOf(Provider app) => problems.TryGetValue(app, out var its) ? its : problems[app] = backend.CommandProblem(app);
        return [.. backend.Accounts().Where(a => a is { IsPlace: false, IsExport: false, LimitsOnly: false } && (chat.Home.IsExport || a.Provider != chat.Home.Provider))
            .Where(a => !a.IsDefault || ProblemOf(a.Provider) is null || backend.Installed(a.Provider)).Select(a => (a, ProblemOf(a.Provider) ?? "", CautionOf(a)))];
    }

    /// The person chose these options for their own words. Here come those of others.
    private string CautionOf(Account account)
    {
        try
        {
            var start = backend.StartOf(account);
            return StartOptions.Of(account.Provider, start.Options, start.Level).Warning is null ? ""
                : Phrase.Of("This account starts with options that can let it run commands without asking you. The record can repeat words from web pages that ask for something.");
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return Phrase.Of("OmniGraft couldn’t read the options this account starts with. They could let it run commands without asking you."); }
    }

    /// An agent's own copy of a project is often gone after its work, and the project is still there.
    private string OwnFolder()
    {
        try { return chat.Project != chat.Folder && backend.FolderProblem(chat.Folder) is not null && backend.FolderProblem(chat.Project) is null ? chat.Project : chat.Folder; }
        catch (Exception e) when (e is not OutOfMemoryException) { return chat.Folder; }
    }

    /// In one go through the record, as looking up each step by itself would take long. What is gone keeps its beginning.
    private List<ChatStep> Whole(List<ChatStep> wanted)
    {
        var cut = wanted.Where(s => s.IsCut).Select(s => s.Place).ToHashSet();
        var found = new Dictionary<StepPlace, string>();
        try
        {
            if (cut.Count > 0) backend.ReadWhole(chat, (step, _) => { if (cut.Remove(step.Place)) found[step.Place] = step.Text; return cut.Count > 0; }, new Progress<double>(), closed.Token);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return [.. wanted.Select(s => !s.IsCut ? s : found.TryGetValue(s.Place, out var its) ? s with { Text = its, IsCut = false } : s with { Text = s.Text + "…" })
            // Often such a command is all that was asked for.
            .Select(s => s.IsTyped ? s with { Kind = StepKind.Prompt } : s)];
    }

    public async Task UseFolderAsync(string chosen)
    {
        // The window for choosing one can still be open when the work begins.
        if (isWorking) return;
        var mine = ++looks;
        isLookingAtFolder = true;
        Changed(nameof(CanHandOver));
        // Such as /home/me/shop. There is nothing to write a path in here, as the usual words ask for.
        var isOfOtherSystem = chosen.Length > 0 && chosen == chat.Folder && chosen is not [_, ':', ..] && !chosen.Replace('/', '\\').StartsWith(@"\\", StringComparison.Ordinal);
        string? problem = null;
        try { if (isOfOtherSystem) problem = Phrase.Of($"{chosen} isn’t on a drive of this PC. Choose the folder in which the work goes on."); else if (chosen.Length > 0) problem = await Task.Run(() => backend.FolderProblem(chosen)); }
        catch (Exception e) { problem = Problem.Describe(e, Phrase.Of("The folder couldn’t be looked at.")); }
        if (mine != looks || closed.IsCancellationRequested) return;
        isLookingAtFolder = false;
        if (chosen != folder)
        {
            (folder, IsDone, Answer) = (chosen, false, "");
            // A file is where it was saved, so another folder needs another one.
            if (isSaved) Make();
        }
        FolderProblem = chosen.Length == 0 ? Phrase.Of("The conversation names no folder. Choose the one in which the work goes on.")
            : problem is null ? "" : HiddenNames.Said(problem, Phrase.Of("This folder can’t be used. Choose another one."));
        Changed("");
    }

    /// Everything that depends on how much goes along. The file gets exactly this text.
    private void Make()
    {
        var steps = amount is { Prompts: > 0 } its && said.Where(s => s.Kind == StepKind.Prompt).TakeLast(its.Prompts).FirstOrDefault() is { } first ? said.SkipWhile(s => s != first).ToList() : said;
        var loss = all with { Earlier = said.Count(s => s.Kind == StepKind.Prompt) - steps.Count(s => s.Kind == StepKind.Prompt), Cut = steps.Count(s => s.IsCut) };
        if (isSaved) left.Add(savedAs);
        (text, name, isSaved, IsDone, Answer) = (HandOver.Write(chat.Home.Provider, steps, loss, now()), HandOver.NameFor(chat.Home.Provider, now()), false, false, "");
        Message = HandOver.Message(chat.Home.Provider, name);
        Lost = [.. LinesOf(loss)];
        var tokens = HandOver.Tokens(text);
        Size = Phrase.Of($"About {Wording.Tokens(tokens)} tokens. They count toward the limits of the account you choose.");
        Caution = tokens > Many ? Phrase.Of("This is a lot. It may not fit into the other app, or leave little room for the work. Hand over fewer prompts if you can.") : "";
        Looking = LookForSecretsAsync(steps, ++makes);
        Preview = ChatModel.Start(text, ChatModel.LongestShown);
        PreviewText = Preview.Length < text.Length ? Phrase.Of("Only the beginning is shown here. The rest goes along too.") : "";
        Changed("");
    }

    private int makes;
    private bool isLooking;
    /// The last look for secrets.
    internal Task Looking { get; private set; } = Task.CompletedTask;

    /// The button waits for it, as a warning is of no use afterwards.
    private async Task LookForSecretsAsync(IReadOnlyList<ChatStep> steps, int mine)
    {
        (isLooking, SecretsText) = (true, "");
        string found;
        try
        {
            var secrets = await Task.Run(() => backend.SecretsIn(chat, steps));
            found = secrets > 0 ? Phrase.Count(secrets, $"OmniGraft found what looks like a key or password in it.", $"OmniGraft found what looks like {Numbers.Count(secrets):count} keys or passwords in it.") : "";
        }
        catch (Exception) { found = Phrase.Of("The search for keys and passwords didn’t work."); }
        if (mine != makes) return;
        (isLooking, SecretsText) = (false, found);
        Changed("");
    }

    private IEnumerable<string> LinesOf(HandOverLoss loss)
    {
        if (loss.Earlier > 0) yield return Phrase.Count(loss.Earlier, $"1 earlier prompt with its replies", $"{Numbers.Count(loss.Earlier):count} earlier prompts with their replies");
        if (loss.Commands > 0) yield return Phrase.Count(loss.Commands, $"1 command with its result", $"{Numbers.Count(loss.Commands):count} commands with their results");
        if (loss.Changes > 0) yield return Phrase.Count(loss.Changes, $"The list of 1 file change. The file itself stays as it is", $"The list of {Numbers.Count(loss.Changes):count} file changes. The files themselves stay as they are");
        if (loss.Pictures > 0) yield return Phrase.Count(loss.Pictures, $"1 picture", $"{Numbers.Count(loss.Pictures):count} pictures");
        if (loss.Thinking > 0) yield return Phrase.Count(loss.Thinking, $"1 step of thinking", $"{Numbers.Count(loss.Thinking):count} steps of thinking");
        if (loss.Notes > 0) yield return Phrase.Count(loss.Notes, $"1 note that the app added", $"{Numbers.Count(loss.Notes):count} notes that the app added");
        if (loss.OtherVersions > 0) yield return Phrase.Count(loss.OtherVersions, $"1 step that is only in other versions", $"{Numbers.Count(loss.OtherVersions):count} steps that are only in other versions");
        if (loss.StartsMidway) yield return Phrase.Of("The beginning, which isn’t on this PC any more");
        if (loss.Cut > 0) yield return Phrase.Count(loss.Cut, $"The end of 1 long text, which isn’t on this PC any more", $"The end of {Numbers.Count(loss.Cut):count} long texts, which isn’t on this PC any more");
        yield return Phrase.Of($"Open tasks, tools, permissions and memory of {From}");
    }

    /// Each step only after the one before, and what goes wrong says what is done already. A second try goes on with the same file.
    public async Task HandOverAsync(Action<string> copy)
    {
        if (!CanHandOver) return;
        var (to, there, message) = (Target!, folder, Message);
        (IsWorking, Answer) = (true, "");
        try
        {
            if (!isSaved)
            {
                try
                {
                    await Task.Run(() =>
                    {
                        // Known now, so nothing is written for it.
                        if (backend.CommandProblem(to.Account.Provider) is { } missing) throw new GraftException(missing);
                        backend.SaveHandOver(there, name, text);
                    });
                }
                catch (Exception e)
                {
                    Answer = Phrase.Of($"Nothing was handed over. {HiddenNames.Said(Problem.Describe(e, Phrase.Of("The record couldn’t be saved in this folder.")), Phrase.Of("The record couldn’t be saved in this folder."))}");
                    return;
                }
                (isSaved, savedAs) = (true, Path.Combine(there, HandOver.Folder, name));
            }
            // The window was closed meanwhile, and nobody waits for a terminal any more.
            if (closed.IsCancellationRequested) return;
            try { copy(message); }
            catch (Exception) { Answer = Phrase.Of("The record is saved, but the message couldn’t be copied. Another app may be using the clipboard. No terminal was opened. Try again."); return; }
            try { await Task.Run(() => backend.OpenTerminal(to.Account, there)); }
            catch (Exception e)
            {
                Answer = Phrase.Of($"The record is saved and the message is copied, but no terminal was opened. {HiddenNames.Said(Problem.Describe(e, Phrase.Of("The terminal couldn’t be opened.")), Phrase.Of("The terminal couldn’t be opened."))}");
                return;
            }
            IsDone = true;
            Answer = Phrase.Of($"A terminal of {to.Name} opens. When it is ready, paste the message with Ctrl+V and press Enter. The other app gets nothing before that.");
        }
        finally { IsWorking = false; Changed(nameof(IsDone)); }
    }

    public void CopyAgain(Action<string> copy)
    {
        try { copy(Message); Answer = Phrase.Of("Copied the message. Paste it in the terminal and press Enter."); }
        catch (Exception) { Answer = Phrase.Of("The message couldn’t be copied. Another app may be using the clipboard."); }
    }

    public void Close() => closed.Cancel();
}
