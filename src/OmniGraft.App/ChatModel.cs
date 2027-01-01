using System.Windows.Media.Imaging;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>The text of one step. Closed it shows the first lines, and open the whole text, where a part can be selected.</summary>
internal sealed class StepText(ChatStep step) : Observable
{
    public ChatStep Step => step;
    public bool IsOpen { get; private set; }
    /// "" while it is closed, so that a long text isn't kept for a step nobody looks at.
    public string Whole { get; private set; } = "";
    /// A command and what came of it look like a terminal.
    public bool IsCode => step.Kind is StepKind.Command or StepKind.Result or StepKind.Change;
    public bool IsResult => step.Kind == StepKind.Result;
    public string Short { get; } = Shorten(step);
    public bool HasMore => step.IsCut || Short != step.Text;
    /// What it is, for a screen reader, when a step has two texts.
    public string Label => step.Kind switch { StepKind.Command => Phrase.Of("Command", "a step"), StepKind.Result => Phrase.Of("Result", "a step"), StepKind.Change => Phrase.Of("File change", "a step"), _ => Phrase.Of("Text", "a step") };

    /// Only a part of the text is shown, because a box with millions of letters would stop the window for many seconds.
    public bool IsPart { get; private set; }

    /// With words, the part that has them.
    public void Open(string text, string words)
    {
        (Whole, IsOpen, IsPart) = (text, true, text.Length > ChatModel.LongestShown);
        if (!IsPart) return;
        var start = Math.Clamp((ChatModel.Mark(text, words)?.Start ?? 0) - ChatModel.LongestShown / 10, 0, text.Length - ChatModel.LongestShown);
        // Not from the middle of a character.
        if (char.IsLowSurrogate(text[start])) start--;
        Whole = ChatModel.Start(text[start..], ChatModel.LongestShown);
    }

    public void Close() => (Whole, IsOpen, IsPart) = ("", false, false);
    public void Show() => Changed("");

    private static string Shorten(ChatStep step)
    {
        var (lines, most) = step.Kind switch
        {
            // What the app added by itself is only named.
            StepKind.Note => (0, 0),
            StepKind.Command or StepKind.Result => (8, 600),
            StepKind.Change => (24, 2000),
            _ => (60, int.MaxValue),
        };
        var (text, end) = (step.Text, 0);
        if (lines == 0) return "";
        while (lines-- > 0 && end < text.Length) end = text.IndexOf('\n', end) is >= 0 and var at ? at + 1 : text.Length;
        if (end < text.Length || end > most || step.IsCut) return ChatModel.Start(text, Math.Min(end, most)).TrimEnd() + "…";
        return text;
    }
}

/// <summary>Another conversation, named in the head of the reader.</summary>
internal sealed record OtherChat(Chat Chat, string Text)
{
    public string Spoken => Phrase.Of($"Open the conversation: {Text}");
}

/// <summary>A line of the reader: one step, or a command with its result.</summary>
internal sealed class StepRow : Observable
{
    private readonly Func<string> time, who;
    private readonly string shownWho;

    /// Asker is who sent a prompt.
    public StepRow(ChatStep step, int number, Provider provider, Func<string> time, Func<string>? asker = null)
    {
        (Step, Number, this.time) = (step, number, time);
        who = () => WhoOf(step, provider, asker);
        shownWho = who();
        if (step.Text.Length > 0) Texts = [new(step)];
    }

    private static string WhoOf(ChatStep step, Provider provider, Func<string>? asker)
    {
        var name = ChatModel.OneLine(Phrase.IsInEnglish ? step.EnglishName : step.Name, 200);
        string Named(string what) => name.Length > 0 ? Phrase.Of($"{what}: {name}") : what;
        return step.Kind switch
        {
            StepKind.Prompt => asker?.Invoke() ?? Phrase.Of("You", "who wrote it"),
            StepKind.Reply => Providers.Label(provider),
            StepKind.Thinking => Phrase.Of($"{Providers.Label(provider)}, thinking"),
            StepKind.Command => Named(Phrase.Of("Command", "a step")),
            StepKind.Change => Named(Phrase.Of("File change", "a step")),
            StepKind.Result => Named(Phrase.Of("Result", "a step")),
            StepKind.Picture => Named(Phrase.Of("Picture", "a step")),
            _ => name.Length > 0 ? name : Phrase.Of("Added by the app"),
        };
    }

    public ChatStep Step { get; private set; }
    public ChatStep? Result { get; private set; }
    /// Its place among all steps, also the hidden ones.
    public int Number { get; }
    /// In English for a file.
    public string Who => Phrase.IsInEnglish ? who() : shownWho;
    public string Time => time();
    /// Another clock was chosen.
    public void TimesChanged() { foreach (var name in new[] { nameof(Time), nameof(MoreSpoken), nameof(EarlierSpoken), nameof(Spoken) }) Changed(name); }
    public IReadOnlyList<StepText> Texts { get; private set; } = [];
    public bool Failed => Step.Failed || Result?.Failed == true;
    public bool IsPrompt => Step.Kind == StepKind.Prompt;
    public bool IsPicture => Step.Kind == StepKind.Picture;

    /// Only while the list is made.
    public void Join(ChatStep result)
    {
        Result = result;
        if (result.Text.Length > 0) Texts = [.. Texts, new(result)];
    }

    /// A conversation that is held now tells more of the same step as it goes on. What was opened stays open.
    public void Renew(ChatStep its)
    {
        if (its.Kind == StepKind.Result && Step.Kind != StepKind.Result) Result = its; else Step = its;
        Texts = [.. new[] { Step, Result }.OfType<ChatStep>().Where(s => s.Text.Length > 0).Select(s => new StepText(s))];
        if (IsOpen) foreach (var text in Texts) text.Open(text.Step.Text, "");
        Changed("");
    }

    /// The helper agents this step started.
    public IReadOnlyList<Chat> Helpers { get; private set; } = [];
    public string HelperHelp => Helpers.Count > 0 ? Phrase.Of("Ctrl+Enter opens what was started") : Earlier is not null ? Phrase.Of("Ctrl+Enter goes to the earlier version") : "";
    public string HelperText => Helpers.Count switch { 0 => "", 1 => Phrase.Of("Open helper agent"), _ => Phrase.Of($"Helper agents ({Numbers.Count(Helpers.Count)})…") };
    public string HelperSpoken => Helpers.Count == 1 ? Phrase.Of($"Open helper agent: {ChatModel.OneLine(HiddenNames.Own(Helpers[0].Title), 200)}") : Phrase.Count(Helpers.Count, $"Show 1 helper agent", $"Show {Numbers.Count(Helpers.Count):count} helper agents");
    public void ShowHelpers(IReadOnlyList<Chat> helpers) { if (helpers.Count + Helpers.Count == 0) return; Helpers = helpers; Changed(""); }

