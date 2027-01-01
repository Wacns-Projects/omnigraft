using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using OmniGraft.Core;

namespace OmniGraft.App;

internal enum AskKind { Permission, Questions, Plan, Hold }

/// <summary>One part of what is asked for, as it is shown.</summary>
internal sealed record AskField(string Name, string Text)
{
    /// A screen reader reads the text itself.
    public override string ToString() => Name;
}

/// <summary>One choice of a question. Of a single choice, only one can be on.</summary>
internal sealed class AskOption(AskQuestion question, string label, string about, string preview) : Observable
{
    private bool isChosen;
    public string Label => label;
    public string Shown => AskModel.Marked(label);
    public string About => AskModel.Marked(about);
    /// A sketch or some code that tells it from the others.
    /// Its gaps draw something, and wrap where they are too wide for the window.
    public string Preview => AskModel.Marked(preview, gap: 200);
    public string PreviewSpoken => Phrase.Of($"Sketch of {Shown}");
    /// Buttons of one group turn each other off, also those that aren't shown because several can be chosen.
    public string Group { get; } = question.IsMultiple ? Guid.NewGuid().ToString("N") : question.Group;
    public int Length => label.Length + about.Length + preview.Length;
    public bool IsSingle => !question.IsMultiple;
    public bool IsMultiple => question.IsMultiple;
    public bool IsChosen { get => isChosen; set { Set(ref isChosen, value); question.Chosen(this); } }
    public override string ToString() => Shown;
}

internal sealed class AskQuestion
{
    private readonly Action changed;
    public string Text { get; }
    public string Shown => AskModel.Marked(Text);
    /// A word or two on what it is about.
    public string Header { get; }
    public string Group { get; } = Guid.NewGuid().ToString("N");
    public bool IsMultiple { get; }
    public IReadOnlyList<AskOption> Options { get; }
    public string Hint => IsMultiple ? Phrase.Of("You can choose several.") : "";
    /// Claude Code wants several joined like this.
    public string Answer => string.Join(", ", Options.Where(o => o.IsChosen).Select(o => o.Label));

    public AskQuestion(string text, string header, bool isMultiple, IEnumerable<(string Label, string About, string Preview)> options, Action changed)
    {
        (Text, Header, IsMultiple, this.changed) = (text, AskModel.Marked(header, 100), isMultiple, changed);
        Options = options.Select(o => new AskOption(this, o.Label, o.About, o.Preview)).ToList();
    }

    public void Chosen(AskOption option)
    {
        if (!IsMultiple && option.IsChosen) foreach (var other in Options.Where(o => o != option && o.IsChosen)) other.IsChosen = false;
        changed();
    }

    public override string ToString() => Shown;
}

/// <summary>What Claude Code or Codex asks for, and the person's answer. Everything that comes from the agent is shown as it is, with what
/// can't be seen marked, and nothing can be allowed in the first second or before all of it was on screen.</summary>
internal sealed class AskModel : Observable
{
    /// More than anybody reads.
    internal const int Longest = 200_000;
    private readonly HookRequest request;
    /// Asked each time, as the names can be hidden while the window is open.
    private readonly Func<string> account;
    private readonly string chat;
    private readonly TaskCompletionSource<HookAnswer> answered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly DateTimeOffset? until;
    private readonly Func<DateTimeOffset> now;
    private bool isUnlocked, isSeen;
    /// What is said once the person has answered Codex, or null before that.
    private string? said;
    private string feedback = "";

