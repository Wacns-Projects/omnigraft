using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>One account at the chosen folder.</summary>
internal sealed class ProjectPlace(AccountRow row, ProjectUse? use, bool isTied, DateTimeOffset now) : Observable
{
    public AccountRow Row => row;
    public string Name { get; } = row.FullName;
    public bool IsTied => isTied;
    public string State { get; } = string.Join("\n", new[]
    {
        use is null ? "" : Phrase.Count(use.Count, $"1 conversation, {ChatsModel.LowerTimeOf(use.Last, now)}", $"{Numbers.Count(use.Count):count} conversations, the last {ChatsModel.LowerTimeOf(use.Last, now)}"),
        isTied ? Phrase.Of("Tied: “omnigraft run” uses it here by itself") : "",
    }.Where(s => s.Length > 0));
    public string TieWord => isTied ? Phrase.Of("Untie") : Phrase.Of("Tie to this account");
    public string TieSpoken => $"{TieWord}{Phrase.Comma}{Name}";
    public string OpenSpoken => $"{Phrase.Of("Open terminal")}{Phrase.Comma}{Name}";
    /// Below its buttons.
    public string Answer { get; set => Set(ref field, value); } = "";
}

/// <summary>One project folder in the list.</summary>
internal sealed class ProjectRow : TalkRow
{
    private readonly bool isFirst, isLast;

    public ProjectRow(Project project, string? problem, IReadOnlyList<ProjectPlace> places, DateTimeOffset now, string heading, bool isLast)
    {
        (Project, Trouble, Places, Heading, isFirst, this.isLast) = (project, problem is null ? "" : HiddenNames.Said(problem, Phrase.Of("This folder can’t be opened.")), places, heading, heading.Length > 0, isLast);
        Path = HiddenNames.Folder(project.Folder);
        Name = project.Note.Name.Length > 0 ? HiddenNames.Own(project.Note.Name) : ChatsModel.NameOf(project.Folder);
        Count = project.Count == 0 ? "" : Phrase.Count(project.Count, $"1 conversation", $"{Numbers.Count(project.Count):count} conversations");
        Last = problem is not null ? Phrase.Of("Not found") : project.Last is { } last ? ChatsModel.TimeOf(last, now) : "";
        Spoken = string.Join(Phrase.Comma, new[] { Name, Path, Last, Count }.Where(s => s.Length > 0));
    }

    public Project Project { get; }
    /// Why it can't be opened, or "".
    public string Trouble { get; }
    public bool IsThere => Trouble.Length == 0;
    public IReadOnlyList<ProjectPlace> Places { get; }
    public string Name { get; }
    public string Path { get; }
    public string Count { get; }
    public string Last { get; }
    public string Under => string.Join(" · ", new[] { Last, Count }.Where(s => s.Length > 0));
    public string Spoken { get; }
    // For its square.
    public string Letter => AccountMark.First(Name);
    public string? Colour => Project.Note.Colour;
    public Provider? Provider => null;
    public string? Picture => null;
    public string HideWord => Project.Note.Hidden ? Phrase.Of("Show in the list again") : Phrase.Of("Hide from the list");
    public override string Heading { get; }
    public override bool IsFirst => isFirst;
    public override bool IsLast => isLast;
    public override string ToString() => Spoken;
}

/// <summary>All project folders in one list. Used from the UI thread only.</summary>
internal sealed class ProjectsModel(MainModel main) : Observable
{
    internal const string All = "", Missing = "missing", Hidden = "hidden", Another = "another";
    private ProjectsFound found = ProjectsFound.None;
    private int reading;
    private bool hasRead, relisting;