    /// The same prompt as it was sent before, or another one from the same point. Only while the list is made.
    public StepRow? Earlier { get; set; }
    public string EarlierText => Earlier is null ? "" : Phrase.Of("Sent again from the same point.");
    public string EarlierSpoken => Earlier is null ? "" : Earlier.Time.Length > 0 ? Phrase.Of($"Go to the earlier version of this prompt, {Earlier.Time}") : Phrase.Of("Go to the earlier version of this prompt");

    /// Shows more than the first lines, or the picture larger.
    public bool IsOpen { get; private set; }
    public bool HasMore => IsPicture ? picture is not null && (IsOpen || isReduced) : Texts.Any(t => t.HasMore);
    public string MoreText => (Step.Kind, IsOpen) switch
    {
        (StepKind.Picture, false) => Phrase.Of("Show larger"), (StepKind.Picture, _) => Phrase.Of("Show smaller"),
        (StepKind.Note, false) => Phrase.Of("Show the text"), (StepKind.Note, _) => Phrase.Of("Hide the text"),
        (_, false) => Phrase.Of("Show all"), _ => Phrase.Of("Show less"),
    };
    public string MoreSpoken => Time.Length > 0 ? Phrase.Of($"{MoreText}: {Who}, {Time}") : Phrase.Of($"{MoreText}: {Who}");
    /// What went wrong with this step, shown in it.
    public string Answer { get; private set; } = "";

    public string PartText => IsPart ? Phrase.Of("Only a part of this long text is shown here. Copy takes all of it.") : "";
    public bool IsPart => Texts.Any(t => t.IsPart);

    public void Open(IReadOnlyList<string> texts, string words)
    {
        for (var i = 0; i < Texts.Count; i++) Texts[i].Open(texts[i], words);
        SetOpen(true);
    }

    public void Close()
    {
        foreach (var text in Texts) text.Close();
        SetOpen(false);
    }

    private void SetOpen(bool open)
    {
        (IsOpen, Answer) = (open, "");
        foreach (var text in Texts) text.Show();
        Changed("");
    }

    public void Say(string answer) { Answer = answer; Changed(nameof(Answer)); }

    private BitmapSource? picture;
    private bool isReduced;
    public BitmapSource? Picture => picture;
    /// The size it is drawn at. A picture's own idea of its size can be far too small or large.
    public double PictureWidth { get; private set; }
    public double PictureHeight => IsOpen ? double.PositiveInfinity : ChatModel.SmallHeight;
    public string PictureText => !IsPicture || picture is not null ? "" : pictureFailed ? Phrase.Of("This picture can’t be shown.") : Phrase.Of("Loading the picture…");
    private bool pictureFailed;
    public bool NeedsPicture => IsPicture && picture is null && !pictureFailed;

    public void ShowPicture(BitmapSource? made, int width, int height)
    {
        (picture, pictureFailed) = (made, made is null);
        isReduced = width > ChatModel.SmallWidth || height > ChatModel.SmallHeight;
        PictureWidth = Math.Min(width, IsOpen ? ChatModel.LargeWidth : ChatModel.SmallWidth);
        Changed("");
    }

    public void ForgetPicture() { picture = null; Changed(""); }
    public void ResizePicture() => (IsOpen, picture) = (!IsOpen, null);

    /// One line for a screen reader.
    public string Spoken => ChatModel.OneLine(string.Join(Phrase.Comma, new[] { Who, Time, Failed ? Phrase.Of("Failed", "a step") : "", Earlier is null ? "" : Phrase.Of("sent again from the same point"), Helpers.Count == 0 ? "" : Phrase.Count(Helpers.Count, $"started a helper agent", $"started {Numbers.Count(Helpers.Count):count} helper agents") }.Concat(Texts.Select(t => ChatModel.OneLine(t.Step.Text, 200))).Where(t => t.Length > 0)), 200);
    public override string ToString() => Spoken;
}

/// <summary>A prompt to go to.</summary>
internal sealed record PromptChoice(StepRow Row, string Text)
{
    public override string ToString() => Text;
}

/// <summary>The steps of a conversation as they were at one time, without what was replaced or taken back until then. Shows is null for all versions together.</summary>
internal sealed record VersionChoice(IReadOnlySet<StepRow>? Shows, string Text)
{
    public override string ToString() => Text;

    /// Every version, the newest first. What follows a prompt goes when that prompt is sent again, or taken back.
    public static IReadOnlyList<VersionChoice> Of(IReadOnlyList<StepRow> rows)
    {
        var (path, earlier) = (new List<StepRow>(), new List<VersionChoice>());
        foreach (var row in rows)
        {
            var from = row.Step.TakesBack > 0 ? TurnFromEnd(path, row.Step.TakesBack) : row.Earlier is { } before ? path.LastIndexOf(before) : -1;
            if (from >= 0)
            {
                // Pictures stand before the prompt they were sent with, and go with it.
                static bool IsOneMessage(StepRow a, StepRow b) => a.IsPicture
                    && (a.Step.IsSent && (b.IsPrompt || b.Step.IsSent) || a.Step.Place.File == b.Step.Place.File && a.Step.Place.Offset == b.Step.Place.Offset);
                var prompt = path[from].Step.Text;
                while (from > 0 && IsOneMessage(path[from - 1], path[from])) from--;
                var own = path.Count;
                while (own > from && IsOneMessage(path[own - 1], row)) own--;
                var pictures = path[own..];
                path.RemoveRange(own, pictures.Count);
                earlier.Add(new(path.ToHashSet(), path[^1].Time is { Length: > 0 } time ? Phrase.Of($"Version {earlier.Count + 1}, until {time}: {ChatModel.OneLine(prompt, 60)}") : Phrase.Of($"Version {earlier.Count + 1}: {ChatModel.OneLine(prompt, 60)}")));
                path.RemoveRange(from, path.Count - from);
                path.AddRange(pictures);
            }
            path.Add(row);
        }
        return earlier.Count == 0 ? [] : [new(null, Phrase.Of("All together")), new(path.ToHashSet(), Phrase.Of("Latest version")), .. earlier.AsEnumerable().Reverse()];
    }

    /// Where the last turns begin. Several prompts in a row are one turn. The first one when there are fewer.
    private static int TurnFromEnd(List<StepRow> path, int turns)
    {
        var first = -1;
        for (var i = path.Count - 1; i >= 0 && turns > 0; i--)
            if (path[i].IsPrompt && (i == 0 || !path[i - 1].IsPrompt)) (first, turns) = (i, turns - 1);
        return first;
    }
}

/// <summary>One conversation, read when the window opens and kept only while it is open. Used from the UI thread only.</summary>
internal sealed partial class ChatModel : Observable
{
    internal const int MostPictures = 20, SmallWidth = 640, SmallHeight = 320, LargeWidth = 1600, LargeHeight = 3000, LongestShown = 200_000;
    private static string Gone => Phrase.Of("This conversation isn’t on the PC any more. The app may have deleted it.");