    public AskKind Kind { get; }
    public Provider App => request.App;
    private bool IsCodex => request.App == Provider.ChatGpt && Kind != AskKind.Hold;
    private string Who => request.App == Provider.ChatGpt ? "Codex" : "Claude";
    public string Title => IsCodex ? Phrase.Of("Codex asks for permission") : Kind switch { AskKind.Questions => Phrase.Of("Claude has a question for you"), AskKind.Plan => Phrase.Of("Claude has a plan"), AskKind.Hold => Phrase.Of($"{Who} wants to start a helper agent"), _ => Phrase.Of("Claude asks for permission") };
    public string Heading => IsCodex ? request.Tool == "Bash" ? Phrase.Of("It wants to run this command:") : Phrase.Of("It wants to change files with this patch:") : Kind switch { AskKind.Questions => "", AskKind.Plan => Phrase.Of("This is what it wants to do:"), AskKind.Hold => Phrase.Of("A helper uses up the same limits. This is its task:"), _ => Phrase.Of($"It wants to use {Marked(request.Tool, 200)}:") };
    /// For a screen reader, because the window takes no focus that would make it read the title.
    public string Spoken => string.Join(" ", new[] { Title + ".", AccountLine + ".", LowLine, Heading }.Where(t => t.Length > 0));
    /// Beside what the agent wrote, and never mixed with it.
    public string AccountLine => Phrase.Of($"Account: {Marked(account(), 100)}");
    /// That of the session, and nothing says that the command runs there.
    public string FolderLine => !IsCodex && request.Folder.Length > 0 ? Phrase.Of($"Folder: {Marked(HiddenNames.Folder(request.Folder), 300)}") : "";
    public string ChatLine => chat.Length > 0 ? Phrase.Of($"Conversation: {Marked(HiddenNames.Own(chat), 200)}") : "";
    /// What is asked stays as it is, since nobody should allow what they can't read.
    public void NamesChanged() { foreach (var line in new[] { nameof(AccountLine), nameof(FolderLine), nameof(ChatLine), nameof(Spoken) }) Changed(line); }
    public string HelperLine { get; }
    public string ServerLine { get; }
    public string SecretLine { get; }
    /// Which limits are low. Only before a helper agent starts.
    public string LowLine { get; } = "";
    /// What Codex doesn't tell. Its own question can say more.
    public string UnknownLine => !IsCodex ? "" : request.Tool == "Bash"
        ? Phrase.Of("Codex doesn’t say in which folder or shell this runs. It also doesn’t say whether it runs outside the sandbox, with network access or with more folders, so assume that it does.")
        : Phrase.Of("Codex doesn’t say which folder the names belong to. It also doesn’t say whether this runs outside the sandbox, with network access or with more folders, so assume that it does.");
    public IReadOnlyList<AskField> Fields { get; } = [];
    public IReadOnlyList<AskQuestion> Questions { get; } = [];
    public bool HasQuestions => Kind == AskKind.Questions;
    public bool IsPlan => Kind == AskKind.Plan;
    public bool IsTooLong { get; }

    public string AllowText => Kind switch { AskKind.Questions => Phrase.Of("Send answers"), AskKind.Plan => Phrase.Of("Approve plan"), AskKind.Hold => Phrase.Of("Start it", "a helper agent"), _ => Phrase.Of("Allow once") };
    public string DenyText => Kind switch { AskKind.Plan => Phrase.Of("Keep planning"), AskKind.Hold => Phrase.Of("Hold it back", "a helper agent"), _ => Phrase.Of("Deny") };
    /// There is no question elsewhere to go back to.
    public bool HasBack => Kind != AskKind.Hold;
    public string BackText => Phrase.Of($"Answer in {Who}");
    public string BackTip => IsCodex ? Phrase.Of("Closes this window. Codex then asks in its own") : Phrase.Of("Closes this window. Claude goes on asking in its own");
    public string ScrollerName => Phrase.Of($"What {Who} asks for");
    /// Moves on with each second, so it is never read out by itself.
    public string Footer => Kind == AskKind.Hold ? $"{Waits} {Phrase.Of("Your answer counts for this session for 10 minutes.")}" : !IsCodex ? Phrase.Of("You can also answer in its own window. The first answer counts.") : IsAnswered ? ""
        : until is { } end && (int)Math.Ceiling((end - now()).TotalSeconds) is var left and > 0 ? Phrase.Count(left, $"This window closes in 1 second. Codex asks after that.", $"This window closes in {Numbers.Count(left):count} seconds. Codex asks after that.") : Phrase.Of("This window closes now. Codex asks after that.");
    private string Waits => until is { } end && (int)Math.Ceiling((end - now()).TotalSeconds) is var left and > 0
        ? Phrase.Count(left, $"The helper starts by itself in 1 second.", $"The helper starts by itself in {Numbers.Count(left):count} seconds.") : Phrase.Of("The helper starts by itself now.");
    public bool HasCountdown => until is not null;
    public void Tick() => Changed(nameof(Footer));
    /// When it came.
    public DateTimeOffset Began { get; }
    /// Codex was answered. The window stays for a moment to say what came of that.
    public bool IsAnswered => said is not null;
    public bool CanGoBack => !IsAnswered;
    /// It is known what came of it.
    public bool IsTold { get; private set; }
    /// Outcome is why the answer wasn't used, or "". Another entry of the person's can still say no, or have Codex ask.
    public void Tell(string outcome)
    {
        (said, IsTold) = (outcome.Length > 0 ? outcome : Phrase.Of("Sent. If Codex still asks, answer there."), true);
        Changed("");
    }
    public bool CanDeny => isUnlocked && !IsAnswered;
    public bool HasDeny => Kind != AskKind.Questions;
    public bool CanAllow => !IsAnswered && isUnlocked && isSeen && !IsTooLong && !HasFeedback && Questions.All(q => q.Answer.Length > 0);
    /// Why the answer isn't possible yet, beside its button.
    public string Hint => said is not null ? said : IsTooLong ? $"{Phrase.Of("This is too long to show here in full.")} {Phrase.Of($"Answer in {Who}.")}" : !isSeen ? Phrase.Of("Scroll through all of it first.") : Kind switch
    {
        AskKind.Questions when !CanAllow && isUnlocked => Phrase.Of("Answer each question first."),
        AskKind.Plan when HasFeedback => Phrase.Of($"What you wrote goes along with “{DenyText}”. Clear it to approve the plan."),
        AskKind.Plan => Phrase.Of("Once approved, Claude goes on by itself and may change files."),
        _ => "",
    };
    /// What the agent is told when the plan isn't good yet.
    public string Feedback { get => feedback; set { feedback = value; Changed(nameof(CanAllow)); Changed(nameof(Hint)); } }
    private bool HasFeedback => !string.IsNullOrWhiteSpace(feedback);
    public Task<HookAnswer> Answered => answered.Task;
    /// The person approved, but the plan is another one by now, so Claude Code still waits.
    public bool CouldNotApprove { get; private set; }
    /// Claude Code doesn't say which of several it got an answer to.
    public string SeveralLine { get; private set; } = "";
    public void IsOneOfSeveral()
    {
        SeveralLine = Phrase.Of("Claude Code asked several things at once. If you already answered this one there, your answer here changes nothing.");
        Changed(nameof(SeveralLine));
    }

