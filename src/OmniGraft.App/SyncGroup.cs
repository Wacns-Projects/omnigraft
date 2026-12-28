using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Some choices that go to other PCs together, or not at all.</summary>
/// <param name="IsUsual">Ticked at first. Not what mostly belongs to one PC.</param>
internal sealed record SyncGroup(string Key, bool IsUsual, IReadOnlyList<string> Properties)
{
    public string Name => Said.Name;
    public string About => Said.About;

    private (string Name, string About) Said => Key switch
    {
        "look" => (Phrase.Of("Colours, font and times"), Phrase.Of("Theme, colours, background, font, line spacing, and how times and numbers are shown")),
        "lists" => (Phrase.Of("Lists and menus"), Phrase.Of("How accounts are listed, the order of the apps, the pages in the menu, and what the icon by the clock and its menu show")),
        "limits" => (Phrase.Of("Limits"), Phrase.Of("How limits are drawn, which ones are listed with the names you gave them, when they turn amber or red, and your working days")),
        "notices" => (Phrase.Of("Notifications"), Phrase.Of("What you are told about limits, and the sound of it")),
        "quiet" => (Phrase.Of("Quiet hours and muted apps"), Phrase.Of("They hold back warnings about agents too, so you may be told less on this PC")),
        "pc" => (Phrase.Of("What often differs between PCs"), Phrase.Of("Zoom, the mini window, the window and its icon, keyboard shortcuts, apps left out of the list, and how often usage is read. They can show or read more on another PC, or tell you less there")),
        _ => throw new ArgumentOutOfRangeException(Key),
    };
}