    private readonly IBackend backend;
    private readonly Func<DateTimeOffset> now;
    private readonly CancellationTokenSource closed = new();
    private IReadOnlyList<StepRow> all = [];
    private Dictionary<StepPlace, StepRow> rowOf = [];
    /// Where to go once the conversation is read.
    private StepPlace? wanted;
    private int moves;

    public ChatModel(IBackend backend, Chat chat, string words = "", StepPlace? place = null, Func<DateTimeOffset>? now = null)
    {
        (this.backend, Chat, wanted, this.words) = (backend, chat, place, words);
        this.now = now ?? (() => DateTimeOffset.Now);
        Title = HiddenNames.Own(RealTitle(chat.Title));
        About = Describe(chat, this.now());
    }

    public Chat Chat { get; }
    public string Title { get; }
    /// For a file too, which is no screen that others see.
    private string RealTitle(string its) => OneLine(its, 300) is { Length: > 0 } title ? title : Chat.Helper is null ? Phrase.Of("Conversation without a title") : HelpersModel.Untitled;
    public string About { get; private set; }

    /// The steps of the kinds that are shown.
    public IReadOnlyList<StepRow> Rows { get; private set; } = [];
    private IReadOnlyList<PromptChoice> allPrompts = [];
    public IReadOnlyList<PromptChoice> Prompts { get; private set; } = [];
    /// Empty when nothing was sent again or taken back.
    public IReadOnlyList<VersionChoice> Versions { get; private set; } = [];
    public bool HasVersions => Versions.Count > 0;
    private VersionChoice? version;
    private bool filling;
    /// The list hands back null while it is filled.
    public VersionChoice? Version { get => filling ? null : version; set { if (value is null || value == version) return; version = value; ShowRows(); } }
    public string VersionText => version?.Shows is { } its && all.Count > its.Count ? Phrase.Count(all.Count, $"{Numbers.Count(all.Count - its.Count)} of 1 step is only in other versions.", $"{Numbers.Count(all.Count - its.Count)} of {Numbers.Count(all.Count):count} steps are only in other versions.") : "";
    public bool HasPrompts => Prompts.Count > 0;
    /// The row the person is at. The window sets it.
    public StepRow? Selected { get; set; }
    /// The row the person looks at, which can be another one after the wheel was used. Only the window knows.
    internal Func<StepRow?>? Seen { get; set; }
    /// Go to this row. With a place, to the words found there.
    public event Action<StepRow, StepPlace?>? Moved;

    public bool IsReading { get; private set => Set(ref field, value); }
    /// Whether the first look is over, however it ended.
    public bool IsReady { get; private set; }
    /// What there is to say instead of steps, or about how far the reading is.
    public string State { get; private set => Set(ref field, value); } = "";
    public string Problem { get; private set => Set(ref field, value); } = "";
    /// How full the conversation is, or "" when its record doesn't say.
    public string Memory { get; private set => Set(ref field, value); } = "";
    /// About a beginning that is missing.
    public string Midway { get; private set => Set(ref field, value); } = "";

    /// About a step that was asked for and isn't there.
    public string Lost { get; private set => Set(ref field, value); } = "";

    private readonly HashSet<StepKind> hidden = [StepKind.Thinking];
    public bool ShowsMessages { get => Shows(StepKind.Reply); set => Show(value, StepKind.Prompt, StepKind.Reply, StepKind.Note); }
    public bool ShowsCommands { get => Shows(StepKind.Command); set => Show(value, StepKind.Command, StepKind.Result); }
    public bool ShowsChanges { get => Shows(StepKind.Change); set => Show(value, StepKind.Change); }
    public bool ShowsPictures { get => Shows(StepKind.Picture); set => Show(value, StepKind.Picture); }
    public bool ShowsThinking { get => Shows(StepKind.Thinking); set => Show(value, StepKind.Thinking); }

    private bool Shows(StepKind kind) => !hidden.Contains(kind);

    private void Show(bool shown, params StepKind[] kinds)
    {
        if (shown) hidden.ExceptWith(kinds);
        else hidden.UnionWith(kinds);
        ShowRows();
    }

    private void ShowRows()
    {
        var its = version?.Shows;
        Rows = all.Where(r => Shows(r.Step.Kind) && its?.Contains(r) != false).ToList();
        Prompts = its is null ? allPrompts : allPrompts.Where(p => its.Contains(p.Row)).ToList();
        if (!IsReading) State = all.Count > 0 && Rows.Count == 0 ? Phrase.Of("Nothing is ticked under Show that this conversation has.") : "";
        // Windows hands on the list and the choice in any order, and a choice that comes before its list is lost. So the choice comes after.
        filling = true;
        Changed("");
        filling = false;
        Changed(nameof(Version));
    }

    /// Reads the conversation, again when it was read before, and keeps the place.
    public async Task ReadAsync()
    {
        if (IsReading || closed.IsCancellationRequested) return;
        (IsReading, Problem, State) = (true, "", Phrase.Of("Reading the conversation…"));
        _ = LookAtResumeAsync();
        var progress = new Progress<double>(part => { if (IsReading) State = Phrase.Of($"Reading the conversation: {$"{Math.Floor(part * 100):0}%"}"); });
        try
        {
            var (text, rows, places) = await Task.Run(() =>
            {
                var read = backend.ReadChat(Chat, progress, closed.Token);
                var (made, found) = Join(read.Steps);
                Claims = ClaimLine.Of(read);
                return (read, made, found);
            });
            if (closed.IsCancellationRequested) return;
            var here = Seen?.Invoke() ?? Selected;
            // A step that is hidden now would bring back its kind or its version.
            var place = wanted ?? (here is not null && Rows.Contains(here) ? here.Step.Place : null);
            var (found, number) = (wanted is not null, here?.Number ?? 0);
            wanted = null;
            (all, rowOf, Selected) = (rows, places, null);
            var latest = version is not null && Versions.Count > 1 && version == Versions[1];
            Versions = VersionChoice.Of(rows);
            version = Versions.Count == 0 ? null : Versions[latest ? 1 : 0];
            allPrompts = PromptsOf(rows);
            (memory, startsMidway, Made, hasGaps) = (text.Memory, text.StartsMidway, text.Made, text.HasGaps);
            Memory = MemoryOf(memory, Chat.Home.Provider, now());
            Midway = MidwayOf(rows);
            Lost = found && !places.ContainsKey(place!.Value) ? Phrase.Of("The step you asked for isn’t there any more.") : "";
            IsReading = false;
            ShowRows();
            _ = LookAtHelpersAsync(rows);
            _ = LookAtOthersAsync(rows, text.LineIds);
            finding = FindAsync(TimeSpan.Zero, place);
            if (rows.Count == 0) Problem = Phrase.Of($"OmniGraft can’t read this conversation. It may be from a newer version of {AppName}.");
            // One that was replaced meanwhile would bring back an older version, which only a step that was asked for may do.
            else if (place is { } at && rowOf.TryGetValue(at, out var its) && (found || Rows.Contains(its))) await GoAsync(at, found);
            // The record was written anew, so the nearest step has to do.
            else if (Rows.Count > 0) Moved?.Invoke(Rows.FirstOrDefault(r => r.Number >= number) ?? Rows[^1], null);
            await finding;
        }
        catch (OperationCanceledException) when (closed.IsCancellationRequested) { }
        catch (Exception e) { if (!closed.IsCancellationRequested) Problem = Describe(e, Phrase.Of("This conversation couldn’t be read.")); }
        finally
        {
            if (IsReading) (IsReading, State) = (false, "");
            IsReady = true;
        }
    }

