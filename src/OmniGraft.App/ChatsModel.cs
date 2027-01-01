using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using OmniGraft.Core;

namespace OmniGraft.App;

internal enum GroupBy { Project, Date, App }

/// <summary>A place in a chat where the words were found. Words are the ones to make bold.</summary>
internal sealed record HitLine(string Label, string Text, IReadOnlyList<string> Words, StepPlace Place);

/// <summary>One conversation in the list. It stays the same object as long as the chat is there, so that the list keeps its place.</summary>
internal sealed class ChatRow(Chat chat) : TalkRow
{
    private sealed record Look(string Title, string Time, string Detail, string Heading, bool IsLast, string Spoken, string More, string When, string Rest, string Project, string Warning, ChatMatch? Match, string Letter = "", string? Colour = null, string? Picture = null);

    private Look look = new("", "", "", "", false, "", "", "", "", "", "", null, LetterOf(chat.Home), chat.Home.Colour, HiddenNames.Picture(chat.Home));

    public Chat Chat { get; private set; } = chat;
    public string Title => look.Title;
    public string Time => look.Time;
    public string Detail => look.Detail;
    public override string Heading => look.Heading;
    public override bool IsFirst => look.Heading.Length > 0;
    public override bool IsLast => look.IsLast;
    public Provider Provider => Chat.Home.Provider;
    public string Letter => look.Letter;
    public string? Colour => look.Colour;
    public string? Picture => look.Picture;
    /// The same in fixed places: the time without the day that stands above it, the project, what is quiet, and what the person should know.
    public string When => look.When;
    public string Project => look.Project;
    public string Rest => look.Rest;
    public string Warning => look.Warning;
    /// With little room, the project isn't beside it.
    public string Narrow => string.Join(" · ", new[] { Project, Rest }.Where(p => p.Length > 0));
    public string Spoken => look.Spoken;
    public IReadOnlyList<HitLine> Hits { get; private set; } = [];
    public string More => look.More;
    /// The helper agents of this conversation that have the words, oldest first.
    public IReadOnlyList<ChatMatch> Helpers { get; private set; } = [];
    public string HelperText => Helpers.Count == 0 ? "" : Phrase.Count(Helpers.Count, $"Also in 1 helper agent…", $"Also in {Numbers.Count(Helpers.Count):count} helper agents…");
    public ChatNote Note { get; private set; } = new();
    public string HelperHelp => Helpers.Count > 0 ? Phrase.Of("Ctrl+Enter shows its helper agents") : "";
    public override string ToString() => Spoken;

    public void Show(Chat chat, ChatNote note, ChatMatch? match, IReadOnlyList<ChatMatch> helpers, IReadOnlyList<string> words, string heading, bool isLast, bool namesProject, bool namesDay, DateTimeOffset now)
    {
        // Whatever opens it shows the person's own name for it.
        if (note.Name.Length > 0) chat = chat with { Title = note.Name };
        (Chat, Note) = (chat, note);
        var shownTags = note.Tags.Select(HiddenNames.Own).ToList();
        var tags = string.Join(" ", shownTags.Select(t => "#" + t));
        var title = chat.Title.Length > 0 ? HiddenNames.Own(chat.Title) : Phrase.Of("Without a title");
        chat = chat with { Branch = HiddenNames.Own(chat.Branch) };
        var time = ChatsModel.TimeOf(chat.Last, now);
        var project = ChatsModel.NameOf(chat.Project);
        static string Plain(Account its) => ChatsModel.TitleOf(its).Replace(":", "");
        var listedBy = chat.ListedBy is { } other ? Phrase.Of($"listed by {ChatsModel.TitleOf(other)}") : "";
        var spokenListedBy = chat.ListedBy is { } lister ? Phrase.Of($"listed by {Plain(lister)}") : "";
        var archived = chat.Archived ? Phrase.Of("archived") : chat.IsUnlisted && chat.Deleted is null ? Phrase.Of("not in ChatGPT’s list") : "";
        var warns = chat.Deleted is { IsWhole: false } || chat is { Deleted: null, IsKeptCopy: false, HasCopy: false } && KeptChats.IsEnding(chat, now, ChatsModel.EndsSoon);
        // Between others, or alone as the warning.
        string Kept(bool alone) => chat.Deleted is { } deleted ? deleted.Older.Length > 0 ? Phrase.Of(alone ? "Restored, earlier versions of files left" : "restored, earlier versions of files left")
            : deleted.IsWhole ? ChatsModel.DeletedAt(deleted.At, now) : Phrase.Of(alone ? "Deleting it was interrupted" : "deleting it was interrupted")
            : chat.IsKeptCopy ? Phrase.Of("only a copy is left") : chat.HasCopy ? Phrase.Of("copy kept") : KeptChats.IsEnding(chat, now, ChatsModel.EndsSoon) ? ChatsModel.EndOf(chat.EndsOn!.Value - now, chat.Home.Provider) : "";
        var kept = Kept(alone: false);
        var hidden = note.Hidden ? Phrase.Of("hidden", "a conversation") : "";
        var places = match is null ? 0 : match.Hits.Count + match.More;
        static string Join(string between, params string[] parts) => string.Join(between, parts.Where(p => p.Length > 0));
        var next = new Look(title, time,
            Join(" · ", ChatsModel.TitleOf(chat.Home), listedBy, namesProject ? project : "", chat.Branch, archived, kept, hidden, tags), heading, isLast,
            Join(Phrase.Comma, title, Plain(chat.Home), spokenListedBy, project, ChatsModel.LowerTimeOf(chat.Last, now), archived, kept, note.Pinned ? Phrase.Of("pinned") : "", hidden, note.Tags.Count > 0 ? Phrase.Of($"tags: {string.Join(Phrase.Comma, shownTags)}") : "", places == 0 ? "" : Phrase.Count(places, $"1 match", $"{Numbers.Count(places):count} matches"),
                helpers.Count == 0 ? "" : Phrase.Count(helpers.Count, $"found in 1 helper agent", $"found in {Numbers.Count(helpers.Count):count} helper agents")),
            match is { More: > 0 } ? Phrase.Count(match.More, $"and 1 more", $"and {Numbers.Count(match.More):count} more") : "",
            namesDay ? time : ClockTime.Text(Wording.Here(chat.Last, now)), Join(" · ", ChatsModel.TitleOf(chat.Home), listedBy, chat.Branch, archived, warns ? "" : kept, hidden, tags),
            namesProject ? project : "", warns ? Kept(alone: true) : "", match, LetterOf(chat.Home), chat.Home.Colour, HiddenNames.Picture(chat.Home));
        // Others can be as many as before.
        var its = helpers.OrderBy(m => m.Chat.Last).ThenBy(m => m.Chat.Key, StringComparer.Ordinal).ToList();
        if (next == look && its.SequenceEqual(Helpers)) return;
        if (match != look.Match) Hits = match?.Hits.Select(h => new HitLine(ChatsModel.LabelOf(h, chat), h.Extract, words, h.Place)).ToList() ?? [];
        (look, Helpers) = (next, its);
        Changed("");
    }
}

