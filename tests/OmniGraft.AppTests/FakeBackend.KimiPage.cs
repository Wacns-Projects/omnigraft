using OmniGraft.Core;

namespace OmniGraft.AppTests;

internal sealed partial class FakeBackend
{
    public HashSet<string> KimiPages { get; } = [];
    public Exception? KimiPageProblem { get; set; }
    /// While one starts or stops, on another thread.
    public Action? AtKimiPage { get; set; }
    public int AllPagesStopped { get; private set; }
    public event Action? KimiPagesChanged;
    public bool KimiPageIsOn(Account account) => account.Provider == Provider.Kimi && KimiPages.Contains(account.Name);
    public void OpenKimiPage(Account account) { AtKimiPage?.Invoke(); if (KimiPageProblem is { } e) throw e; KimiPages.Add(account.Name); }
    public void StopKimiPage(Account account) { AtKimiPage?.Invoke(); if (KimiPageProblem is { } e) throw e; KimiPages.Remove(account.Name); }
    public void StopKimiPages() { AllPagesStopped++; KimiPages.Clear(); }
    public void KimiEnds(string name) { KimiPages.Remove(name); KimiPagesChanged?.Invoke(); }
}