    private static List<PromptChoice> PromptsOf(IReadOnlyList<StepRow> rows) => rows.Where(r => r.IsPrompt).Select(r => new PromptChoice(r, $"{r.Time} {OneLine(r.Step.Text, 100)}".Trim())).ToList();
    private string MidwayOf(IReadOnlyList<StepRow> rows) => startsMidway ? Phrase.Of("An earlier part of this conversation wasn’t found on this PC.")
                // Codex goes on in other files as a matter of course.
                : Chat.Home.Provider == Provider.Claude && rows.Count > 0 && !Files.Same(rows[0].Step.Place.File, Chat.File) ? rows[0].Step.At is { } from ? Phrase.Of($"The beginning comes from an earlier record, from {Wording.Day(from, now())}, {Clock(from, now())} on.") : Phrase.Of("The beginning comes from an earlier record.")
                : Chat is { Helper: not null, Home.Provider: Provider.ChatGpt } ? Phrase.Of("Codex saves the task of a helper agent encrypted, so it can’t be shown.") : "";
    private OtherChat OtherOf(Chat c) => new OtherChat(c, $"{(OneLine(HiddenNames.Own(c.Title), 60) is { Length: > 0 } title ? title : Phrase.Of("Conversation without a title"))} ({ChatsModel.TimeOf(c.Last, now())})");
    /// For another clock.
    private ChatMemory? memory;
    private bool startsMidway;

    /// Another clock was chosen. The steps stay the same, so that nothing moves and what was opened stays open.
    public void TimesChanged()
    {
        foreach (var row in all) row.TimesChanged();
        if (found.Count > 0) FoundText = Places();
        About = Describe(Chat, now());
        Changed(nameof(About));
        Others = Others.Select(o => OtherOf(o.Chat)).ToList();
        Changed(nameof(Others));
        if (all.Count == 0) return;
        (Memory, Midway) = (MemoryOf(memory, Chat.Home.Provider, now()), MidwayOf(all));
        var at = Versions.ToList().IndexOf(version!);
        Versions = VersionChoice.Of(all);
        version = at < 0 ? version : Versions[at];
        allPrompts = PromptsOf(all);
        var its = version?.Shows;
        Prompts = its is null ? allPrompts : allPrompts.Where(p => its.Contains(p.Row)).ToList();
        filling = true;
        Changed(nameof(Prompts));
        Changed(nameof(Versions));
        filling = false;
        Changed(nameof(Version));
    }

    private string AppName => Chat.Home.IsExport ? Chat.Home.Provider == Provider.ChatGpt ? "chatgpt.com" : "claude.ai" : Chat.Home.Provider switch { Provider.Claude => "Claude Code", Provider.ChatGpt => "Codex", var other => Providers.Label(other) };

    private static string Describe(Exception e, string fallback) => e is FileNotFoundException or DirectoryNotFoundException ? Gone : OmniGraft.App.Problem.Describe(e, fallback);

    /// A command and its result become one row. They can be far apart when several ran at once.
    private (IReadOnlyList<StepRow> Rows, Dictionary<StepPlace, StepRow> Places) Join(IReadOnlyList<ChatStep> steps)
    {
        var (rows, places, calls, today) = (new List<StepRow>(), new Dictionary<StepPlace, StepRow>(), new Dictionary<string, StepRow>(), now());
        // The records don’t say that a person wrote to a helper, and mostly it is the agent that started it.
        Func<string>? asker = Chat.Helper is null ? null : () => Phrase.Of("Task", "of a helper agent");
        var sent = new Dictionary<string, StepRow>();
        var days = steps.Where(s => s.At is not null).Select(s => Wording.Here(s.At!.Value, today).Date).Distinct().Take(2).Count();
        foreach (var step in steps)
        {
            if (step.Kind == StepKind.Result && step.Call.Length > 0 && calls.Remove(step.Call, out var row)) row.Join(step);
            else
            {
                string Time() => step.At is not { } at ? "" : days > 1 ? $"{Wording.Day(at, today)}, {Clock(at, today)}" : Clock(at, today);
                rows.Add(row = new(step, rows.Count, Chat.Home.Provider, Time, asker));
                if (step.Kind == StepKind.Prompt && Chat.Helper is not null) asker = () => Phrase.Of("Message to the helper agent");
                if (step.After.Length > 0)
                {
                    row.Earlier = sent.GetValueOrDefault(step.After);
                    sent[step.After] = row;
                }
                if (step.Kind is StepKind.Command or StepKind.Change && step.Call.Length > 0) calls[step.Call] = row;
            }
            places.TryAdd(step.Place, row);
        }
        return (rows, places);
    }

    private const int MostOthers = 5;

    /// Other conversations that hold a part of this one.
    public IReadOnlyList<OtherChat> Others { get; private set; } = [];
    public string OthersText { get; private set; } = "";

    /// Beside the reading too. Without an answer, the conversation is complete all the same.
    private async Task LookAtOthersAsync(IReadOnlyList<StepRow> rows, IReadOnlySet<string> lines)
    {
        try
        {
            var chats = await Task.Run(() => backend.Sharing(Chat, lines, closed.Token));
            if (all != rows || closed.IsCancellationRequested) return;
            Others = chats.Take(MostOthers).Select(c => OtherOf(c)).ToList();
            OthersText = chats.Count == 0 ? "" : chats.Count > MostOthers ? Phrase.Count(chats.Count, $"Shares a part with 1 conversation. The newest are:", $"Shares a part with {Numbers.Count(chats.Count):count} conversations. The newest are:") : Phrase.Of("Shares a part with:");
            Changed(nameof(Others));
            Changed(nameof(OthersText));
        }
        catch (Exception) { }
    }

    /// The helper agents this conversation started, oldest first.
    public IReadOnlyList<Chat> Helpers { get; private set; } = [];
    public string HelpersText => Helpers.Count > 0 ? Phrase.Of($"Helper _agents ({Numbers.Count(Helpers.Count)})…") : "";
    /// The keys of its window.
    public AppKeys Keys { get; init; } = AppKeys.Originals;
    public string HelpersProblem { get; private set => Set(ref field, value); } = "";