/// <summary>The rows on screen. A few changes are made one by one, so that the keyboard stays where it is. Many at once would take long.</summary>
internal sealed class ChatRows : ObservableCollection<ChatRow>
{
    private const int MostSteps = 60;

    public void Show(IReadOnlyList<ChatRow> wanted)
    {
        var (here, stays) = (this.ToHashSet(), wanted.ToHashSet());
        var kept = this.Where(stays.Contains).ToList();
        var moved = kept.Zip(wanted.Where(here.Contains)).Count(p => p.First != p.Second);
        if (Count - kept.Count + wanted.Count - kept.Count + moved > MostSteps)
        {
            Items.Clear();
            foreach (var row in wanted) Items.Add(row);
            OnPropertyChanged(new(nameof(Count)));
            OnPropertyChanged(new("Item[]"));
            OnCollectionChanged(new(NotifyCollectionChangedAction.Reset));
            return;
        }
        for (var i = Count - 1; i >= 0; i--) if (!stays.Contains(this[i])) RemoveAt(i);
        for (var i = 0; i < wanted.Count; i++)
        {
            if (i < Count && this[i] == wanted[i]) continue;
            if (here.Contains(wanted[i])) Move(IndexOf(wanted[i]), i);
            else Insert(i, wanted[i]);
        }
    }
}

/// <summary>The list of conversations and the search in them. Only the grouping is saved. Used from the UI thread only.</summary>
internal sealed partial class ChatsModel : Observable
{
    /// Shorter words are in nearly every conversation.
    private const int ShortestSearch = 2;
    private const string Every = "";
    private static readonly TimeSpan SaysEvery = TimeSpan.FromSeconds(5);

    private readonly IBackend backend;
    private readonly Func<IReadOnlyList<Account>> listed;
    private readonly Func<DateTimeOffset> now;
    private readonly CancellationTokenSource closed;
    private IReadOnlyList<Account> accounts = [];
    private readonly Dictionary<string, ChatList> lists = [];
    private readonly Dictionary<string, ChatRow> rows = [];
    /// Where the words were found, by the key of the chat.
    private readonly Dictionary<string, ChatMatch> matches = [];
    /// The same for the helper agents of a chat, by the key of that chat.
    private readonly Dictionary<string, List<ChatMatch>> helping = [];
    /// The search goes, or went, through the helper agents. That is a step of its own, because they can hold far more than all conversations.
    private bool amongHelpers;
    /// The search that is going on. One that was replaced must not change anything any more.
    private CancellationTokenSource? asked;
    private string account = Every, view = Current, search = "", unread = "", unsearched = "", unfound = "", unsorted = "", away = "";
    /// The choices of which conversations show, besides a tag, which begins with #.
    internal const string Current = "", Pinned = "pinned", Hidden = "hidden", Copies = "copies", Deleted = "deleted";
    /// Those that were deleted here and can be restored.
    private IReadOnlyList<Chat> deleted = [];
    private IReadOnlyDictionary<string, ChatNote> notes = new Dictionary<string, ChatNote>();
    /// Ends when the lists were read.
    private TaskCompletionSource listing = new();
    private IReadOnlyList<string> words = [];
    private GroupBy group;
    private bool relisting, showing, loading, loaded, searching;
    /// How much was searched, from 0 to 1. Null before it begins.
    private double? part;
    private bool stopped;
    /// How many conversations the last search couldn't read to the end.
    private int missed;
    private int missedHelpers;
    private ChatRow? selected;
    /// What the person chose. It is selected again when it comes back, such as after a search.
    private ChatRow? wished;

    public ChatsModel(IBackend backend, Func<IReadOnlyList<Account>> listed, Func<DateTimeOffset> now, CancellationToken quitting)
    {
        (this.backend, this.listed, this.now) = (backend, listed, now);
        closed = CancellationTokenSource.CreateLinkedTokenSource(quitting);
        LookAtAccounts();
    }

    /// How long nothing is typed before the text is searched.
    internal TimeSpan Pause { get; init; } = TimeSpan.FromMilliseconds(500);

    public ChatRows Rows { get; } = [];
    /// Before the rows are changed, and after it.
    public event Action? Showing;
    public event Action? Shown;
    /// The state is worth saying aloud.
    public event Action? Told;

    public IReadOnlyList<KeyValuePair<string, string>> AccountChoices { get; private set; } = [];
    /// A list that is being filled hands back null.
    public string? Account
    {
        get => relisting ? null : account;
        set
        {
            if (value is null || value == account) return;
            account = value;
            Changed();
            _ = LookInsideAsync(TimeSpan.Zero, keeps: true);
        }
    }

    public IReadOnlyList<KeyValuePair<string, string>> ViewChoices { get; private set; } = [new(Current, Phrase.Of("All", "conversations"))];
    /// Which conversations show. A list that is being filled hands back null.
    public string? View
    {
        get => relisting ? null : view;
        set { if (value is null || value == view) return; view = value; Changed(); Show(); }
    }

