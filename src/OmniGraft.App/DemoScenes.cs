using System.Diagnostics;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A made-up situation that the demo can show.</summary>
internal sealed record DemoScene(string Key, Func<string> Named, Func<string> Noted, Func<DemoBackend> Make)
{
    /// Asked for each time, as the list of them is made before the language is known.
    public string Name => Named();
    public string Note => Noted();
    /// What has to happen once the accounts are there.
    public Action<MainModel>? Then { get; init; }
    /// A list shows this, and a screen reader reads it.
    public override string ToString() => Name;
}

/// <summary>The situations of the demo, in the order they are offered. A new one only needs a line here.</summary>
internal static class DemoScenes
{
    public static IReadOnlyList<DemoScene> All { get; } =
    [
        new("everyday", () => Phrase.Of("Everyday use"), () => Phrase.Of("Shows twelve accounts in different states."), () => new() { HasNewer = true }),
        new("first", () => Phrase.Of("The first start"), () => Phrase.Of("Shows the setup guide. ChatGPT still needs a sign-in. Open it, and the demo signs in after a moment."),
            () => new DemoBackend(antigravity: false) { IsFirst = true, OffersImport = false }),
        new("no-apps", () => Phrase.Of("No app on this PC"), () => Phrase.Of("Shows what you see before any of the apps is installed."), () => new DemoBackend { IsFirst = true, HasNoApps = true, OffersImport = false }),
        new("many", () => Phrase.Of("Many accounts"), () => Phrase.Of("Shows a long list with many tags."), () => new() { HasMany = true }),
        new("used-up", () => Phrase.Of("A limit is used up"), () => Phrase.Of("Shows an account with nothing left of its 5-hour limit."), () => new() { HasUsedUp = true }),
        new("unpaid", () => Phrase.Of("A payment is overdue"), () => Phrase.Of("Shows a Claude account whose subscription wasn’t paid."), () => new() { IsUnpaid = true }),
        new("blocked", () => Phrase.Of("An account is blocked"), () => Phrase.Of("Shows a Claude account that the service has blocked."), () => new() { IsBlocked = true }),
        new("update", () => Phrase.Of("An update of OmniGraft"), () => Phrase.Of("Shows a new version. Restarting to install it only closes the demo."), () => new() { NewVersion = "9.0.0", Downloads = true }),
        new("claude-closed", () => Phrase.Of("Claude closed your accounts"), () => Phrase.Of("Shows how to open them again after an update of Claude."), () => new DemoBackend { IsUpdated = true }.CloseExtras())
        {
            Then = model => model.ClaudeUpdates.Show(DemoBackend.Newest, [], model.Rows.Where(r => r is { Account.Provider: Provider.Claude, IsExtra: true }).Select(r => r.Account).ToList(), null),
        },
        new("fault", () => Phrase.Of("A service has a fault"), () => Phrase.Of("Shows problems that the makers of the apps report themselves."), () => new() { HasNewer = true, HasFaults = true }),
        new("list-lost", () => Phrase.Of("The account list can’t be read"), () => Phrase.Of("Shows an error in place of the accounts."), () => new() { ListFails = true }),
        new("settings-lost", () => Phrase.Of("The settings can’t be read"), () => Phrase.Of("Shows OmniGraft with the original settings and hidden names."), () => new() { IsUnread = true }),
    ];

    public static DemoScene? Of(string key) => All.FirstOrDefault(s => s.Key == key);
    public static string Names => Phrase.Of($"{string.Join(Phrase.Comma, All.SkipLast(1).Select(s => s.Key))} or {All[^1].Key}");

    public static DemoBackend Backend(DemoScene scene)
    {
        var backend = scene.Make();
        backend.Scene = scene;
        return backend;
    }

    /// It looks like the window it was opened from.
    public static IReadOnlyList<string> Options(DemoScene scene, Theme theme, double scale) =>
    [
        "--demo", "--scene", scene.Key, .. theme == Theme.System ? Array.Empty<string>() : ["--theme", theme == Theme.Dark ? "dark" : "light"],
        "--text-scale", $"{(int)Math.Round(Math.Clamp(scale, 1, 2.25) * 100)}",
        .. Phrase.Book is { } book ? ["--language", book.Code] : Array.Empty<string>(),
    ];
}

internal partial interface IBackend
{
    /// The situation shown, in the demo that a person opened.
    DemoScene? Scene => null;
    /// Starts this program once more, with these options. An earlier demo ends first.
    void OpenDemo(IReadOnlyList<string> options);
    void CloseDemo();
}

internal sealed partial class LiveBackend
{
    private readonly Lock demoGate = new();
    private DemoProcess? demo;

    public void OpenDemo(IReadOnlyList<string> options)
    {
        lock (demoGate)
        {
            EndDemo();
            var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
            foreach (var option in options) start.ArgumentList.Add(option);
            demo = DemoProcess.Start(start);
            if (demo is not null) Program.AllowSetForegroundWindow(demo.Process.Id);
        }
    }

    public void CloseDemo() { lock (demoGate) EndDemo(); }

    /// Only the one started here.
    private void EndDemo()
    {
        using var its = demo;
        demo = null;
        its?.End(TimeSpan.FromSeconds(2));
    }
}

internal partial class DemoBackend
{
    private volatile bool hasSignedIn;

    public DemoScene? Scene { get; set; }
    public void OpenDemo(IReadOnlyList<string> options) { }
    public void CloseDemo() { }

    /// Only the apps' own accounts, as on a PC where OmniGraft is new.
    public bool IsFirst { get; init { field = value; if (value) { accounts.RemoveAll(a => !a.IsDefault); settings.ShowsGuide = true; } } }
    public bool HasNoApps { get; init; }
    public bool ListFails { get; init; }
    public bool OffersImport { init { if (!value) imports.Clear(); } }
    /// The download comes to its end, and not only as far as a picture needs.
    public bool Downloads { get; init; }

    public DemoBackend WithGuide()
    {
        accounts.RemoveAll(a => !a.IsDefault && a.Name != "work");
        settings.ShowsGuide = true;
        return this;
    }

    public DemoBackend CloseExtras()
    {
        foreach (var account in accounts.Where(a => a is { Provider: Provider.Claude, IsDefault: false })) open.Remove(Id(account));
        return this;
    }

    private void SignInSoon(Account account)
    {
        if (IsFirst && account is { Provider: Provider.ChatGpt, IsDefault: true }) _ = Task.Delay(TimeSpan.FromSeconds(3)).ContinueWith(_ => hasSignedIn = true, TaskScheduler.Default);
    }

    public async Task DownloadUpdate(Action<int> progress, CancellationToken cancel)
    {
        progress(42);
        if (!Downloads) await Task.Delay(Timeout.Infinite, cancel);
        for (var done = 45; done <= 100; done += 5) { await Task.Delay(200, cancel); progress(done); }
    }
    public void InstallUpdateAfterExit(bool withWindow, bool byItself = false, bool minimized = false, bool behind = false) { }
}
