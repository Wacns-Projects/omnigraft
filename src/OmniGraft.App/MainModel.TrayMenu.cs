using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>The person's choice of what the menu of the icon by the clock has.</summary>
internal sealed partial class MainModel
{
    public void ShowTrayItem(TrayItem item, bool shown)
    {
        if (TrayMenu.Stays(item) || shown == TrayMenu.Has(Settings, item)) return;
        Choose(() => { if (shown) Settings.HiddenTrayItems.Remove(item.ToString()); else Settings.HiddenTrayItems.Add(item.ToString()); });
    }

    /// Past the next one. False at the end.
    public bool MoveTrayItem(TrayItem item, bool up)
    {
        if (OwnOrder<TrayItem>.Next(item, up, TrayMenu.Order(Settings)) is not { } beside) return false;
        Choose(() => Settings.TrayMenuOrder = OwnOrder<TrayItem>.Moved(Settings.TrayMenuOrder, item, beside, after: !up));
        return true;
    }

    public void PutBackTrayMenu() => Choose(() => Settings.TrayMenuOrder = []);

    /// Without a key for the palette, nothing else would bring the keyboard to the rings.
    public bool TrayHasRings => ShowsTrayIcon && GoToRings is not null && (TrayMenu.Has(Settings, TrayItem.Mini) || Keys.Text(KeyAction.Palette).Length == 0);

    public string MiniNote => ShowsTrayIcon && TrayMenu.Has(Settings, TrayItem.Mini) ? Phrase.Of("Also in the menu of the icon by the clock") : "";
}