    /// Beside the reading, which never waits for this.
    private async Task LookAtHelpersAsync(IReadOnlyList<StepRow> rows)
    {
        try
        {
            var (helpers, starts) = await Task.Run(() =>
            {
                var calls = new Dictionary<string, StepRow>();
                foreach (var row in rows) if (row.Step.Call.Length > 0) calls.TryAdd(row.Step.Call, row);
                var found = backend.HelpersOf(Chat, calls.Keys, closed.Token);
                var workflows = rows.Where(r => r.Step is { Kind: StepKind.Command, Name: "Workflow" } && r.Result is not null).ToList();
                // A long result is only read in part, and what it names can be further on.
                var results = new Dictionary<StepRow, string>();
                string ResultOf(StepRow row) => results.TryGetValue(row, out var whole) ? whole
                    : results[row] = row.Result!.IsCut ? backend.ReadStep(Chat, row.Result.Place) ?? row.Result.Text : row.Result.Text;
                // A workflow that was run on after a stop is named by several commands. The first one started it.
                return (found, found.Where(h => h.Helper!.Call.Length > 0).GroupBy(h => h.Helper!.Call)
                    .Select(g => (Row: calls.GetValueOrDefault(g.Key) ?? workflows.FirstOrDefault(w => ResultOf(w).Contains(g.Key)), Its: g.ToList())).Where(s => s.Row is not null).ToList());
            });
            // Read again meanwhile.
            if (all != rows || closed.IsCancellationRequested) return;
            (Helpers, HelpersProblem) = (helpers, "");
            foreach (var step in starts.GroupBy(s => s.Row!)) step.Key.ShowHelpers(step.SelectMany(s => s.Its).ToList());
            Changed(nameof(HelpersText));
        }
        catch (OperationCanceledException) when (closed.IsCancellationRequested) { }
        catch (Exception) { if (all == rows) HelpersProblem = $"{Phrase.Of("The helper agents couldn’t be read.")} {(Keys.Text(KeyAction.Refresh) is { Length: > 0 } key ? Phrase.Of($"Press {key} to try again.") : Phrase.Of("Open the conversation again to try again."))}"; }
    }

    /// A list of helpers of this conversation. Its is what the person asked for, such as those of one step.
    public HelpersModel ListHelpers(IReadOnlyList<Chat> its) => new(backend, Title, Helpers, its, now, uses);
    /// Counted already, for the next list.
    private readonly Dictionary<string, HelperUse?> uses = [];

    internal static string MemoryOf(ChatMemory? memory, Provider provider, DateTimeOffset now)
    {
        if (memory is not { } its) return "";
        var size = its.Tokens is not { } tokens ? Phrase.Of("Working memory: not known until the next reply.")
            : its.Window is not { } window ? Phrase.Of($"Working memory: about {Wording.Tokens(tokens)} tokens.")
            // Claude's window comes from a list, and Claude Code shortens long before it is full.
            : provider != Provider.Claude && tokens <= window ? Phrase.Of($"Working memory: about {Wording.Tokens(tokens)} of {Wording.Tokens(window)} tokens ({$"{Math.Round(100.0 * tokens / window):0}%"}).")
            : Phrase.Of($"Working memory: about {Wording.Tokens(tokens)} of {Wording.Tokens(window)} tokens.");
        var parts = !its.HasParts ? "" : its.Shortened > 0
            ? Phrase.Of($"About {Wording.Tokens(its.Start)} was there right after it was shortened, {Wording.Tokens(its.Written)} was written by the model and {Wording.Tokens(its.Added)} came from results, messages and the app.")
            : Phrase.Of($"About {Wording.Tokens(its.Start)} was there at the start, {Wording.Tokens(its.Written)} was written by the model and {Wording.Tokens(its.Added)} came from results, messages and the app.");
        var (day, clock) = its.LastShortened is { } at ? (Wording.Day(at, now), Clock(at, now)) : ("", "");
        var before = its.Before is { } most ? Wording.Tokens(most) : "";
        var times = its.Shortened == 0 ? "" : (day.Length > 0, before.Length > 0) switch
        {
            (true, true) => Phrase.Count(its.Shortened, $"Shortened once on {day}, {clock}, at about {before}.", $"Shortened {Numbers.Count(its.Shortened):count} times, last on {day}, {clock}, at about {before}."),
            (true, _) => Phrase.Count(its.Shortened, $"Shortened once on {day}, {clock}.", $"Shortened {Numbers.Count(its.Shortened):count} times, last on {day}, {clock}."),
            (_, true) => Phrase.Count(its.Shortened, $"Shortened once, at about {before}.", $"Shortened {Numbers.Count(its.Shortened):count} times, at about {before}."),
            _ => Phrase.Count(its.Shortened, $"Shortened once.", $"Shortened {Numbers.Count(its.Shortened):count} times."),
        };
        return string.Join(" ", new[] { size, parts, times }.Where(t => t.Length > 0));
    }

    private static string Clock(DateTimeOffset at, DateTimeOffset now) => ClockTime.Text(Wording.Here(at, now));

    private static string Describe(Chat chat, DateTimeOffset now)
    {
        static string Title(Account a) => HiddenNames.WithApp(a, ": ");
        var last = $"{Wording.Day(chat.Last, now)}, {Clock(chat.Last, now)}";
        if (chat.Started is { } start)
            last = Wording.Here(start, now).Date == Wording.Here(chat.Last, now).Date ? Phrase.Of($"{Wording.Day(start, now)}, {Clock(start, now)} to {Clock(chat.Last, now)}")
                : Phrase.Of($"{Wording.Day(start, now)}, {Clock(start, now)} to {last}");
        return string.Join(" · ", new[] { chat.Helper is null ? "" : Phrase.Of("Helper agent"), Title(chat.Home), chat.ListedBy is { } other ? Phrase.Of($"listed by {Title(other)}") : "", OneLine(HiddenNames.Folder(chat.Folder), 300), OneLine(HiddenNames.Own(chat.Branch), 100), chat.Archived ? Phrase.Of("archived") : "", last }.Where(p => p.Length > 0));
    }

    /// Shows a step, also when its kind is hidden. Open shows all of its text, because the words can be in what was left out.
    public async Task GoAsync(StepPlace place, bool open = false)
    {
        if (!rowOf.TryGetValue(place, out var row)) return;
        var (mine, from) = (++moves, Selected);
        if (open && (!row.IsOpen || row.IsPart) && !row.IsPicture) await OpenAsync(row, words);
        // Somebody went on meanwhile.
        if (mine != moves || Selected != from || closed.IsCancellationRequested) return;
        if (!Shows(row.Step.Kind))
        {
            if (row.Step.Kind is StepKind.Prompt or StepKind.Reply or StepKind.Note) ShowsMessages = true;
            else if (row.Step.Kind is StepKind.Command or StepKind.Result) ShowsCommands = true;
            else Show(true, row.Step.Kind);
        }
        // The newest version that has it, and all of them for a step that none has.
        if (version?.Shows?.Contains(row) == false) Version = Versions.FirstOrDefault(v => v.Shows?.Contains(row) == true) ?? Versions[0];
        Selected = row;
        Moved?.Invoke(row, open ? place : null);
    }

