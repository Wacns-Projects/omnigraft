using System.Windows;
using System.Windows.Threading;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>What OmniGraft does when Windows starts it with a claude link: a short start of its own that passes the link on and ends. The link is only in the memory of this process,
/// never in a file, the log, a message or the running OmniGraft. It is for the usual Claude, unless it may answer an extra account that is open: then the person says which.</summary>
internal static class ClaudeLinkStart
{
    internal const string Option = "--claude-link";

    /// Windows puts the link between quotes, and a quote in it would begin other options. So anything but these two words is refused, without a look at the rest.
    public static bool IsAsked(string[] args) => args.Contains(Option);

    internal static string? LinkIn(string[] args) => args is [Option, var link] && ClaudeLinks.KindOf(link) != ClaudeLinkKind.Invalid ? link : null;

    public static int Run(string[] args)
    {
        Languages.StartFrom(AccountStore.DefaultRoot);
        try
        {
            if (LinkIn(args) is not { } link) throw new GraftException(Phrase.Of("This link can’t be opened."));
            // Only the answer to Windows' own question.
            if (ClaudeLinkType.IsQuestion(link)) return 0;
            Launcher.LeaveFolder();
            return PassOn(link, LookAround, Ask, Launcher.Open) ? 0 : 1;
        }
        // Other errors could quote what was started.
        catch (Exception e) { return Tell(e is GraftException ? HiddenNames.Said(e.Message, Failed) : Failed); }
    }

    private static string Failed => Phrase.Of("The link couldn’t be passed on to Claude. Start again in the Claude window you came from.");
    private static int Tell(string why) { QuestionBox.Tell(null, why); return 1; }

    private static IReadOnlyList<ClaudeLinks.Waiting> LookAround() => ClaudeLinks.WhoCanWait(new AccountStore(AccountStore.DefaultRoot).All(), Running.Snapshot(), Apps.FindDesktop(Provider.Claude));

    /// False when the person gave up or the window is gone. Nothing was passed on then.
    internal static bool PassOn(string link, Func<IReadOnlyList<ClaudeLinks.Waiting>> lookAround, Func<IReadOnlyList<ClaudeLinks.Waiting>, Account?> ask, Action<Account, string?> open)
    {
        var usual = Account.Default(Provider.Claude);
        IReadOnlyList<ClaudeLinks.Waiting> waiting = [];
        // Without an answer, it goes where it went before there was OmniGraft.
        if (ClaudeLinks.KindOf(link) == ClaudeLinkKind.FromWindow) try { waiting = lookAround(); } catch (Exception e) when (e is not OutOfMemoryException) { }
        if (waiting.Count == 0) { open(usual, link); return true; }
        if (ask(waiting) is not { } chosen) return false;
        // Another person can have opened the account meanwhile, and its new window asked for nothing.
        if (!chosen.IsDefault && !lookAround().Any(w => w.Id == waiting.First(b => b.Account == chosen).Id)) throw new GraftException(Phrase.Of("That Claude was closed meanwhile, so nothing was passed on. Open it and start again there."));
        open(chosen, link);
        return true;
    }

    /// Its look follows the settings. The accounts of its model are made up, as nothing else of the app is wanted here.
    private static Account? Ask(IReadOnlyList<ClaudeLinks.Waiting> waiting)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var model = new MainModel(new DemoBackend { Look = Settings.Load(AccountStore.DefaultRoot) });
        HiddenNames.Follow(model);
        model.TakeLook();
        TextSize.Zoom = model.Zoom / 100.0;
        Schemes.Dress(app, model, model.Theme switch { Theme.Light => ThemeMode.Light, Theme.Dark => ThemeMode.Dark, _ => ThemeMode.System });
        Account? chosen = null;
        app.Dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
        {
            try
            {
                var dialog = new ClaudeLinkDialog(model, [.. waiting.Select(w => w.Account)]);
                if (dialog.ShowDialog() == true) chosen = dialog.Chosen;
            }
            finally { app.Shutdown(); }
        });
        app.Run();
        return chosen;
    }
}