    private AskModel(HookRequest request, AskKind kind, Func<string> account, string chat, DateTimeOffset? until, Func<DateTimeOffset>? now, string low = "")
    {
        (this.request, Kind, this.account, this.chat, this.until, this.now) = (request, kind, account, chat, until, now ?? (() => DateTimeOffset.Now));
        Began = this.now();
        HelperLine = IsCodex ? request.HelperId.Length > 0 ? Phrase.Of("Asked by a helper agent of this session") : "" : request.Helper.Length > 0 ? Phrase.Of($"Asked by a helper agent of the kind “{Marked(request.Helper, 100)}”") : "";
        ServerLine = !request.Tool.StartsWith("mcp__") ? "" : request.Server.Length > 0 && request.Source.Length > 0
            ? Phrase.Of($"From the MCP server “{Marked(request.Server, 100)}”, set up in: {Marked(request.Source, 100)}") : Phrase.Of("From an MCP server. Claude Code doesn’t say where that comes from.");
        if (kind == AskKind.Questions) Questions = Read(request.Input, () => { Changed(nameof(CanAllow)); Changed(nameof(Hint)); })!;
        else if (IsCodex) Fields = [new(request.Tool == "Bash" ? Phrase.Of("Command", "what the agent wants to run") : Phrase.Of("Patch", "what the agent wants to run"), request.Input.GetProperty("command").GetString()!),
            .. request.Input.TryGetProperty("description", out var reason) && reason.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(reason.GetString()) ? new[] { new AskField(Phrase.Of("Reason, in Codex’s own words"), reason.GetString()!) } : []];
        else if (kind == AskKind.Hold)
        {
            // Only to tell which one it is. Nothing here gets any rights, so the start is enough.
            string Said(params string[] names) => names.Select(n => request.Input.TryGetProperty(n, out var its) && its.ValueKind == JsonValueKind.String ? its.GetString()!.Trim() : "").FirstOrDefault(t => t.Length > 0) ?? "";
            var (task, about, type) = (Said("prompt", "message"), Said("description"), Said("subagent_type", "agent_type"));
            Fields = new AskField[] { new(Phrase.Of("Task", "of a helper agent"), string.Join("\n", new[] { about, ChatModel.Start(task, LongestTask) + (task.Length > LongestTask ? "…" : "") }.Where(t => t.Length > 0))), new(Phrase.Of("Kind of helper"), ChatModel.Start(type, 100)) }.Where(f => f.Text.Length > 0).ToList();
            (LowLine, isSeen) = (low, true);
        }
        else Fields = kind == AskKind.Plan ? [new(Phrase.Of("Plan", "what the agent wants to do"), request.Input.GetProperty("plan").GetString()!)] : request.Input.EnumerateObject().Select(p => new AskField(p.Name, p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString()! : Written(p.Value))).ToList();
        IsTooLong = Fields.Sum(f => (long)f.Text.Length) > Longest;
        var secrets = kind == AskKind.Permission && !IsTooLong ? Fields.SelectMany(f => AgentGuard.SecretsIn(f.Text)).Distinct(StringComparer.OrdinalIgnoreCase).Take(5).ToList() : [];
        SecretLine = secrets.Count > 0 ? Phrase.Of($"Names a file that can hold secrets: {Marked(string.Join(Phrase.Comma, secrets), 300)}") : "";
        Fields = IsTooLong ? [] : Fields.Select(f => new AskField(Marked(f.Name, 100), Marked(f.Text))).ToList();
    }