    /// For a conversation that is open already: goes to where other words were found. Without a place, the reader stays where it is.
    public async Task ShowAsync(string words, StepPlace? place)
    {
        if (place is not { } at) return;
        Lost = "";
        this.words = words;
        Changed(nameof(Words));
        // The reading goes there when it is done.
        if (IsReading) { wanted = at; return; }
        // Not read yet, or written since then.
        if (!rowOf.ContainsKey(at)) { wanted = at; await ReadAsync(); return; }
        // Before going there, which can take a while. Another place asked for meanwhile then ends this search, not the other way round.
        finding = FindAsync(TimeSpan.Zero, at);
        await GoAsync(at, open: true);
        await finding;
    }

    /// The prompt before or after the row the person is at.
    public Task GoToPromptAsync(bool back)
    {
        var at = Selected?.Number ?? -1;
        var next = back ? Prompts.LastOrDefault(p => p.Row.Number < at) : Prompts.FirstOrDefault(p => p.Row.Number > at);
        return next is null ? Task.CompletedTask : GoAsync(next.Row.Step.Place);
    }

    /// The prompt a row belongs to.
    public PromptChoice? PromptOf(StepRow? row) => row is null ? null : Prompts.LastOrDefault(p => p.Row.Number <= row.Number);

    private readonly HashSet<StepRow> opening = [];

    public async Task OpenAsync(StepRow row, string words = "")
    {
        if (row.IsPicture)
        {
            if (!row.HasMore) return;
            row.ResizePicture();
            await LoadPictureAsync(row);
            return;
        }
        if (row.Texts.Count == 0 || !opening.Add(row)) return;
        try
        {
            var texts = await WholeAsync(row);
            if (texts.Any(t => t is null)) row.Say(Phrase.Of("The rest isn’t on the PC any more."));
            else row.Open(texts!, words);
        }
        catch (Exception e) { row.Say(Describe(e, Phrase.Of("The rest couldn’t be read."))); }
        finally { opening.Remove(row); }
    }

    public async Task ToggleAsync(StepRow row)
    {
        if (row.IsOpen && !row.IsPicture) row.Close();
        else await OpenAsync(row);
    }

    private Task<List<string?>> WholeAsync(StepRow row)
    {
        var steps = row.Texts.Select(t => t.Step).ToList();
        if (steps.All(s => !s.IsCut)) return Task.FromResult(steps.Select(s => (string?)s.Text).ToList());
        return Task.Run(() => steps.Select(s => s.IsCut ? backend.ReadStep(Chat, s.Place) : s.Text).ToList());
    }

    /// The whole text of these rows, to copy it.
    public async Task<string> CopyAsync(IEnumerable<StepRow> rows)
    {
        var parts = new List<string>();
        foreach (var row in rows.OrderBy(r => r.Number)) parts.Add(ChatExport.Text(row, await WholeAsync(row)));
        return string.Join("\n\n", parts).ReplaceLineEndings();
    }