    private ChatNote NoteOf(Chat chat) => notes.GetValueOrDefault(ChatNotes.KeyOf(chat)) ?? new();
    /// Not one the person sorted, or it would be gone from where they put it.
    /// Nor when the other one is hidden, or neither would be seen.
    private bool IsCopy(Chat chat) => chat.CopyOf is { } of && NoteOf(chat).IsEmpty && !NoteOf(chat with { Id = of }).Hidden;
    private bool IsInView(Chat chat) => view == Deleted || (view == Copies ? IsCopy(chat) : !IsCopy(chat) && IsInView(NoteOf(chat)));
    private bool IsInView(ChatNote note) => view switch { Hidden => note.Hidden, Pinned => note is { Pinned: true, Hidden: false }, Current => !note.Hidden, _ => !note.Hidden && note.Tags.Contains(view[1..], StringComparer.CurrentCultureIgnoreCase) };
    public IReadOnlyList<string> AllTags => notes.Values.SelectMany(n => n.Tags).Distinct(StringComparer.CurrentCultureIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToList();

    private void LookAtNotes(Func<IReadOnlyDictionary<string, ChatNote>> read)
    {
        try { (notes, unsorted) = (read(), ""); }
        catch (Exception e) when (e is GraftException or System.IO.IOException or UnauthorizedAccessException) { unsorted = App.Problem.Describe(e, Phrase.Of("Names and tags couldn’t be read.")); }
        LookAtViews();
        Changed(nameof(Problem));
    }

    private void LookAtViews()
    {
        List<KeyValuePair<string, string>> choices = [new(Current, Phrase.Of("All", "conversations"))];
        if (notes.Values.Any(n => n.Pinned)) choices.Add(new(Pinned, Phrase.Of("Pinned", "conversations")));
        choices.AddRange(AllTags.Select(t => new KeyValuePair<string, string>("#" + t, "#" + HiddenNames.Own(t))));
        if (notes.Values.Any(n => n.Hidden)) choices.Add(new(Hidden, Phrase.Of("Hidden", "conversations")));
        if (lists.Values.Any(l => l.Chats.Any(IsCopy))) choices.Add(new(Copies, Phrase.Of("Copies", "conversations")));
        if (deleted.Count > 0) choices.Add(new(Deleted, Phrase.Of("Deleted", "conversations")));
        // The last one of its kind can be gone.
        if (choices.All(c => c.Key != view)) view = Current;
        if (!choices.SequenceEqual(ViewChoices))
        {
            relisting = true;
            Changed(nameof(View));
            ViewChoices = choices;
            Changed(nameof(ViewChoices));
            relisting = false;
        }
        Changed(nameof(View));
    }

    /// Null when the last change was saved.
    public string? SortProblem => unsorted.Length > 0 ? unsorted : null;
    internal static readonly TimeSpan EndsSoon = TimeSpan.FromDays(7);
    internal static string EndOf(TimeSpan left, Provider provider)
    {
        var (app, days) = (provider == Provider.Claude ? "Claude Code" : Providers.Label(provider), (int)left.TotalDays);
        return left <= TimeSpan.Zero ? Phrase.Of($"{app} deletes it when it next starts") : left < TimeSpan.FromDays(1) ? Phrase.Of($"{app} deletes it within a day")
            : left < TimeSpan.FromDays(2) ? Phrase.Of($"{app} deletes it tomorrow") : Phrase.Count(days, $"{app} deletes it in 1 day", $"{app} deletes it in {Numbers.Count(days):count} days");
    }

    private IReadOnlyList<Chat> Ending => Listed().SelectMany(l => l.Chats).Where(c => !IsCopy(c) && KeptChats.IsEnding(c, now(), EndsSoon)).DistinctBy(c => c.Key).ToList();
    /// The button beside the state, for those that are deleted soon.
    public string KeepText => keeping || Ending.Count is not (> 0 and var count) ? "" : Phrase.Count(count, $"_Keep a copy of 1 that is deleted soon", $"_Keep copies of {Numbers.Count(count):count} that are deleted soon");
    /// How the keeping went.
    public string Kept { get; private set => Set(ref field, value); } = "";
    private bool keeping;

    public Task KeepEndingAsync() => KeepAsync(Ending);
    public Task KeepAsync(IReadOnlyList<Chat> chats) => ChangeKeptAsync(chats.Where(KeptChats.CanKeep).ToList(), Phrase.Of("Keeping copies…"), its =>
        backend.KeepChats(its, closed.Token) is var count ? Phrase.Count(count, $"1 copy is kept.", $"{Numbers.Count(count):count} copies are kept.") : "");
    public Task ForgetKeptAsync(IReadOnlyList<Chat> chats) => ChangeKeptAsync(chats.Where(c => c.HasCopy).ToList(), Phrase.Of("Deleting…"), its =>
    {
        backend.ForgetKept(its);
        return Phrase.Count(its.Count, $"The copy is in the Recycle Bin.", $"{Numbers.Count(its.Count):count} copies are in the Recycle Bin.");
    });

    /// What to know before these are deleted, or null when that can't be found out or they can't be deleted now.
    public async Task<IReadOnlyList<string>?> NotesOnDeletingAsync(IReadOnlyList<Chat> chats)
    {
        if (keeping) return null;
        try { return await Task.Run(() => backend.NotesOnDeleting(chats, closed.Token), closed.Token); }
        catch (OperationCanceledException) { return null; }
        catch (Exception e) { Kept = App.Problem.Describe(e, Phrase.Of("That didn’t work.")); return null; }
    }

    public Task DeleteAsync(IReadOnlyList<Chat> chats) => ChangeKeptAsync(chats.Where(DeletedChats.CanDelete).ToList(), Phrase.Of("Deleting…"), its =>
        backend.DeleteChats(its, accounts, closed.Token) is var count ? Phrase.Count(count, $"1 conversation is deleted. Show > Deleted can bring it back.", $"{Numbers.Count(count):count} conversations are deleted. Show > Deleted can bring them back.") : "");
    /// The accounts that all of these can be copied to.
    public IReadOnlyList<Account> TargetsFor(IReadOnlyList<Chat> chats) => chats.Count == 0 || !chats.All(ChatCopies.CanCopy) ? [] : accounts.Where(a => chats.All(c => ChatCopies.CanTake(a, c))).ToList();
    public Task CopyAsync(IReadOnlyList<Chat> chats, Account target) => ChangeKeptAsync(chats, Phrase.Of("Copying…"), its =>
        (backend.CopyChats(its, target, closed.Token) is var count ? Phrase.Count(count, $"1 conversation is copied.", $"{Numbers.Count(count):count} conversations are copied.") : "") + (target.Provider == Provider.ChatGpt ? " " + AfterNextStart : ""));
    private static string AfterNextStart => Phrase.Of("If ChatGPT is open, it may show this only after its next start.");
    public Task SaveForAnotherPcAsync(IReadOnlyList<Chat> chats, string file) => ChangeKeptAsync(chats.Where(ChatPackages.CanPack).ToList(), Phrase.Of("Packing…"), its =>
    {
        var count = backend.SaveChats(its, file, closed.Token);
        return () => HiddenNames.Folder(System.IO.Path.GetFileName(file)) is var name ? $"{Phrase.Count(count, $"1 conversation is in {name}.", $"{Numbers.Count(count):count} conversations are in {name}.")} {Phrase.Of("On the other PC, use Import under Conversations.")}" : "";
    });

    /// The accounts that can get conversations from another PC.
    public IReadOnlyList<Account> Receivers => accounts.Where(a => a is { Provider: Provider.Claude or Provider.ChatGpt, IsPlace: false, LimitsOnly: false, IsExport: false }).ToList();
    /// What a file from another PC has, or null when it can't be opened now.
    public async Task<IReadOnlyList<PackedChat>?> LookAtAsync(string file)
    {
        if (exporting) return null;
        try { return await Task.Run(() => backend.LookAtChats(file), closed.Token); }
        catch (OperationCanceledException) { return null; }
        catch (Exception e) { ExportAnswer = App.Problem.Describe(e, Phrase.Of("That didn’t work.")); return null; }
    }
    public Task AddFromAnotherPcAsync(string file, Account target) => ChangeExportsAsync(Phrase.Of("Adding conversations…"), () =>
    {
        var (added, known) = backend.AddChats(file, target, closed.Token);
        return (added > 0 ? target : null, (added == 0 ? Phrase.Of("Nothing was added.") : Phrase.Count(added, $"Added 1 conversation.", $"Added {Numbers.Count(added):count} conversations."))
            + (known > 0 ? " " + Phrase.Count(known, $"1 conversation was there already.", $"{Numbers.Count(known):count} conversations were there already.") : "") + (added > 0 && target.Provider == Provider.ChatGpt ? " " + AfterNextStart : ""));
    });
    internal void TellOfImport(string text) => ExportAnswer = text;
    public Task ShowInAppAsync(IReadOnlyList<Chat> chats) => ChangeKeptAsync(chats.Where(ChatCopies.CanShow).ToList(), chats.All(c => c.Home.Provider == Provider.Claude) ? Phrase.Of("Adding it to the list…") : Phrase.Of("Asking Codex…"), its =>
        chats.All(c => c.Home.Provider == Provider.Claude) ? backend.ShowChats(its) is var added ? Phrase.Count(added, $"1 conversation is in the Claude app’s list now.", $"{Numbers.Count(added):count} conversations are in the Claude app’s list now.") : "" : (backend.ShowChats(its) is var count ? Phrase.Count(count, $"1 conversation is in ChatGPT’s list again.", $"{Numbers.Count(count):count} conversations are in ChatGPT’s list again.") : "") + " " + AfterNextStart);
    /// Not one that is back, of which only earlier versions of some files are left.
    public static bool CanRestore(Chat chat) => chat.Deleted is { Older: "" };
    public Task ShowOlderAsync(Chat chat) => ChangeKeptAsync([chat], Phrase.Of("Opening the folder…"), its => { backend.ShowLeftFolder(its[0].Deleted!.Older); return ""; });
    public Task RestoreAsync(IReadOnlyList<Chat> chats) => ChangeKeptAsync(chats.Where(CanRestore).ToList(), Phrase.Of("Restoring…"), its =>
        backend.RestoreChats(its, closed.Token) is var count ? Phrase.Count(count, $"1 conversation is back.", $"{Numbers.Count(count):count} conversations are back.") : "");
    public Task FinishDeletingAsync(IReadOnlyList<Chat> chats) => ChangeKeptAsync(chats.Where(c => c.Deleted is { IsWhole: false }).ToList(), Phrase.Of("Deleting…"), its => { backend.FinishDeleting(its); return Phrase.Of("Done."); });
    public Task ForgetDeletedAsync(IReadOnlyList<Chat> chats) => ChangeKeptAsync(chats.Where(c => c.Deleted is { IsWhole: true }).ToList(), Phrase.Of("Deleting…"), its =>
    {
        backend.ForgetDeleted(its);
        return Phrase.Count(its.Count, $"1 conversation is in the Recycle Bin.", $"{Numbers.Count(its.Count):count} conversations are in the Recycle Bin.");
    });

    private Task ChangeKeptAsync(IReadOnlyList<Chat> its, string during, Func<IReadOnlyList<Chat>, string> change) => ChangeKeptAsync(its, during, chosen => { var answer = change(chosen); return () => answer; });
    /// The answer is made on the thread of the window, as the names in it can be hidden.
    private async Task ChangeKeptAsync(IReadOnlyList<Chat> its, string during, Func<IReadOnlyList<Chat>, Func<string>> change)
    {
        if (keeping || its.Count == 0) return;
        (keeping, Kept) = (true, during);
        Changed(nameof(KeepText));
        string answer;
        try { answer = (await Task.Run(() => change(its), closed.Token))(); }
        catch (OperationCanceledException) { return; }
        catch (Exception e) { answer = App.Problem.Describe(e, Phrase.Of("That didn’t work.")); }
        finally { keeping = false; }
        if (closed.IsCancellationRequested) return;
        Kept = answer;
        // A look that began before may have missed it.
        while (loading) await listing.Task;
        await LoadAsync();
        Changed(nameof(KeepText));
    }

    public IReadOnlyList<Account> Exports => accounts.Where(a => a.IsExport).ToList();
    /// What came of opening or removing one, beside the button.
    public string ExportAnswer { get; private set => Set(ref field, value); } = "";
    private bool exporting;
    /// Copies, deletes, opens or searches files now.
    public bool IsAtWork => exporting || keeping || searching;
    public bool CanChangeExports => !exporting;

    /// Shows the conversations of the export afterwards.
    public Task OpenExportAsync(IReadOnlyList<string> files) => ChangeExportsAsync(Phrase.Of("Looking for conversations…"), () =>
    {
        var (export, count, unread) = backend.OpenExport(files, closed.Token);
        return (export, Phrase.Count(count, $"Opened 1 conversation.", $"Opened {Numbers.Count(count):count} conversations.")
            + (unread > 0 ? " " + Phrase.Count(unread, $"1 conversation in the file couldn’t be read.", $"{Numbers.Count(unread):count} conversations in the file couldn’t be read.") : "") + " " + Phrase.Of("OmniGraft has its own copy now, so you can move or delete the file."));
    });

    public Task CloseExportAsync(Account export) => ChangeExportsAsync(Phrase.Of("Removing…"), () => { backend.CloseExport(export); return (null, Phrase.Of("Removed. OmniGraft’s copy is in the Recycle Bin.")); });

    private async Task ChangeExportsAsync(string during, Func<(Account? Shown, string Answer)> change)
    {
        if (exporting) return;
        (exporting, ExportAnswer) = (true, during);
        Changed(nameof(CanChangeExports));
        var (shown, answer) = ((Account?)null, "");
        try { (shown, answer) = await Task.Run(change, closed.Token); }
        catch (OperationCanceledException) { return; }
        catch (Exception e) { answer = App.Problem.Describe(e, Phrase.Of("That didn’t work.")); }
        finally { exporting = false; }
        if (closed.IsCancellationRequested) return;
        ExportAnswer = answer;
        Changed(nameof(CanChangeExports));
        // A look that began before knows nothing of it.
        while (loading) await listing.Task;
        await LoadAsync();
        if (shown is not null && accounts.Any(a => Key(a) == Key(shown))) Account = Key(shown);
    }

    /// Changes how some conversations are sorted. What went wrong is told as a problem.
    public void Sort(IReadOnlyList<ChatRow> its, Func<ChatNote, ChatNote> change)
    {
        if (its.Count == 0) return;
        LookAtNotes(() => backend.ChangeChatNotes(its.Select(r => r.Chat).ToList(), change));
        Show();
    }

    public GroupBy Group { get => group; set { if (value == group) return; group = value; Changed(); Show(); Grouped?.Invoke(value); } }
    /// The person chose another grouping.
    internal Action<GroupBy>? Grouped { get; init; }

    public string Search
    {
        get => search;
        set
        {
            if (value == search) return;
            var before = words;
            (search, aside) = (value, "");
            words = ChatSearch.Words(value);
            Changed();
            // Only a space, or a quote that is still open.
            if (words.SequenceEqual(before)) { if (words.Count > 0) Show(); return; }
            _ = LookInsideAsync(Pause);
        }
    }

    public ChatRow? Selected
    {
        get => selected;
        // The list lets go of a row that moves.
        set { if (showing || value == selected) return; selected = wished = value; Changed(); Changed(nameof(CanOpen)); Changed(nameof(CanSort)); }
    }
    /// One that is deleted has to be restored first.
    public bool CanOpen => selected is { Chat.Deleted: null };
    public bool CanSort => selected is not null;
    public bool IsSearching => searching && !loading;

    /// After the conversations were searched, or when the search in the helpers was stopped.
    public bool CanSearchHelpers => LooksInside && loaded && !loading && !searching && (stopped ? amongHelpers : !amongHelpers) && Listed().Any(l => l.Chats.Any(ChatSearch.HasHelpers));

    /// Every conversation of every account, once the list was read, and what isn't among them.
    public async Task<AllChats> AllAsync()
    {
        if (!loaded && !loading) _ = LoadAsync();
        while (loading) await listing.Task;
        return new(lists.Values.SelectMany(l => l.Chats).DistinctBy(c => c.Key).ToList(), accounts.Sum(a => lists.TryGetValue(Key(a), out var its) ? SecretSearch.LostIn(a, its) : 0), () => string.Join(" ", new[]
        {
            away, unread, Unlisted,
        }.Where(t => t.Length > 0))) { Homes = accounts.Except(gone).ToList() };
    }
    public PastMapModel PastMap() => new(backend, AllAsync, closed.Token);
    public SecretsModel Secrets() => new(backend, AllAsync, now, closed.Token);
    /// Not beside the answer of a search, which is about something else.
    public bool CanLookForSecrets => loaded && !loading && words.Count == 0 && view != Deleted && lists.Values.Any(l => l.Chats.Count > 0);

    /// Titles, folders and ids are matched at once, and the text only from this length on.
    private bool LooksInside => words.Sum(w => w.Length) >= ShortestSearch;

    public string Problem => string.Join(" ", new[] { away, unfound, unsorted, unread, Unlisted, unsearched }.Where(t => t.Length > 0));

    /// The state begins with something that couldn't be read, which is worth a second line where there is little room.
    public bool IsIncomplete => !loading && !searching && !stopped && (words.Count > 0 ? Rows.Count > 0 && Missed.Length > 0 : view != Deleted && Listed().Any(l => l.Unreadable > 0));

    public string Status
    {
        get
        {
            var count = Rows.Count;
            if (loading) return Phrase.Of("Looking for conversations…");
            if (searching) return $"{(part is not { } done ? Phrase.Of(amongHelpers ? "Searching helper agents…" : "Searching…") : amongHelpers ? Phrase.Of($"Searching helper agents: {Percent(done)}.") : Phrase.Of($"Searching: {Percent(done)}."))} {SoFar(count)}";
            if (stopped) return $"{(part is { } at ? Phrase.Of($"Stopped at {Percent(at)}.") : Phrase.Of("Stopped."))} {SoFar(count)}";
            if (words.Count > 0) return count > 0 ? string.Join(" ", new[]
            {
                Missed, Phrase.Count(count, $"1 conversation found.", $"{Numbers.Count(count):count} conversations found."), view != Hidden && hidden > 0 ? Phrase.Count(hidden, $"1 more hidden.", $"{Numbers.Count(hidden):count} more hidden.") : "",
            }.Where(t => t.Length > 0)) : "";
            if (view == Deleted) return count == 0 ? "" : Phrase.Count(count, $"1 conversation. It takes up room until you delete it for good.", $"{Numbers.Count(count):count} conversations. They take up room until you delete them for good.");
            var shown = Listed().ToList();
            var (copies, broken) = (shown.Sum(l => l.Copies), shown.Sum(l => l.Unreadable));
            return string.Join(" ", new[]
            {
                // First, because a low window shows only the beginning of this.
                broken > 0 ? Phrase.Count(broken, $"1 conversation couldn’t be read.", $"{Numbers.Count(broken):count} conversations couldn’t be read.") : "",
                count > 0 ? Phrase.Count(count, $"1 conversation.", $"{Numbers.Count(count):count} conversations.") : "",
                copies == 0 ? "" : Phrase.Count(copies, $"1 copy of a Claude chat in ChatGPT is left out.", $"{Numbers.Count(copies):count} copies of Claude chats in ChatGPT are left out."),
                view != Hidden && hidden > 0 ? Phrase.Count(hidden, $"1 conversation hidden.", $"{Numbers.Count(hidden):count} conversations hidden.") : "",
                view != Copies && copied > 0 ? Phrase.Count(copied, $"1 copy is left out.", $"{Numbers.Count(copied):count} copies are left out.") : "",
            }.Where(t => t.Length > 0));
        }
    }

    /// In place of the list, when there is nothing in it.
    public string EmptyText => Rows.Count > 0 || loading || searching || stopped || !loaded ? ""
        : view != Hidden && hidden > 0 ? Phrase.Of(words.Count > 0 ? "Only hidden conversations have these words. Choose Hidden under Show to see them." : "Only hidden conversations are here. Choose Hidden under Show to see them.")
        : view != Current && words.Count == 0 ? Phrase.Of("None of the conversations shown under this choice are in this account.")
        : words.Count > 0 ? LooksInside ? $"{Phrase.Of($"Nothing found for “{search.Trim()}”.")} {Phrase.Of(amongHelpers ? "Claude’s helper agents don’t have it either." : "Helper agents aren’t searched.")} {Missed}".TrimEnd()
            : $"{Phrase.Of($"No title, folder or ID contains “{search.Trim()}”.")} {Phrase.Count(ShortestSearch, $"Type at least 1 character to search the text too.", $"Type at least {Numbers.Count(ShortestSearch):count} characters to search the text too.")}"
        // They may be in what couldn't be read.
        : unread.Length > 0 || failed.Count + gone.Count > 0 || Listed().Any(l => l.Unreadable > 0) ? ""
        : account != Every && lists.Values.Any(l => l.Chats.Count > 0) ? Phrase.Of($"No conversations of {AccountChoices.First(a => a.Key == account).Value} were found on this PC.")
        : Phrase.Of($"No conversations of {AppsHere} were found on this PC. Chats on claude.ai and chatgpt.com aren’t stored here, but Import above opens the file they send when you ask for your data.");
    /// The newer ones only for somebody who has them.
    private string AppsHere
    {
        get
        {
            string[] apps = ["Claude Code", "Codex", "Antigravity", .. accounts.Select(a => a.Provider).Where(p => !AppParts.HasDesktop(p)).Distinct().Order().Select(Providers.Label)];
            return Phrase.Of($"{string.Join(Phrase.Comma, apps[..^1])} or {apps[^1]}");
        }
    }
    private string Missed => string.Join(" ", new[]
    {
        missed == 0 ? "" : Phrase.Count(missed, $"1 conversation couldn’t be searched to the end.", $"{Numbers.Count(missed):count} conversations couldn’t be searched to the end."),
        missedHelpers == 0 ? "" : Phrase.Count(missedHelpers, $"1 helper agent couldn’t be searched to the end.", $"{Numbers.Count(missedHelpers):count} helper agents couldn’t be searched to the end."),
    }.Where(t => t.Length > 0));
    public bool CanClear => EmptyText.Length > 0 && words.Count > 0;

    private IReadOnlyList<Account> AccountsNow()
    {
        var all = listed();
        return [.. all, .. TokenPlaces.Accounts(Choices(), all), .. OpenedExports()];
    }

    /// When everything was last read to the end.
    private DateTimeOffset read;
    private static readonly TimeSpan IsOldAfter = TimeSpan.FromMinutes(1);

    /// For someone who comes back to the list. What they are looking for, or stopped looking for, isn't begun anew.
    public Task LoadIfOldAsync()
    {
        if (!loaded && away.Length == 0 || loading || searching || stopped || amongHelpers && words.Count > 0 || keeping || exporting) return Task.CompletedTask;
        return away.Length > 0 || (now() - read).Duration() >= IsOldAfter || HaveAccountsChanged() ? LoadAsync() : Task.CompletedTask;
    }

    private bool HaveAccountsChanged()
    {
        static IEnumerable<(string, string, string?, string?, string?, string?)> Marks(IEnumerable<Account> its) => its.Select(a => (Key(a), TitleOf(a), a.HomeDir, a.Initials, a.Colour, a.Picture));
        var before = unread;
        try { return !Marks(AccountsNow()).SequenceEqual(Marks(accounts)); }
        // Asking says nothing about what the list on screen misses.
        finally { unread = before; }
    }

    /// Another clock was chosen.
    public void TimesChanged() => Show();

    /// What was looked for when the names were hidden, as it can be one of them.
    private string aside = "";

    /// The names were hidden, or can be seen again. The chosen conversation stays, and what is found is what the list has then.
    public void NamesChanged()
    {
        LookAtAccounts();
        LookAtViews();
        (unread, unsearched, unfound, unsorted) = (HiddenNames.Said(unread, Phrase.Of("Some conversations couldn’t be read. Refresh to try again.")), HiddenNames.Said(unsearched, Phrase.Of("The search couldn’t be finished.")),
            HiddenNames.Said(unfound, Phrase.Of("The conversation wasn’t found.")), HiddenNames.Said(unsorted, Phrase.Of("Names and tags couldn’t be read.")));
        (Kept, ExportAnswer) = (HiddenNames.Said(Kept, ""), HiddenNames.Said(ExportAnswer, ""));
        Changed(nameof(Problem));
        // Dropped by a search that is typed meanwhile.
        if (HiddenNames.Hides) { var typed = search; Search = ""; aside = typed; }
        else if (aside.Length > 0) Search = aside;
        Show();
    }

    /// What came of earlier actions, when the page is left. One that still runs answers later.
    public void ForgetAnswers()
    {
        if (!keeping) Kept = "";
        if (!exporting) ExportAnswer = "";
        if (unfound.Length > 0) { unfound = ""; Changed(nameof(Problem)); }
    }

    /// They can be added, renamed and removed while the window is open.
    private void LookAtAccounts()
    {
        accounts = AccountsNow();
        foreach (var gone in lists.Keys.Except(accounts.Select(Key)).ToList()) lists.Remove(gone);
        if (account != Every && accounts.All(a => Key(a) != account)) account = Every;
        List<KeyValuePair<string, string>> choices = [new(Every, Phrase.Of("All accounts")), .. accounts.Select(a => new KeyValuePair<string, string>(Key(a), TitleOf(a)))];
        if (choices.SequenceEqual(AccountChoices)) return;
        // The box would show nothing if its list changed under a choice, so it has none meanwhile.
        relisting = true;
        Changed(nameof(Account));
        AccountChoices = choices;
        Changed(nameof(AccountChoices));
        relisting = false;
        Changed(nameof(Account));
    }

    /// A folder that can't be read only leaves them out.
    private IReadOnlyList<Account> OpenedExports()
    {
        try { return backend.Exports(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    /// Which folders were added is saved with the choices about tokens.
    private TokenChoices Choices()
    {
        try { (var choices, unread) = (backend.LoadTokenChoices(), ""); return choices; }
        catch (Exception e) when (TokenCounting.IsUnreadable(e)) { unread = App.Problem.Describe(e, Phrase.Of("The list of added folders couldn’t be read.")) + " " + Phrase.Of("Conversations in folders you added may be missing."); return new(); }
    }

    /// Those whose conversations couldn't be read, and those whose folder can't be found. Named only when it is shown.
    private IReadOnlyList<Account> failed = [], gone = [];
    private string Unlisted => string.Join(" ", new[]
    {
        failed.Count > 0 ? Phrase.Of($"The conversations of {And(failed.Select(TitleOf).ToList())} couldn’t be read. Try again in a moment.") : "",
        gone.Count > 0 ? gone.Count == 1 ? Phrase.Of($"The folder of {TitleOf(gone[0])} can’t be found now.") : Phrase.Of($"The folders of {And(gone.Select(TitleOf).ToList())} can’t be found now.") : "",
    }.Where(t => t.Length > 0));

    /// Looks at every account anew. What was read before stays until then, and for good when an account can't be read now.
    public async Task LoadAsync()
    {
        if (loading || closed.IsCancellationRequested) return;
        (loading, listing, unfound, away) = (true, new(TaskCreationOptions.RunContinuationsAsynchronously), "", "");
        // The search begins again afterwards.
        asked?.Cancel();
        (asked, searching, stopped, unsearched) = (null, false, false, "");
        LookAtAccounts();
        LookAtNotes(backend.LoadChatNotes);
        (failed, gone) = ([], []);
        Show();
        // What is still wrong is said once, at the end.
        if (Problem.Length == 0) Changed(nameof(Problem));
        var cancel = closed.Token;
        var (unlisted, lost) = (new List<Account>(), new List<Account>());
        var find = backend.WhoLists(accounts);
        try
        {
            async Task<(Account Account, ChatList? List, bool Gone)> Read(Account one)
            {
                try
                {
                    return await Task.Run<(Account, ChatList?, bool)>(() =>
                    {
                        if (TokenPlaces.IsGone(one)) return (one, null, true);
                        var list = backend.LoadChats(one, cancel);
                        // Linux may have stopped meanwhile, and then the list is empty or cut short.
                        if (TokenPlaces.LinuxOf(one.HomeDir ?? "") is not null && TokenPlaces.IsGone(one)) return (one, null, true);
                        return (one, list with { Chats = list.Chats.Select(c => c with { ListedBy = find(c) ?? c.ListedBy }).ToList() }, false);
                    }, cancel);
                }
                // A record can be damaged in many ways, and one account never ends the others.
                catch (Exception e) when (e is not OperationCanceledException) { return (one, null, false); }
            }
            await foreach (var task in Task.WhenEach(accounts.Select(Read).ToList()).WithCancellation(cancel))
            {
                var (one, list, isGone) = await task;
                if (list is not null) lists[Key(one)] = list;
                else (isGone ? lost : unlisted).Add(one);
                LookAtViews();
                Show();
            }
            // Before whoever waits for the list goes on.
            (failed, gone) = (unlisted, lost);
        }
        catch (OperationCanceledException)
        {
            if (cancel.IsCancellationRequested) return;
            // Nothing is closing: erasing sent whoever reads in the folders away.
            (loading, away) = (false, Phrase.Of("OmniGraft is erasing its data, so the conversations weren’t read. Refresh when that is over."));
            Show();
            Changed(nameof(Problem));
            return;
        }
        finally { loading = false; listing.TrySetResult(); }
        try { deleted = await Task.Run(() => backend.DeletedChats(accounts), cancel); }
        catch (OperationCanceledException) { return; }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { } // what was read before stays
        LookAtViews();
        (loaded, read) = (true, now());
        if (LooksInside) await LookInsideAsync(TimeSpan.Zero, keeps: true);
        else { Show(); Told?.Invoke(); }
        if (Problem.Length > 0) Changed(nameof(Problem));
    }

    /// The conversation a link names, among all accounts whatever is shown. The newest of several copies, or null when there is none.
    public async Task<Chat?> FindAsync(ChatLink link)
    {
        Chat? Look() => lists.Values.SelectMany(l => l.Chats).Where(c => c.Home.Provider == link.Provider && c.Id.Equals(link.Id, StringComparison.OrdinalIgnoreCase)).MaxBy(c => c.Last);
        if (unfound.Length > 0) { unfound = ""; Changed(nameof(Problem)); }
        // It may be newer than the list, so that is read once more before giving up.
        if (loading) await listing.Task;
        if (Look() is { } known) return known;
        if (closed.IsCancellationRequested) return null;
        if (!loading) _ = LoadAsync();
        await listing.Task;
        if (closed.IsCancellationRequested) return null;
        if (Look() is { } found) return found;
        unfound = Phrase.Of("The conversation in this link wasn’t found. It may be deleted, or belong to an account or folder that isn’t in OmniGraft.");
        Changed(nameof(Problem));
        return null;
    }

    /// Without the pause, and once more if it is done already.
    public Task SearchNowAsync() => LooksInside && (!searching || part is null) ? LookInsideAsync(TimeSpan.Zero, keeps: true) : Task.CompletedTask;

    /// Goes on from the conversations to their helper agents.
    public Task SearchHelpersAsync() => CanSearchHelpers ? LookInsideAsync(TimeSpan.Zero, keeps: true, goesOn: true) : Task.CompletedTask;

    /// The helper agents of a conversation that have the words, and where the first is in each.
    public (HelpersModel List, Func<Chat, StepPlace?> PlaceIn) ListHelpers(ChatRow row)
    {
        var found = row.Helpers.ToDictionary(m => m.Chat.Key, m => m.Hits[0].Place);
        var its = row.Helpers.Select(m => m.Chat).ToList();
        return (new(backend, Phrase.Of($"“{search.Trim()}” in: {row.Title}"), its, its, now), helper => found.TryGetValue(helper.Key, out var place) ? place : null);
    }

    public void Stop()
    {
        if (!searching) return;
        asked?.Cancel();
        (asked, searching, stopped) = (null, false, true);
        Show();
        Told?.Invoke();
    }

    public void Close()
    {
        closed.Cancel();
        (asked, searching) = (null, false);
    }

    /// The day may be another one by now.
    public void LookAgain() { if (loaded) Show(); }

    /// Searches the text of the chosen accounts' chats. Earlier answers to the same words can stay until the new ones are there.
    private async Task LookInsideAsync(TimeSpan pause, bool keeps = false, bool goesOn = false)
    {
        asked?.Cancel();
        (asked, part, stopped, missed, missedHelpers, amongHelpers) = (null, null, false, goesOn ? missed : 0, 0, goesOn);
        helping.Clear();
        if (unsearched.Length > 0) { unsearched = ""; Changed(nameof(Problem)); }
        if (!keeps) matches.Clear();
        searching = LooksInside && !closed.IsCancellationRequested;
        Show();
        // Begins once the list is there.
        if (!searching || loading) return;
        using var mine = CancellationTokenSource.CreateLinkedTokenSource(closed.Token);
        asked = mine;
        var (cancel, text, heard) = (mine.Token, search, new Heard());
        try
        {
            if (pause > TimeSpan.Zero) await Task.Delay(pause, cancel);
            var chats = Listed().SelectMany(l => l.Chats).OrderByDescending(c => c.Last).ToList();
            var (fresh, said) = (new HashSet<string>(), now());
            part = 0;
            var work = Task.Run(() => goesOn ? backend.SearchHelpers(chats, text, (chat, match) => heard.Helpers.Enqueue((chat, match)), heard, cancel)
                : backend.SearchChats(chats, text, heard.Found.Enqueue, heard, cancel), cancel);
            void Take()
            {
                while (heard.Found.TryDequeue(out var match)) { matches[match.Chat.Key] = match; fresh.Add(match.Chat.Key); }
                while (heard.Helpers.TryDequeue(out var one))
                    if (helping.TryGetValue(one.Of.Key, out var its)) its.Add(one.Match);
                    else helping[one.Of.Key] = [one.Match];
                part = heard.Part;
                Show();
            }
            while (!work.IsCompleted)
            {
                // All that came meanwhile at once, or many answers would keep the window busy.
                await Task.WhenAny(work, Task.Delay(100, cancel));
                if (cancel.IsCancellationRequested) break;
                Take();
                if (now() - said < SaysEvery || work.IsCompleted) continue;
                said = now();
                Told?.Invoke();
            }
            var left = await work;
            cancel.ThrowIfCancellationRequested();
            if (goesOn) missedHelpers = left;
            else missed = left;
            if (!goesOn) foreach (var old in matches.Keys.Except(fresh).ToList()) matches.Remove(old);
            searching = false;
            Take();
        }
        // Stopped, replaced or closed. Whoever did that has shown it.
        catch (Exception) when (cancel.IsCancellationRequested) { return; }
        catch (Exception e)
        {
            (searching, stopped, unsearched) = (false, true, App.Problem.Describe(e, Phrase.Of("The search couldn’t be finished.")));
            Show();
            Changed(nameof(Problem));
        }
        finally { if (asked == mine) asked = null; }
        Told?.Invoke();
    }

    /// What a search says from its own threads.
    private sealed class Heard : IProgress<double>
    {
        private double part;
        public ConcurrentQueue<ChatMatch> Found { get; } = [];
        public ConcurrentQueue<(Chat Of, ChatMatch Match)> Helpers { get; } = [];
        public double Part => Volatile.Read(ref part);
        public void Report(double value) => Volatile.Write(ref part, value);
    }

    /// The lists of the chosen accounts.
    private IEnumerable<ChatList> Listed() => lists.Where(l => account == Every || l.Key == account).Select(l => l.Value);

    private void Show()
    {
        Showing?.Invoke();
        var (at, time) = (selected is null ? -1 : Rows.IndexOf(selected), now());
        var chats = new Dictionary<string, Chat>();
        // Two entries can use one folder.
        foreach (var chat in view == Deleted ? deleted.Where(c => account == Every || Key(c.Home) == account) : Listed().SelectMany(l => l.Chats)) chats.TryAdd(chat.Key, chat);
        var fitting = chats.Values.Where(c => words.Count == 0 || matches.ContainsKey(c.Key) || helping.ContainsKey(c.Key) || Fits(c)).OrderByDescending(c => c.Last).ThenBy(c => c.Key, StringComparer.Ordinal).ToList();
        (hidden, copied, fitting) = (view == Deleted ? 0 : fitting.Count(c => NoteOf(c).Hidden), view == Deleted ? 0 : fitting.Count(IsCopy), fitting.Where(IsInView).ToList());
        var wanted = new List<ChatRow>();
        // The group with the newest chat comes first.
        foreach (var (name, members) in Pins(fitting).Concat(Groups(fitting.Where(c => !IsApart(c)).ToList(), time)))
            for (var i = 0; i < members.Count; i++)
            {
                var chat = members[i];
                if (!rows.TryGetValue(chat.Key, out var row)) rows[chat.Key] = row = new(chat);
                row.Show(chat, NoteOf(chat), words.Count > 0 ? matches.GetValueOrDefault(chat.Key) : null, words.Count > 0 && helping.TryGetValue(chat.Key, out var helpers) ? helpers : [], words, i == 0 ? $"{name} ({Numbers.Count(members.Count)})" : "", i == members.Count - 1, group != GroupBy.Project || IsApart(chat), group != GroupBy.Date || IsApart(chat) || (time.Date - Wording.Here(chat.Last, time).Date).Days > 1, time);
                wanted.Add(row);
            }
        showing = true;
        Rows.Show(wanted);
        var there = lists.Values.SelectMany(l => l.Chats).Concat(deleted).Select(c => c.Key).ToHashSet();
        foreach (var gone in rows.Keys.Where(k => !there.Contains(k)).ToList()) rows.Remove(gone);
        // One that is only hidden comes back. In place of one that is gone, its neighbour is chosen.
        if (wished is not null && !rows.ContainsKey(wished.Chat.Key)) wished = at >= 0 && wanted.Count > 0 ? wanted[Math.Min(at, wanted.Count - 1)] : null;
        selected = wished is not null && Rows.Contains(wished) ? wished : null;
        showing = false;
        foreach (var name in new[] { nameof(Selected), nameof(CanOpen), nameof(CanSort), nameof(IsSearching), nameof(Status), nameof(EmptyText), nameof(CanClear), nameof(CanSearchHelpers), nameof(CanLookForSecrets), nameof(KeepText) }) Changed(name);
        Shown?.Invoke();
    }

    /// Pinned ones stand above the groups, but among themselves they need no heading of that name.
    private bool IsApart(Chat chat) => view != Pinned && NoteOf(chat).Pinned;
    private IEnumerable<(string Name, List<Chat> Chats)> Pins(List<Chat> chats) => chats.Where(IsApart).ToList() is { Count: > 0 } pins ? [(Phrase.Of("Pinned", "conversations"), pins)] : [];
    private int hidden, copied;

    private IEnumerable<(string Name, List<Chat> Chats)> Groups(List<Chat> chats, DateTimeOffset time)
    {
        if (group == GroupBy.App) return chats.GroupBy(c => c.Home.Provider).OrderBy(g => g.Key).Select(g => (Providers.Label(g.Key), g.ToList()));
        if (group == GroupBy.Date) return chats.GroupBy(c => DayOf(c.Last, time)).Select(g => (g.Key, g.ToList()));
        var projects = chats.GroupBy(c => c.Project, StringComparer.OrdinalIgnoreCase).ToList();
        // By the whole path when two have the same name.
        var twice = projects.GroupBy(p => NameOf(p.Key), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return projects.Select(p => (NameOf(p.Key) is { Length: > 0 } name ? twice.Contains(name) ? HiddenNames.Folder(p.Key) : name : Phrase.Of("Folder not recorded"), p.ToList()));
    }

    private bool Fits(Chat chat) => words.All(w => ((string[])[chat.Title, chat.Folder, chat.Branch, IdFor(chat, w), NoteOf(chat).Name, .. NoteOf(chat).Tags.Select(t => "#" + t)]).Any(t => t.Contains(w, StringComparison.OrdinalIgnoreCase)));

    /// Every ID of Kimi begins with the same word, which would be found in all of them.
    private static string IdFor(Chat chat, string word) => chat.Id.StartsWith(OfKimi, StringComparison.OrdinalIgnoreCase) && !word.StartsWith(OfKimi, StringComparison.OrdinalIgnoreCase) ? chat.Id[OfKimi.Length..] : chat.Id;
    private const string OfKimi = "session_";

    private static string Key(Account a) => $"{a.Provider}/{a.DataDir}";
    internal static string TitleOf(Account a) => a is { IsPlace: true, IsExport: false } ? Phrase.Of($"{HiddenNames.WithApp(a, ": ")} (added folder)") : HiddenNames.WithApp(a, ": ");
    internal static string NameOf(string path) => LastOf(HiddenNames.Folder(path));
    private static string LastOf(string path) => path.LastIndexOf('\\') is var at && at >= 0 && at < path.Length - 1 ? path[(at + 1)..] : path;
    private static string SoFar(int count) => count == 0 ? Phrase.Of("No conversations so far.") : Phrase.Count(count, $"1 conversation so far.", $"{Numbers.Count(count):count} conversations so far.");
    private static string And(IReadOnlyList<string> names) => names.Count == 1 ? names[0] : names.Skip(1).Aggregate(names[0], (all, name) => Phrase.Of($"{all} and {name}"));
    /// Never 100% before the end.
    private static string Percent(double part) => $"{Math.Floor(Math.Clamp(part, 0, 0.99) * 100):0}%";

    /// After something else.
    internal static string LowerTimeOf(DateTimeOffset at, DateTimeOffset now) => DaysSince(at, now) switch { 0 => Phrase.Of($"today {Clock(at, now)}"), 1 => Phrase.Of($"yesterday {Clock(at, now)}"), _ => TimeOf(at, now) };
    internal static string DeletedAt(DateTimeOffset at, DateTimeOffset now) => DaysSince(at, now) switch { 0 => Phrase.Of($"deleted today {Clock(at, now)}"), 1 => Phrase.Of($"deleted yesterday {Clock(at, now)}"), _ => Phrase.Of($"deleted {TimeOf(at, now)}") };
    private static string Clock(DateTimeOffset at, DateTimeOffset now) => ClockTime.Text(Wording.Here(at, now));
    private static int DaysSince(DateTimeOffset at, DateTimeOffset now) => (now.Date - Wording.Here(at, now).Date).Days;
    internal static string TimeOf(DateTimeOffset at, DateTimeOffset now)
    {
        var here = Wording.Here(at, now);
        return DaysSince(at, now) switch
        {
            0 => Phrase.Of($"Today {ClockTime.Text(here)}"), 1 => Phrase.Of($"Yesterday {ClockTime.Text(here)}"),
            _ => here.Year == now.Year ? Wording.Capital(Wording.At(at, now)) : Wording.Day(at, now),
        };
    }

    private static string DayOf(DateTimeOffset at, DateTimeOffset now)
    {
        var here = Wording.Here(at, now);
        return (now.Date - here.Date).Days switch
        {
            <= 0 => Phrase.Of("Today"), 1 => Phrase.Of("Yesterday"), < 7 => Phrase.Of("Last 7 days"), < 30 => Phrase.Of("Last 30 days"), _ => here.DateTime.ToString("MMMM yyyy", Wording.Dates),
        };
    }

    internal static string LabelOf(ChatHit hit, Chat chat) => hit.Kind switch
    {
        StepKind.Prompt => Phrase.Of("You", "who wrote it"),
        StepKind.Reply => Providers.Label(chat.Home.Provider),
        StepKind.Thinking => Phrase.Of("Thinking", "a step"),
        StepKind.Command => Phrase.Of("Command", "a step"),
        StepKind.Result => Phrase.Of("Output", "a step"),
        StepKind.Change => hit.Name.Length > 0 ? Phrase.Of($"File change in {NameOf(hit.Name.Replace('/', '\\'))}") : Phrase.Of("File change", "a step"),
        StepKind.Picture => Phrase.Of("Picture", "a step"),
        _ => Phrase.Of("Note", "a step"),
    };
}