    private const int LongestTask = 300;
    /// Before a helper agent starts, with what is low.
    public static AskModel OfHelper(HookRequest request, Func<string> account, string low, DateTimeOffset? until = null, Func<DateTimeOffset>? now = null) => new(request, AskKind.Hold, account, "", until, now, low);

    /// Null when it is nothing that can be shown and answered faithfully here.
    public static AskModel? Of(HookRequest request, Func<string> account, string chat = "", DateTimeOffset? until = null, Func<DateTimeOffset>? now = null) => request.Tool switch
    {
        _ when request.App == Provider.ChatGpt => request.Tool is "Bash" or "apply_patch" && request.Input.TryGetProperty("command", out var command) && command.ValueKind == JsonValueKind.String ? new(request, AskKind.Permission, account, chat, until, now) : null,
        "AskUserQuestion" => Read(request.Input, () => { }) is null ? null : new(request, AskKind.Questions, account, chat, until, now),
        "ExitPlanMode" => request.Input.TryGetProperty("plan", out var plan) && plan.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(plan.GetString()) ? new(request, AskKind.Plan, account, chat, until, now) : null,
        _ => new(request, AskKind.Permission, account, chat, until, now),
    };

    internal static List<AskQuestion>? Read(JsonElement input, Action changed)
    {
        static string? Text(JsonElement of, string name) => of.ValueKind == JsonValueKind.Object && of.TryGetProperty(name, out var its) && its.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(its.GetString()) ? its.GetString() : null;
        if (!input.TryGetProperty("questions", out var all) || all.ValueKind != JsonValueKind.Array || all.GetArrayLength() is 0 or > 10) return null;
        var read = new List<AskQuestion>();
        foreach (var its in all.EnumerateArray())
        {
            if (Text(its, "question") is not { } question || !its.TryGetProperty("options", out var options) || options.ValueKind != JsonValueKind.Array || options.GetArrayLength() is 0 or > 20) return null;
            var labels = options.EnumerateArray().Select(o => (Label: Text(o, "label") ?? "", About: Text(o, "description") ?? "", Preview: Text(o, "preview") ?? "")).ToList();
            // Answers go by the words, so those have to be there and differ.
            if (labels.Any(l => l.Label.Length == 0) || labels.DistinctBy(l => l.Label).Count() < labels.Count || read.Any(r => r.Text == question)) return null;
            read.Add(new(question, Text(its, "header") ?? "", its.TryGetProperty("multiSelect", out var several) && several.ValueKind == JsonValueKind.True, labels, changed));
        }
        return read.Sum(q => q.Text.Length + q.Options.Sum(o => o.Length)) > Longest ? null : read;
    }

    private static readonly JsonSerializerOptions Spread = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    internal static string Written(JsonElement value) => JsonSerializer.Serialize(value, Spread);

    /// A click that was meant for something else can't answer.
    public void Unlock() { isUnlocked = true; Changed(""); }

    /// All of it was on screen.
    public void SeenAll() { if (isSeen) return; isSeen = true; Changed(""); }