    public IReadOnlyList<ProjectRow> Rows { get; private set; } = [];
    public ProjectRow? Selected { get; set { if (field == value || value is null && relisting) return; (field, Answer) = (value, ""); Changed(""); } }
    public bool HasSelected => Selected is not null;
    public IReadOnlyList<KeyValuePair<string, string>> ShowChoices { get; } = [new(All, Phrase.Of("All folders")), new(Missing, Phrase.Of("Not found")), new(Hidden, Phrase.Of("Hidden"))];
    public string Show { get; set { if (value is null || field == value) return; field = value; Changed(); List(); } } = All;
    public string Search { get; set { if (field == value) return; field = value; Changed(); List(); } } = "";
    public bool IsFiltered => Show != All;

    /// Beside the buttons of the folder.
    public string Answer { get; private set; } = "";
    public string Problem { get; private set; } = "";
    public bool IsBusy { get; private set { field = value; Changed(""); } }
    public bool IsFree => !IsBusy;
    public string Status => !hasRead ? Phrase.Of("Looking…") : Rows.Count == 0 ? "" : Phrase.Count(Rows.Count, $"1 folder", $"{Numbers.Count(Rows.Count):count} folders");
    public string EmptyText => !hasRead || Rows.Count > 0 ? "" : Search.Length > 0 || Show != All || found.Projects.Count > 0
        ? Phrase.Of("Nothing fits. Change the search or the choices above.")
        : Phrase.Of("No project folders yet. A folder shows up here once an assistant has worked in it, or when you add it.");

    /// The one that was chosen, or the first that was found.
    public Editor? Editor => found.Book.Editor is { } file ? found.Editors.FirstOrDefault(e => e.File == file) ?? Editors.Named(file) : found.Editors.Count > 0 ? found.Editors[0] : null;
    public string EditorWord => Editor is { } its ? Phrase.Of($"Open in {its.Name}") : "";
    public bool HasEditor => Editor is not null;
    public bool CanOpen => IsFree && Selected?.IsThere == true;
    public bool CanEdit => CanOpen && HasEditor;
    public IReadOnlyList<KeyValuePair<string, string>> EditorChoices { get; private set; } = [];
    public string EditorFile { get => relisting ? null! : Editor?.File ?? ""; }

    /// Those that have nothing to do with the folder yet.
    public IReadOnlyList<AccountRow> Others => Selected is not { } row ? [] : [.. main.AllRows.Where(r => r.CanOpen && row.Places.All(p => p.Row != r))];
    public AccountRow? Other { get => Others.Contains(field) ? field : Others.FirstOrDefault(); set { if (value is null) return; field = value; Changed(); } }
    public bool HasOthers => Others.Count > 0;
    public IReadOnlyList<string> Groups => [.. found.Book.Projects.Select(p => p.Group).Where(g => g.Length > 0).Distinct(StringComparer.CurrentCultureIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase)];

    public async Task ReadAsync()
    {
        var its = ++reading;
        var now = found;
        var problem = "";
        try { now = await main.ReadProjectsAsync(); }
        catch (OperationCanceledException) { problem = Phrase.Of("OmniGraft is erasing its data or closing, so the projects weren’t read."); }
        catch (Exception e) when (e is not OutOfMemoryException) { problem = App.Problem.Describe(e, Phrase.Of("The projects couldn’t be read.")); }
        if (its != reading) return;
        if (problem.Length == 0 && now.Unread > 0) problem = Phrase.Count(now.Unread, $"The conversations of 1 account couldn’t be read, so folders can be missing here.", $"The conversations of {Numbers.Count(now.Unread):count} accounts couldn’t be read, so folders can be missing here.");
        (found, hasRead, Problem) = (now, true, problem);
        // The box would show nothing if its list changed under a choice.
        relisting = true;
        Changed(nameof(EditorFile));
        EditorChoices = [.. found.Editors.Concat(Editor is { } own && found.Editors.All(e => e.File != own.File) ? [own] : []).Select(e => new KeyValuePair<string, string>(e.File, e.Name)), new(Another, Phrase.Of("Another program…"))];
        Changed(nameof(EditorChoices));
        relisting = false;
        List();
    }

