using OmniGraft.App;
using OmniGraft.Core;

namespace OmniGraft.AppTests;

internal sealed partial class FakeBackend
{
    public ProjectBook Book { get; set; } = new();
    public Exception? BookProblem { get; set; }
    public List<Editor> EditorsHere { get; } = [new("Code", @"X:\code.exe"), new("Rider", @"X:\rider.exe")];
    public List<string> ProjectsOpened { get; } = [];

    public ProjectBook ProjectBook() => BookProblem is { } e ? throw e : Book;
    public ProjectBook ChangeProjects(Func<ProjectBook, ProjectBook> change) => BookProblem is { } e ? throw e : Book = change(Book);
    public void MoveProject(string from, string to) => ChangeProjects(b => b.With(from, n => new(n.Folder)).With(to, _ => b.Of(from) with { Folder = to, Was = [from] }));
    public IReadOnlyList<Editor> FindEditors() => EditorsHere;
    public void OpenInEditor(string program, string folder) => ProjectsOpened.Add($"{program} {folder}");
    public void ShowProject(string folder) => ProjectsOpened.Add(folder);
}
