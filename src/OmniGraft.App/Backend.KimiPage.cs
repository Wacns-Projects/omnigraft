using OmniGraft.Core;

namespace OmniGraft.App;

/// The web page that Kimi Code brings itself.
internal partial interface IBackend
{
    bool KimiPageIsOn(Account account);
    /// Starts it when it isn't on, and shows it in the browser. Takes seconds.
    void OpenKimiPage(Account account);
    void StopKimiPage(Account account);
    /// Before OmniGraft ends. None starts any more after this.
    void StopKimiPages();
    /// On any thread, also when Kimi ended by itself.
    event Action? KimiPagesChanged;
}

internal sealed partial class LiveBackend
{
    private KimiPages? pages;
    private KimiPages Pages => LazyInitializer.EnsureInitialized(ref pages, () => new(store));

    public bool KimiPageIsOn(Account account) => Pages.IsOn(account);
    public void OpenKimiPage(Account account) => Pages.Open(account, News.OpenPage);
    public void StopKimiPage(Account account) => Pages.Stop(account);
    public void StopKimiPages() => Pages.StopAll();
    public event Action? KimiPagesChanged { add => Pages.Changed += value; remove => Pages.Changed -= value; }
}

internal partial class DemoBackend
{
    private readonly HashSet<string> kimiPages = [];
    public event Action? KimiPagesChanged;
    public bool KimiPageIsOn(Account account) { lock (gate) return kimiPages.Contains(Id(account)); }
    public void OpenKimiPage(Account account) { lock (gate) kimiPages.Add(Id(account)); KimiPagesChanged?.Invoke(); }
    public void StopKimiPage(Account account) { lock (gate) kimiPages.Remove(Id(account)); KimiPagesChanged?.Invoke(); }
    public void StopKimiPages() { lock (gate) kimiPages.Clear(); }
}
