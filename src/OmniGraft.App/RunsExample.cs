using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Pictures of how OmniGraft runs and connects.</summary>
internal static class RunsExample
{
    private static SettingsPage? page;

    public static Window At(MainModel model, string view)
    {
        if (view == "window-no-icon") model.ShowsTrayIcon = false;
        if (view == "internet-offline") model.StaysOffline = true;
        if (view is "internet-tested" or "internet-failed" or "internet-ways")
        {
            Save(model, view == "internet-ways" ? "github.com" : "intranet.example.com, *.example.net");
            model.ProxyUse = ProxyUse.Own;
        }
        if (view is "name-no-icon" or "words-no-icon") model.ShowsTrayIcon = false;
        if (view == "help-offline") model.StaysOffline = true;
        if (view == "dictation-offer") model.Dictation.On = true;
        if (view == "words-no-icon") model.Dictation.Example("Send me the notes.");
        if (view == "internet-wrong")
        {
            Save(model);
            (model.Settings.ProxyPassword, model.ProxyUse) = ("-", ProxyUse.Own);
        }
        return Shown(model, p => view switch { "words-no-icon" => p.Dictating, "name-no-icon" => p.Agents, "help-offline" => p.Help, "dictation-offer" => p.Dictating, _ => p.WindowsAndUpdates });
    }

    private static void Save(MainModel model, string except = "intranet.example.com, *.example.net") => model.SaveProxy(OwnProxy.Read("proxy.example.com:8080").Its!, except, "sam", "made up");

    private static Window Shown(MainModel model, Func<SettingsPage, SettingCategory> category)
    {
        page = new SettingsPage(model);
        page.Choose(category(page));
        return new PageWindow(page);
    }

    public static Window Proxy(MainModel model, string view)
    {
        if (view is "proxy-saved" or "proxy-lost") Save(model);
        if (view == "proxy-lost") model.Settings.ProxyPassword = "-";
        var dialog = new ProxyDialog(null, model);
        if (view is not ("proxy-wrong" or "proxy-lost")) return dialog;
        if (view == "proxy-wrong") dialog.AddressBox.Text = "proxy.example.com";
        dialog.ContentRendered += (_, _) => dialog.Accept.RaiseEvent(new(ButtonBase.ClickEvent));
        return dialog;
    }

    public static Window Offer(MainModel model) => Shown(model, p => p.Notifications);

    public static async Task ShowAsync(MainModel model, string? view)
    {
        if (page is null) return;
        // The page forgets an answer when it is opened.
        if (view == "start-offered") model.StartForLimits.Accept();
        if (view is "internet-tested" or "internet-failed" or "internet-ways" or "internet-wrong") await model.TestConnectionAsync();
        if (view?.StartsWith("internet") == true) page.InternetPart.BringIntoView(new(0, 0, 1, 2000));
        await page.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
    }
}