    /// Over an update of OmniGraft. What was changed since then stays.
    internal LeftPage Noted() => new() { Search = Search, Part = Show, Chosen = Selected?.Project.Folder ?? "" };
    internal void PutBack(LeftPage left, bool chooses)
    {
        if (Show == All && ShowChoices.Any(c => c.Key == left.Part)) Show = left.Part;
        if (Search.Length == 0) Search = left.Search;
        if (chooses && left.Chosen.Length > 0 && Rows.FirstOrDefault(r => ProjectList.IsSame(r.Project.Folder, left.Chosen)) is { } row) Selected = row;
    }

    public void NamesChanged() => List();

    private void List()
    {
        var chosen = Selected?.Project.Folder;
        var now = main.TimeNow;
        var words = Search.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var its = found.Projects.Where(p => Show switch { Hidden => p.Project.Note.Hidden, Missing => p.Problem is not null && !p.Project.Note.Hidden, _ => !p.Project.Note.Hidden })
            .Select(p => (p.Project, p.Problem, Row: Of(p.Project, p.Problem, "", false))).Where(p => words.All(w => Fits(p.Row, w))).ToList();
        var isSorted = its.Any(p => p.Project.Note is { Pinned: true } or { Group.Length: > 0 });
        var groups = its.GroupBy(p => p.Project.Note is { Pinned: true } ? (Order: 0, Name: Phrase.Of("Kept at the top")) : p.Project.Note.Group.Length > 0 ? (Order: 1, Name: HiddenNames.Own(p.Project.Note.Group)) : (Order: 2, Name: isSorted ? Phrase.Of("Other folders") : Phrase.Of("Folders")))
            .OrderBy(g => g.Key.Order).ThenBy(g => g.Key.Name, StringComparer.CurrentCultureIgnoreCase);
        var rows = new List<ProjectRow>();
        foreach (var group in groups)
        {
            var sorted = group.OrderByDescending(p => p.Project.Last ?? DateTimeOffset.MinValue).ThenBy(p => p.Row.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            rows.AddRange(sorted.Select((p, i) => Of(p.Project, p.Problem, i == 0 ? group.Key.Name : "", i == sorted.Count - 1)));
        }
        relisting = true;
        Rows = rows;
        Changed(nameof(Rows));
        relisting = false;
        // The answer is about the folder, which is still the same one.
        var answer = Answer;
        Selected = rows.FirstOrDefault(r => chosen is not null && ProjectList.IsSame(r.Project.Folder, chosen)) ?? rows.FirstOrDefault();
        if (Selected is { } row && chosen is not null && ProjectList.IsSame(row.Project.Folder, chosen)) Answer = answer;
        Changed("");

        ProjectRow Of(Project project, string? problem, string heading, bool isLast)
        {
            var places = project.Uses.Select(u => u.Account).Concat(project.Tied.Select(t => t.Account).OfType<Account>()).Select(RowOf).OfType<AccountRow>().Where(r => r.CanOpen).Distinct()
                .Select(r => new ProjectPlace(r, project.Uses.FirstOrDefault(u => RowOf(u.Account) == r), project.Tied.Any(t => t.Account is { } its && RowOf(its) == r), now)).ToList();
            return new(project, problem, places, now, heading, isLast);
        }
        AccountRow? RowOf(Account account) => main.AllRows.FirstOrDefault(r => r.Account.Provider == account.Provider && r.Account.Created == account.Created && r.Account.DataDir == account.DataDir && r.Account.HomeDir == account.HomeDir);
        static bool Fits(ProjectRow row, string word) => row.Name.Contains(word, StringComparison.CurrentCultureIgnoreCase) || row.Path.Contains(word, StringComparison.CurrentCultureIgnoreCase)
            || HiddenNames.Own(row.Project.Note.Group).Contains(word, StringComparison.CurrentCultureIgnoreCase) || row.Places.Any(p => p.Name.Contains(word, StringComparison.CurrentCultureIgnoreCase));
    }

    /// Does one thing at a time, and says below the buttons what is wrong or what came of it.
    private async Task DoAsync(Func<Task<string?>> work, string done, bool reads)
    {
        if (IsBusy) return;
        (IsBusy, Answer) = (true, "");
        var problem = await work();
        if (reads && problem is null) await ReadAsync();
        Answer = problem ?? done;
        IsBusy = false;
    }

    public Task OpenEditorAsync() => Selected is { } row && Editor is { } editor ? DoAsync(() => main.OpenInEditorAsync(editor, row.Project.Folder), Phrase.Of($"Opened in {editor.Name}."), reads: false) : Task.CompletedTask;
    public Task ShowAsync() => Selected is { } row ? DoAsync(() => main.ShowProjectAsync(row.Project.Folder), "", reads: false) : Task.CompletedTask;
    public Task ChooseEditorAsync(string file) => DoAsync(() => main.ChooseEditorAsync(file), Phrase.Of("Saved for all folders."), reads: true);

    public Task HideAsync() => Selected is not { } row ? Task.CompletedTask
        : DoAsync(() => main.ChangeProjectAsync(row.Project.Folder, n => n with { Hidden = !row.Project.Note.Hidden }), "", reads: true);

    /// The new place of a folder that isn't found.
    public async Task MoveAsync(string to)
    {
        if (Selected is not { } row || IsBusy) return;
        await DoAsync(() => main.MoveProjectAsync(row.Project.Folder, to), "", reads: true);
        if (Answer.Length > 0) return;
        Choose(to);
        Answer = Phrase.Of("The folder has its new place. Its conversations count for it.");
        Changed(nameof(Answer));
    }

    public async Task AddAsync(string folder)
    {
        // Hidden before, it is wanted again.
        await DoAsync(async () => await main.ProjectProblemAsync(folder) ?? await main.ChangeProjectAsync(ProjectList.Clean(folder), n => n with { Added = true, Hidden = false }), "", reads: true);
        if (Answer.Length > 0) return;
        (Search, Show) = ("", All);
        Choose(folder);
    }
    private void Choose(string folder) => Selected = Rows.FirstOrDefault(r => ProjectList.IsSame(r.Project.Folder, folder)) ?? Selected;

    public async Task<string?> SaveAsync(ProjectRow row, string name, string group, string? colour, bool pinned)
    {
        var problem = await main.ChangeProjectAsync(row.Project.Folder, n => n with { Name = ChatNote.Tidy(name, ProjectNote.LongestName), Group = ChatNote.Tidy(group, ProjectNote.LongestName), Colour = colour, Pinned = pinned });
        if (problem is null) await ReadAsync();
        return problem;
    }

    public async Task TerminalAsync(AccountRow account, ProjectPlace? place)
    {
        if (Selected is not { IsThere: true } row || IsBusy) return;
        IsBusy = true;
        var answer = await main.OpenTerminalAsync(account, row.Project.Folder) ?? Phrase.Of("Opened a terminal.");
        if (place is null) Answer = answer; else place.Answer = answer;
        IsBusy = false;
    }

    public async Task TieAsync(ProjectPlace place)
    {
        if (Selected is not { } row || IsBusy) return;
        IsBusy = true;
        // It can be tied by another way into the same folder.
        var tied = row.Project.Tied.FirstOrDefault(t => t.App == place.Row.Provider && t.Account?.Created == place.Row.Account.Created);
        var (problem, from) = place.IsTied ? (await main.UntieProjectAsync(place.Row, tied?.Folder ?? row.Project.Folder), []) : await main.TieProjectAsync(place.Row, row.Project.Folder);
        if (problem is null) await ReadAsync();
        IsBusy = false;
        if (Selected?.Places.FirstOrDefault(p => p.Row == place.Row) is { } now) now.Answer = problem ?? (from.Count > 0 ? Phrase.Of($"It was tied to {string.Join(Phrase.Comma, from.Select(HiddenNames.Own))} before.") : "");
        else Answer = problem ?? "";
        Changed(nameof(Answer));
    }
}
