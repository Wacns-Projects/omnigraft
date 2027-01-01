namespace OmniGraft.App;

/// What stays as it was over an update that is installed while this window is left behind others.
internal partial class MainWindow
{
    /// Of pages that weren't opened again yet.
    private Dictionary<string, LeftPage> left = [];

    /// Null when somebody may see it or uses it, or when a restart would lose something in it.
    internal LeftWindow? LeftNow(Func<nint, LeftWindow?> look) => IsSeen(this) && look(WindowFamily.Handle(this)) is { } its && PagesNow() is { } all ? its with { Pages = all } : null;

    /// Whether an update may come while it is left behind others. Not while it stays above them.
    internal bool CanBeLeft => !Topmost && PagesNow() is not null;

    /// Also in a page that has a window of its own.
    private bool HasTyped => TypedText.IsIn(this) || outs.Values.Any(TypedText.IsIn);

    /// The one rule for all that a restart could lose here: null for text that isn't saved, a message that a new start wouldn't say again, another window of ours, and for a page that says so.
    private Dictionary<string, LeftPage>? PagesNow()
    {
        if (outs.Count > 0 || readers.Count > 0 || live is not null || crew is not null || TypedText.IsIn(this) || OnlyHere.In(this).Any()) return null;
        var all = new Dictionary<string, LeftPage>(left);
        foreach (var (place, page) in pages)
        {
            if ((page.Awaited ?? page.Noted()) is not { } noted) return null;
            all[place.ToString()] = noted;
        }
        return all;
    }

    /// Before it is shown. Each page gets its part once the accounts are there and it is opened.
    internal void ComeBackAs(LeftWindow its) => left = new(its.Pages);

    private void PutBackLeft()
    {
        foreach (var (place, page) in pages) PutBack(place, page);
    }

    private void PutBack(Place place, AppPage page) { if (model.ShowsList && left.Remove(place.ToString(), out var its)) page.PutBackWhenSeen(its); }
}
