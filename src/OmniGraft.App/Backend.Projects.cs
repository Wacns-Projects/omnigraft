using System.Diagnostics;
using OmniGraft.Core;

namespace OmniGraft.App;

/// The list of project folders, and the programs that open one.
internal partial interface IBackend
{
    ProjectBook ProjectBook();
    ProjectBook ChangeProjects(Func<ProjectBook, ProjectBook> change);
    /// With the accounts it is tied to.
    void MoveProject(string from, string to);
    IReadOnlyList<Editor> FindEditors();
    void OpenInEditor(string program, string folder);
    void ShowProject(string folder);
}

internal sealed partial class LiveBackend
{
    private ProjectNotes ProjectNotes { get; } = new(AccountStore.DefaultRoot);
    public ProjectBook ProjectBook() => ProjectNotes.Load();
    public ProjectBook ChangeProjects(Func<ProjectBook, ProjectBook> change) => ProjectNotes.Change(change);
    public void MoveProject(string from, string to) => ProjectNotes.Move(Tied, from, to);
    public IReadOnlyList<Editor> FindEditors() => Editors.Find();
    public void OpenInEditor(string program, string folder) { using var process = Process.Start(Editors.Plan(program, folder)); }
    public void ShowProject(string folder) { if (ProjectList.Problem(folder) is { } problem) throw new GraftException(problem); ShowLeftFolder(folder); }
}

internal partial class DemoBackend
{
    private ProjectBook book = new()
    {
        Projects =
        [
            new(@"C:\Users\you\Projects\web-shop") { Name = "Shop", Group = "Clients", Colour = AccountMarks.Teal, Pinned = true }, new(@"C:\Projects\website") { Group = "Clients", Colour = AccountMarks.Violet },
            new(@"D:\Old\notes") { Added = true },
        ],
    };
    public ProjectBook ProjectBook() { lock (gate) return book; }
    public ProjectBook ChangeProjects(Func<ProjectBook, ProjectBook> change) { lock (gate) return book = change(book); }
    public void MoveProject(string from, string to) => ChangeProjects(b => b.With(from, n => new(n.Folder)).With(to, _ => b.Of(from) with { Folder = to, Was = [from] }));
    public IReadOnlyList<Editor> FindEditors() => [new("Visual Studio Code", @"C:\Programs\Code.exe"), new("Rider", @"C:\Programs\rider64.exe")];
    public void OpenInEditor(string program, string folder) => throw new GraftException(Phrase.Of("The demo has no folders to show."));
    public void ShowProject(string folder) => throw new GraftException(Phrase.Of("The demo has no folders to show."));
}
