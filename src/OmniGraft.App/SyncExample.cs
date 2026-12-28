using System.Windows;
using System.Windows.Threading;

namespace OmniGraft.App;

/// <summary>Pictures of the same settings on several PCs.</summary>
internal static class SyncExample
{
    private static SettingsPage? page;

    public static async Task<Window> At(MainModel model, string view)
    {
        if (view is "sync-setup" or "sync-start" or "sync-damaged")
        {
            var dialog = new SyncDialog(model.Sync);
            ((DemoBackend.DemoSync)model.SyncFiles).IsDamaged = view == "sync-damaged";
            if (view != "sync-start") { dialog.Take(DemoBackend.DemoSync.Folder); await dialog.Read; }
            // Below the end of the window with large text.
            if (view == "sync-damaged") dialog.ContentRendered += (_, _) => dialog.GoesWithout.BringIntoView();
            return dialog;
        }
        if (view != "sync")
        {
            model.Settings.AlertBelow = 5;
            await model.Sync.TurnOnAsync(DemoBackend.DemoSync.Folder, ["lists", "limits", "notices"]);
            if (view == "sync-off") model.Sync.TurnOff();
            if (view == "sync-back") return new SyncBackDialog(model.Sync.Back());
        }
        page = new SettingsPage(model);
        page.Choose(page.BackupAndReset);
        return new PageWindow(page);
    }

    public static async Task ShowAsync()
    {
        if (page is null) return;
        page.BackupPart.SyncPart.BringIntoView();
        await page.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
    }
}
