using System.Text.Json;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A button under what an agent asks.</summary>
internal sealed class LiveAskButton(LiveAsk ask, LiveAnswer its) : Observable
{
    private const int Longest = 200;
    /// What can't be read whole can't be agreed to for more than once.
    public static bool IsCut(LiveAnswer its) => AskModel.Marked(its.Name) != AskModel.Marked(its.Name, Longest);
    public LiveAnswer Its => its;
    public string Text => its.Kind switch
    {
        // In the agent's own words, as they say how far it goes, and there can be several of a kind.
        _ when its.Name.Length > 0 && !ask.HasQuestions => AskModel.Marked(its.Name, Longest),
        LiveAnswerKind.Deny => Phrase.Of("Deny"),
        LiveAnswerKind.AllowMore => Phrase.Of("Allow for this conversation"),
        _ => ask.HasQuestions ? Phrase.Of("Send answers") : Phrase.Of("Allow once"),
    };
    public bool CanPress => its.Kind == LiveAnswerKind.Deny ? ask.CanDeny : ask.CanAllow;
    public void Look() => Changed(nameof(CanPress));
}

/// <summary>What an agent asks in a conversation that is held here. As in the window for Claude Code and Codex, everything is shown as it is with what can't be seen marked, and
/// nothing can be allowed in the first second or before all of it was on screen.</summary>
internal sealed class LiveAsk : Observable
{
    private readonly LiveQuestion its;
    private bool isUnlocked, isSeen, isSent;

    public LiveAsk(LiveQuestion its, string who, bool hearsWhy)
    {
        (this.its, HearsWhy) = (its, hearsWhy);
        Questions = its.IsForPerson ? AskModel.Read(its.Input, Look) ?? [] : [];
        // A question that can't be shown whole can only be declined.
        IsUnclear = its.IsForPerson && Questions.Count == 0;
        Title = HasQuestions ? Phrase.Of($"{who} has a question for you") : its.Tool is "ExitPlanMode" ? Phrase.Of($"{who} has a plan") : Phrase.Of($"{who} asks for permission");
        var fields = HasQuestions ? [] : its.Input.ValueKind == JsonValueKind.Object ? its.Input.EnumerateObject().Select(p => new AskField(p.Name, p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString()! : AskModel.Written(p.Value))).ToList()
            : [new(Phrase.Of("What it says"), AskModel.Written(its.Input))];
        // A long name is often the command itself.
        if (!HasQuestions && AskModel.Marked(its.Tool) != AskModel.Marked(its.Tool, 200)) fields.Insert(0, new(Phrase.Of("What it says"), its.Tool));
        IsTooLong = fields.Sum(f => (long)f.Text.Length) > AskModel.Longest;
        var secrets = IsTooLong ? [] : fields.SelectMany(f => AgentGuard.SecretsIn(f.Text)).Distinct(StringComparer.OrdinalIgnoreCase).Take(5).ToList();
        SecretLine = secrets.Count > 0 ? Phrase.Of($"Names a file that can hold secrets: {AskModel.Marked(string.Join(Phrase.Comma, secrets), 300)}") : "";
        Fields = IsTooLong ? [] : fields.Select(f => new AskField(AskModel.Marked(f.Name, 100), AskModel.Marked(f.Text))).ToList();
        Buttons = its.Answers.OrderBy(a => a.Kind switch { LiveAnswerKind.Allow => 0, LiveAnswerKind.Deny => 1, _ => 2 }).Where(a => !its.IsForPerson || a.Kind != LiveAnswerKind.AllowMore).Where(a => a.Kind != LiveAnswerKind.AllowMore || !LiveAskButton.IsCut(a)).Select(a => new LiveAskButton(this, a)).ToList();
    }

    public string Id => its.Id;
    public string Title { get; }
    public string ToolLine => HasQuestions ? "" : Phrase.Of($"Tool: {AskModel.Marked(its.Tool, 200)}");
    public string FolderLine => its.Folder.Length > 0 ? Phrase.Of($"Folder: {AskModel.Marked(HiddenNames.Folder(its.Folder), 300)}") : "";
    /// Never mixed with what OmniGraft says.
    public string ReasonLine => its.Reason.Length > 0 ? Phrase.Of($"In the agent’s own words: {AskModel.Marked(its.Reason, 1000)}") : "";
    public string HelperLine => its.IsOfHelper ? Phrase.Of("Asked by a helper agent of this conversation") : "";
    public string SecretLine { get; }
    public IReadOnlyList<AskField> Fields { get; }
    public IReadOnlyList<AskQuestion> Questions { get; }
    public IReadOnlyList<LiveAskButton> Buttons { get; }
    public bool HasQuestions => Questions.Count > 0;
    public bool IsTooLong { get; }
    private bool IsUnclear { get; }
    public bool HearsWhy { get; }
    /// Goes along with a no.
    public string Why { get; set { Set(ref field, value); Look(); } } = "";
    public string WhyName => Phrase.Of("What should it do instead? (optional, goes along with Deny)");

    public bool CanDeny => isUnlocked && !isSent;
    public bool CanAllow => CanDeny && isSeen && !IsTooLong && !IsUnclear && string.IsNullOrWhiteSpace(Why) && Questions.All(q => q.Answer.Length > 0);
    public string Hint => IsTooLong ? Phrase.Of("This is too long to show here in full, so it can only be denied.") : IsUnclear ? Phrase.Of("This question can’t be shown here in full, so it can only be denied.")
        : !isSeen ? Phrase.Of("Scroll through all of it first.") : !string.IsNullOrWhiteSpace(Why) ? Phrase.Of("What you wrote goes along with “Deny”. Clear it to allow this.")
        : isUnlocked && !Questions.All(q => q.Answer.Length > 0) ? Phrase.Of("Answer each question first.") : "";
    public IReadOnlyDictionary<string, string>? Answers => HasQuestions ? Questions.ToDictionary(q => q.Text, q => q.Answer) : null;

    /// A click that was meant for something else can't answer.
    public bool IsUnlocked => isUnlocked;
    public void Unlock() { isUnlocked = true; Look(); }
    public void Lock() { if (!isUnlocked) return; isUnlocked = false; Look(); }
    public void SeenAll() { if (isSeen) return; isSeen = true; Look(); }
    public void Sent(bool isSent) { this.isSent = isSent; Look(); }
    private void Look()
    {
        Changed(nameof(Hint));
        foreach (var button in Buttons ?? []) button.Look();
    }
}
