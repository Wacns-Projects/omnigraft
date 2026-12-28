using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>The person's choice of pages in the menu.</summary>
internal sealed partial class MainModel
{
    public string PagesNote => Keys.Text(KeyAction.Palette) is { Length: > 0 } key ? Phrase.Of($"The menu has them in this order. You can also drag them there. {key} still opens a hidden page.")
        : Phrase.Of("The menu has them in this order. You can also drag them there, or use Alt+Up and Alt+Down.");

    /// Which key opens a page while it is hidden: its own, when the person chose one, or that of the palette. "" for none.
    public string OpensHidden(Place page)
    {
        var its = MenuPages.KeyOf(page);
        var own = Keys.IsChanged(its) ? Keys.Text(its) : "";
        return own.Length > 0 ? own : Keys.Text(KeyAction.Palette);
    }

    public void ShowPage(Place page, bool shown)
    {
        if (MenuPages.Stays(page) || shown != MenuPages.IsHidden(Settings, page)) return;
        Choose(() => { if (shown) Settings.HiddenPages.Remove(page.ToString()); else Settings.HiddenPages.Add(page.ToString()); });
        Keys.Again();
    }

    public void MovePage(Place page, Place beside, bool after)
    {
        Choose(() => MenuPages.Move(Settings, page, beside, after));
        // Their numbers are others now.
        Keys.Again();
    }

    /// Past the next one of these. False at the end.
    public bool MovePage(Place page, bool up, IReadOnlyList<Place> among)
    {
        if (OwnOrder<Place>.Next(page, up, among) is not { } beside) return false;
        MovePage(page, beside, after: !up);
        return true;
    }

    public void PutBackPages()
    {
        Choose(() => Settings.PageOrder = []);
        Keys.Again();
    }
}