    /// A link to this conversation, or to the step chosen in it. Null when none can be made.
    public async Task<string?> LinkAsync(bool toStep)
    {
        if (toStep && Selected is null) return null;
        var place = toStep ? Selected!.Step.Place : (StepPlace?)null;
        try { return (await Task.Run(() => ChatLink.To(Chat, place)))?.ToString(); }
        // An older part of the conversation is gone.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
    /// Helpers of Claude and Kimi have none of their own.
    public bool CanCopyId => Chat is { Helper: null } or { Home.Provider: not (Provider.Claude or Provider.Kimi) };
    public bool CanLink => ChatLink.To(Chat) is not null;

    private bool saving;

    /// Reports as if from where it was made. What is reported from inside InEnglish would be English in the window too.
    private sealed class Outside(IProgress<double> to) : IProgress<double>
    {
        private readonly ExecutionContext? there = ExecutionContext.Capture();
        public void Report(double value) { if (there is null) to.Report(value); else ExecutionContext.Run(there, _ => to.Report(value), null); }
    }

    /// Saves all that is shown, as a web page or as text, and hands back what to say about it. An older file stays as it is until the new one is complete.
    public async Task<string> SaveAsync(string path, IProgress<double> progress)
    {
        if (saving) return Phrase.Of("It is still being saved.");
        if (Rows.Count == 0) return Phrase.Of("There is nothing to save.");
        var (rows, about, unfinished) = (Rows, Languages.InEnglish(AboutFile), $"{path}.{Guid.NewGuid():N}.tmp");
        saving = true;
        try
        {
            var complete = await Task.Run(() =>
            {
                try
                {
                    bool all;
                    // How far it is gets said in the window, in its language.
                    var window = new Outside(progress);
                    using (var file = new StreamWriter(unfinished))
                        all = Languages.InEnglish(() => ChatExport.Write(file, ChatExport.IsPage(path), RealTitle(Chat.EnglishTitle), about, rows, use => backend.ReadWhole(Chat, use, window, closed.Token)));
                    File.Move(unfinished, path, true);
                    return all;
                }
                finally { File.Delete(unfinished); }
            });
            var missing = complete ? "" : Phrase.Of("Some of it is missing, because the app changed or deleted the conversation.") + " "
                + (Keys.Text(KeyAction.Refresh) is { Length: > 0 } key ? Phrase.Of($"Press {key} to see what is left.") : Phrase.Of("Open the conversation again to see what is left.")) + " ";
            return $"{Phrase.Of("Saved with the whole text of each step, the account’s name and the folder.")} {missing}{Secrets}";
        }
        catch (OperationCanceledException) when (closed.IsCancellationRequested) { return ""; }
        catch (Exception e) { return App.Problem.Describe(e, Phrase.Of("The conversation couldn’t be saved there.")); }
        finally { saving = false; }
    }

    /// What a file says about itself. It is read later and by others, so its dates have a year, and it names what isn't in it.
    private List<string> AboutFile()
    {
        var (last, start) = (Wording.Here(Chat.Last, now()), Wording.Here(Chat.Started ?? Chat.Last, now()));
        return ChatExport.About(Chat.Home, OneLine(Chat.Folder, 300), start, last, MidwayOf(all),
            new(!ShowsMessages, !ShowsCommands, !ShowsChanges, !ShowsPictures, !ShowsThinking, VersionText.Length > 0));
    }

    internal static string Secrets => Phrase.Of("It can hold passwords or keys from the conversation, so look through it before you share it.");

    /// The small pictures of these rows, for a picture of the steps.
    public async Task<IReadOnlyList<(StepRow Row, BitmapSource? Picture, int Width)>> WithPicturesAsync(IEnumerable<StepRow> rows)
    {
        var all = rows.OrderBy(r => r.Number).ToList();
        return await Task.Run(() => all.Select(r => r.IsPicture && Load(r, SmallWidth * 2, SmallHeight * 2) is var made ? (r, made.Picture, made.Width) : (r, null, 0)).ToList());
    }

    /// The work of a helper agent is no conversation of the person.
    public bool CanHandOver => Chat.Helper is null && !IsReading && all.Count > 0;
    /// What another app gets of it: the latest version, whatever is shown now.
    public HandOverModel HandOver()
    {
        var latest = Versions.Count > 1 ? Versions[1].Shows : null;
        var rows = latest is null ? all : [.. all.Where(latest.Contains)];
        return new(backend, Chat, rows, all.Count - rows.Count, startsMidway, now);
    }

    private string words;
    private IReadOnlyList<StepPlace> found = [];
    private int at = -1;
    private Task finding = Task.CompletedTask;
    private CancellationTokenSource? searching;
    /// Nobody needs an answer for every letter.
    internal TimeSpan Pause { get; init; } = TimeSpan.FromMilliseconds(250);

    public string Words
    {
        get => words;
        set
        {
            if (words == value) return;
            words = value;
            Changed();
            finding = FindAsync(Pause, null);
        }
    }

    public bool CanStep => found.Count > 0;
    public string FoundText { get; private set => Set(ref field, value); } = "";
    /// A search ended or went to another place, so its answer can be spoken.
    public event Action? Answered;

    private async Task FindAsync(TimeSpan pause, StepPlace? current)
    {
        searching?.Cancel();
        (found, at) = ([], -1);
        Changed(nameof(CanStep));
        FoundText = "";
        // The reading looks for them when it is done.
        if (words.Trim() is not { Length: > 0 } wantedWords || all.Count == 0 || IsReading) return;
        var mine = searching = CancellationTokenSource.CreateLinkedTokenSource(closed.Token);
        try
        {
            await Task.Delay(pause, mine.Token);
            FoundText = Phrase.Of("Searching…");
            var places = await Task.Run(() => backend.FindInChat(Chat, wantedWords, mine.Token), mine.Token);
            if (mine.IsCancellationRequested) return;
            // What was written since the conversation was read isn't in the list.
            found = places.Where(rowOf.ContainsKey).Distinct().ToList();
            if (current is { } place) at = found.ToList().IndexOf(place);
            Changed(nameof(CanStep));
            SayFound();
        }
        catch (OperationCanceledException) when (mine.IsCancellationRequested) { }
        catch (Exception e)
        {
            if (mine.IsCancellationRequested) return;
            FoundText = Describe(e, Phrase.Of("The search didn’t work."));
            Answered?.Invoke();
        }
    }

    private void SayFound()
    {
        FoundText = Places();
        Answered?.Invoke();
    }

    private string Places() => at >= 0 ? Phrase.Of($"{Numbers.Count(at + 1)} of {Numbers.Count(found.Count)}", "places in a text") : found.Count == 0 ? Phrase.Of("Nothing found") : Phrase.Count(found.Count, $"1 place", $"{Numbers.Count(found.Count):count} places");

    /// The next place with the words, seen from the row the person is at. After the last comes the first.
    public async Task StepAsync(bool back = false)
    {
        // Enter can be pressed before the answer is there. More letters start another search.
        while (!finding.IsCompleted) await finding;
        if (found.Count == 0) return;
        if (at >= 0 && rowOf[found[at]] == Selected) at = (at + (back ? -1 : 1) + found.Count) % found.Count;
        else
        {
            var (from, list) = (Selected?.Number ?? 0, found.ToList());
            at = back ? list.FindLastIndex(p => rowOf[p].Number < from) : list.FindIndex(p => rowOf[p].Number >= from);
            if (at < 0) at = back ? found.Count - 1 : 0;
        }
        SayFound();
        await GoAsync(found[at], open: true);
    }

    /// Where to mark a text that has the words, which needn't be beside each other.
    internal static (int Start, int Length)? Mark(string text, string words)
    {
        foreach (var term in ChatSearch.Words(words).Prepend(words.Trim()))
            if (term.Length > 0 && text.IndexOf(term, StringComparison.OrdinalIgnoreCase) is >= 0 and var start) return (start, term.Length);
        return null;
    }

    private IReadOnlyList<StepRow> visible = [];
    private bool isLoading;
    /// The rows that hold a picture, the one seen last at the end.
    private readonly List<StepRow> pictures = [];

    /// Loads the pictures among the rows on screen, one after the other, and leaves out those that were scrolled past.
    public async Task SeeAsync(IReadOnlyList<StepRow> rows)
    {
        visible = rows;
        foreach (var row in rows.Where(r => pictures.Remove(r))) pictures.Add(row);
        if (isLoading) return;
        isLoading = true;
        try { while (!closed.IsCancellationRequested && visible.FirstOrDefault(r => r.NeedsPicture) is { } row) await LoadPictureAsync(row); }
        finally { isLoading = false; }
    }

    private async Task LoadPictureAsync(StepRow row)
    {
        var (width, height) = row.IsOpen ? (LargeWidth, LargeHeight) : (SmallWidth * 2, SmallHeight * 2);
        var made = await Task.Run(() => Load(row, width, height));
        if (closed.IsCancellationRequested) return;
        row.ShowPicture(made.Picture, made.Width, made.Height);
        pictures.Remove(row);
        if (made.Picture is null) return;
        pictures.Add(row);
        // Never one that is on screen, or it would be loaded again at once.
        while (pictures.Count > MostPictures && pictures.FirstOrDefault(p => !visible.Contains(p) && p != row) is { } old)
        {
            pictures.Remove(old);
            old.ForgetPicture();
        }
    }

    private (BitmapSource? Picture, int Width, int Height) Load(StepRow row, int width, int height)
    {
        // A picture can be broken in many ways, and none of them may stop the reader.
        try { return backend.ReadPicture(Chat, row.Step.Place) is { } bytes ? Decode(bytes, width, height) : default; }
        catch (Exception) { return default; }
    }

    /// Only from these bytes: no name or address in a conversation is ever opened.
    internal static (BitmapSource Picture, int Width, int Height) Decode(byte[] bytes, int widest, int highest)
    {
        using var stream = new MemoryStream(bytes);
        var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
        var (width, height) = (frame.PixelWidth, frame.PixelHeight);
        // A small file can stand for more pixels than fit in memory.
        if ((long)width * height > 200_000_000) throw new NotSupportedException();
        stream.Position = 0;
        var picture = new BitmapImage();
        picture.BeginInit();
        (picture.CacheOption, picture.CreateOptions, picture.StreamSource) = (BitmapCacheOption.OnLoad, BitmapCreateOptions.IgnoreColorProfile, stream);
        if (Math.Min((double)widest / width, (double)highest / height) is < 1 and var part) picture.DecodePixelWidth = Math.Max(1, (int)(width * part));
        picture.EndInit();
        picture.Freeze();
        return (picture, width, height);
    }

    /// Why it can't go on in a terminal, or as whom and where it does. "" until that is known.
    public string ResumeText { get; private set => Set(ref field, value); } = "";
    /// Then it says what is wrong, and can be copied like any message.
    public bool IsResumeRefused { get; private set => Set(ref field, value); }
    public bool CanResume { get; private set => Set(ref field, value); }
    public bool CanResumeCopy { get; private set => Set(ref field, value); }
    public bool CanGoOnHere { get; private set => Set(ref field, value); }
    public bool CanResumeElsewhere { get; private set => Set(ref field, value); }
    /// For a conversation in the Claude app of an account that doesn't hold it. Otherwise "".
    public string ListerText => Chat.ListedBy is { } other ? Phrase.Of($"Resume as {HiddenNames.Name(other).Replace("_", "__")}") : "";

    private async Task LookAtResumeAsync()
    {
        ChatResume found;
        try { found = await Task.Run(() => backend.ResumeOf(Chat)); }
        catch (Exception e) { found = new(App.Problem.Describe(e, Phrase.Of("OmniGraft couldn’t find out whether this conversation can be continued."))); }
        if (closed.IsCancellationRequested) return;
        CanResume = found.Refusal is null;
        IsResumeRefused = !CanResume;
        CanGoOnHere = CanResume && LiveChats.WhyNot(Chat.Home) is null;
        CanResumeCopy = CanResume && ChatResume.CanCopy(Chat.Home.Provider);
        CanResumeElsewhere = ChatResume.CanMove(Chat.Home.Provider) && (CanResume || found.NeedsFolder);
        ResumeText = found.Refusal is { } refusal ? HiddenNames.Said(refusal, Phrase.Of("This conversation can’t be continued now."))
            : Phrase.Of($"Goes on as {ChatsModel.TitleOf(Chat.Home)} in {HiddenNames.Folder(found.Folder)}") + (HiddenNames.Said(found.Note, "") is { Length: > 0 } note ? $"\n{note}" : "") + (CostOf(found.Cache, Chat.ListedBy is not null, now()) is { Length: > 0 } cost ? $"\n{cost}" : "")
            // That button is off, and one that is off doesn’t say why.
            + (Chat.Home.Provider is not (Provider.Kimi or Provider.Grok) ? "" : "\n" + Phrase.Of($"OmniGraft can’t continue conversations of {Providers.Label(Chat.Home.Provider)} in another folder."));
    }

    /// Said where one goes on with it, as that is when it costs.
    internal static string CostOf(PromptCache? cache, bool canBeAnother, DateTimeOffset now) => cache is null ? ""
        : !cache.IsKept(now) ? Phrase.Of("Its cached text has run out, so the next message reads the whole conversation anew and costs more.")
        : Phrase.Of($"Its cached text is kept {Wording.In(cache.Until, now)}. After that, the next message costs more.") + (canBeAnother ? " " + Phrase.Of("For another account it costs more at once.") : "");

    private bool resuming;
    /// When conversations were opened in a terminal, by key. All windows share it.
    internal Dictionary<string, DateTimeOffset> Resumed { get; init; } = [];

    /// Goes on in a terminal and hands back what to say about it. What there is to know first is asked, and nothing happens without a yes.
    public async Task<string> ResumeAsync(Func<string, bool> confirm, string? folder = null, bool asLister = false)
    {
        // A second click while the first is still at work would open a second terminal.
        if (resuming || !(folder is null ? CanResume : CanResumeElsewhere)) return "";
        resuming = true;
        try
        {
            // A window that was closed meanwhile has nobody to ask.
            if (await CautionAsync() is { } caution && (closed.IsCancellationRequested || !confirm(caution))) return "";
            var signer = asLister ? Chat.ListedBy : null;
            await Task.Run(() => backend.Resume(Chat, folder, signer: signer));
            Resumed[Chat.Key] = now();
            if (signer is not null) return Phrase.Of($"Opened in a terminal as {ChatsModel.TitleOf(signer)}, whose limits are used. The tokens still count for {ChatsModel.TitleOf(Chat.Home)}, which holds the conversation. If Claude Code asks, sign in as that account.");
            if (folder is null) return Phrase.Of("Opened in a terminal.");
            var shown = HiddenNames.Folder(folder);
            var command = $"/cd {folder}";
            return $"{Phrase.Of($"Opened in {shown}.")} {(Chat.Home.Provider != Provider.Claude ? Phrase.Of("Codex may ask which folder to use.")
                : shown == folder ? Phrase.Of($"The conversation stays with its old project. To move it, type {command} in Claude Code.") : Phrase.Of("The conversation stays with its old project. To move it, type /cd and the folder in Claude Code."))}";
        }
        catch (Exception e) { return App.Problem.Describe(e, Phrase.Of("The terminal couldn’t be opened.")); }
        finally { resuming = false; }
    }

    /// Kimi makes a copy only of one that is closed everywhere.
    public bool IsCopySafe => CanResumeCopy && Chat.Home.Provider != Provider.Kimi;

    /// The tool begins a new conversation with what was said so far. Nothing writes to this one, so there is nothing to ask.
    public async Task<string> ResumeCopyAsync()
    {
        if (resuming || !CanResumeCopy) return "";
        resuming = true;
        try
        {
            await Task.Run(() => backend.Resume(Chat, copy: true));
            // Its command first has to make the copy, and says in the terminal when it can't.
            if (Chat.Home.Provider == Provider.Kimi) return Phrase.Of("Kimi makes the copy in a terminal. If this conversation is open elsewhere, close it there first.");
            return Phrase.Of("Opened a copy in a terminal. It has everything up to the last finished reply, and this conversation stays as it is.");
        }
        catch (Exception e) { return App.Problem.Describe(e, Phrase.Of("The terminal couldn’t be opened.")); }
        finally { resuming = false; }
    }

    public async Task<string> CopyResumeAsync(Action<string> copy)
    {
        if (!CanResume) return "";
        try
        {
            var command = await Task.Run(() => backend.ResumeCommand(Chat));
            var caution = await CautionAsync();
            copy(command);
            return Phrase.Of("Copied. Paste it into PowerShell.") + (caution is null ? "" : $" {caution}");
        }
        catch (Exception e) { return App.Problem.Describe(e, Phrase.Of("The command couldn’t be copied. Another app may be using the clipboard.")); }
    }

    /// Claude Code takes a moment to say that it opened a conversation, and the others never do.
    private async Task<string?> CautionAsync() => (await Task.Run(() => backend.ResumeCaution(Chat)) is { } its
        ? HiddenNames.Said(its, Phrase.Of("This conversation may be open somewhere else too. If it goes on in two places at once, parts of it can be lost.")) : null)
        ?? (Resumed.TryGetValue(Chat.Key, out var at) && (Chat.Home.Provider != Provider.Claude || now() - at < TimeSpan.FromMinutes(1)) ? Phrase.Of("OmniGraft already opened this conversation in a terminal. If it goes on in two places at once, parts of it can be lost.") : null);

    public void Close()
    {
        closed.Cancel();
        searching?.Cancel();
    }

    /// The beginning of a text, but not half of a character.
    internal static string Start(string text, int length) => length >= text.Length ? text : text[..(length > 0 && char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)];

    internal static string OneLine(string text, int longest)
    {
        // Only the part that can be needed, because a step can be long.
        var line = string.Join(' ', Start(text, longest * 4).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length <= longest ? line : Start(line, longest - 1).TrimEnd() + "…";
    }
}
