using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>What the page of projects shows. Unread is how many accounts have conversations that couldn't be read.</summary>
internal sealed record ProjectsFound(IReadOnlyList<(Project Project, string? Problem)> Projects, ProjectBook Book, IReadOnlyList<Editor> Editors, int Unread)
{
    public static ProjectsFound None { get; } = new([], new(), [], 0);
}

/// Project folders. What changes something hands back what is wrong, or null.
internal sealed partial class MainModel
{
    internal DateTimeOffset TimeNow => now();

    /// Without conversations in the window, their folders aren't looked at either.
    public async Task<ProjectsFound> ReadProjectsAsync()
    {
        var accounts = ShowConversations ? AllRows.Where(r => r.CanOpen).Select(r => r.Account).ToList() : [];
        var cancel = quitting.Token;
        var lists = await Task.WhenAll(accounts.Select(a => Task.Run<IReadOnlyList<Chat>?>(() =>
        {
            try { return !backend.HasChats(a) ? [] : TokenPlaces.IsGone(a) ? null : backend.LoadChats(a, cancel).Chats; }
            // One account never ends the others.
            catch (Exception e) when (e is not (OperationCanceledException or OutOfMemoryException)) { return null; }
        }, cancel)));
        return await Task.Run(() =>
        {
            var book = backend.ProjectBook();
            var its = ProjectList.Of(lists.OfType<IReadOnlyList<Chat>>().SelectMany(l => l), backend.Projects(), book);
            return new ProjectsFound([.. its.Select(p => (p, ProblemOf(p.Folder)))], book, backend.FindEditors(), lists.Count(l => l is null));
        });
    }
    private string? ProblemOf(string folder) => StartFolder.IsOnDrive(folder) ? backend.FolderProblem(folder) : ProjectList.Problem(folder);
    public Task<string?> ProjectProblemAsync(string folder) => Task.Run(() => ProblemOf(folder));

    public Task<string?> ChangeProjectAsync(string folder, Func<ProjectNote, ProjectNote> change) => TryAsync(() => backend.ChangeProjects(b => b.With(folder, change)), Phrase.Of("The list of projects couldn’t be saved."));
    public Task<string?> ChooseEditorAsync(string file) => TryAsync(() =>
    {
        if (backend.FindEditors().All(e => e.File != file) && Editors.Problem(file) is { } problem) throw new GraftException(problem);
        backend.ChangeProjects(b => b with { Editor = file });
    }, Phrase.Of("The editor couldn’t be saved."));
    public Task<string?> MoveProjectAsync(string from, string to) => TryAsync(() => backend.MoveProject(from, to), Phrase.Of("The list of projects couldn’t be saved."));
    public Task<string?> OpenInEditorAsync(Editor editor, string folder) => TryAsync(() => backend.OpenInEditor(editor.File, folder), Phrase.Of("The editor couldn’t be opened."));
    public Task<string?> ShowProjectAsync(string folder) => TryAsync(() => backend.ShowProject(folder), Phrase.Of("The folder couldn’t be opened."));
}