    public void Allow()
    {
        if (!CanAllow) return;
        // Claude Code reads the plan from its file again, which somebody else may have changed meanwhile.
        if (Kind == AskKind.Plan && !IsPlanAsShown()) { CouldNotApprove = true; Finish(HookAnswer.None); return; }
        Finish(new(HookDecision.Allow, Answers: Kind == AskKind.Questions ? Questions.ToDictionary(q => q.Text, q => q.Answer) : null));
    }

    public void Deny()
    {
        if (!CanDeny || !HasDeny) return;
        Finish(new(HookDecision.Deny, Kind == AskKind.Hold ? "Little of this account's limits is left, so the user held this helper agent back in OmniGraft. Start no other one for now. Do the work yourself in small steps, or stop and tell the user what is still open." : Kind != AskKind.Plan ? "" : HasFeedback ? $"The user wants to keep planning, and wrote in OmniGraft: {feedback.Trim()}" : "The user wants to keep planning."));
    }

    /// Claude Code goes on asking by itself.
    public void HandBack() => Finish(HookAnswer.None);

    private void Finish(HookAnswer answer)
    {
        var isSent = IsCodex && answer.Do != HookDecision.None;
        // Codex can give up at the same moment, and then only one of the two may count.
        lock (answered)
        {
            if (answered.Task.IsCompleted) return;
            // Before anybody gets the answer, or this could take the place of what came of it.
            if (isSent) said = Phrase.Of("Sending…");
            answered.TrySetResult(answer);
        }
        if (isSent) Changed("");
    }

    private bool IsPlanAsShown()
    {
        if (!request.Input.TryGetProperty("planFilePath", out var its) || its.ValueKind != JsonValueKind.String) return true;
        var file = its.GetString()!;
        // Not one on another PC, which would be told who asks.
        if (!Path.IsPathFullyQualified(file) || file.StartsWith(@"\\") || file.StartsWith("//")) return false;
        try { return new FileInfo(file).Length <= 4 * Longest && File.ReadAllText(file).ReplaceLineEndings("\n").Trim() == request.Input.GetProperty("plan").GetString()!.ReplaceLineEndings("\n").Trim(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
    }

    /// The text with everything named that couldn't be seen, or that changes how the rest looks. Long gaps are folded, so that nothing hides behind one.
    internal static string Marked(string text, int longest = int.MaxValue, int gap = 20)
    {
        var (all, spaces, tabs) = (new StringBuilder(), 0, false);
        void Gap()
        {
            var amount = $"{spaces}";
            if (spaces > gap) all.Append($"⟨{(tabs ? Phrase.Count(spaces, $"1 space or tab", $"{amount:count} spaces and tabs") : Phrase.Count(spaces, $"1 space", $"{amount:count} spaces"))}⟩"); else if (spaces > 0) all.Append(' ', spaces);
            (spaces, tabs) = (0, false);
        }
        var lines = text.Replace("\r\n", "\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var empty = 0;
            while (i + empty < lines.Length && lines[i + empty].All(c => c is ' ' or '\t')) empty++;
            if (i > 0) all.Append('\n');
            var gone = $"{empty}";
            if (empty > 3) { all.Append($"⟨{Phrase.Count(empty, $"1 empty line", $"{gone:count} empty lines")}⟩"); i += empty - 1; continue; }
            foreach (var rune in lines[i].EnumerateRunes())
            {
                if (rune.Value is ' ') { spaces++; continue; }
                if (rune.Value is '\t') { spaces += 4; tabs = true; continue; }
                Gap();
                if (IsHidden(rune)) all.Append($"⟨U+{rune.Value:X4}⟩"); else all.Append(rune);
            }
            Gap();
            if (all.Length > longest) break;
        }
        // Names stay on one line, so that they can't look like a line of ours.
        if (longest == int.MaxValue) return all.ToString();
        all.Replace('\n', '⏎');
        return all.Length > longest ? all.ToString(0, char.IsHighSurrogate(all[longest - 2]) ? longest - 2 : longest - 1) + "…" : all.ToString();
    }

    private static bool IsHidden(Rune rune) => Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
            or UnicodeCategory.SpaceSeparator or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned or UnicodeCategory.Surrogate
        // Letters without a shape, half a character, and signs that only change the one before.
        || rune.Value is 0x115F or 0x1160 or 0x3164 or 0xFFA0 or 0x2800 or 0xFFFD or 0x034F or (>= 0xFE00 and <= 0xFE0E) or (>= 0xE0100 and <= 0xE01EF);
}
