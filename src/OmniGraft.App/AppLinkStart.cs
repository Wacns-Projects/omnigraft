using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>What OmniGraft does when Windows starts it with a link of an app: a short start of its own that passes the link on and ends. The link is only in the memory of this process,
/// never in a file, the log, a message or the running OmniGraft. It is for the app's usual account, unless it may be for an extra one that is open: then the person says which. A link of Claude Code opens a new terminal, which can be for every account.</summary>
internal static class AppLinkStart
{
    internal static string OptionOf(LinkApp app) => $"--{AppLinks.SchemeOf(app)}-link";

    /// Windows puts the link between quotes, and a quote in it would begin other options. So anything but these two words is refused, without a look at the rest.
    public static bool IsAsked(string[] args) => AppLinks.All.Any(app => args.Contains(OptionOf(app)));

    internal static string? LinkIn(string[] args) => args is [var option, var link] && AppLinks.AppOf(link) is { } app && option == OptionOf(app) && AppLinks.KindOf(link) != AppLinkKind.Invalid ? link : null;

    public static int Run(string[] args)
    {
        Languages.StartFrom(AccountStore.DefaultRoot);
        if (LinkIn(args) is not { } link || AppLinks.AppOf(link) is not { } app) return Tell(Phrase.Of("This link can’t be opened."));
        try
        {
            // Only the answer to Windows' own question.
            if (AppLinkType.Of(app).IsQuestion(link)) return 0;
            Launcher.LeaveFolder();
            return PassOn(app, link, () => LookAround(app), waiting => Ask(app, waiting), app == LinkApp.ClaudeCode ? OpenTerminal : Launcher.Open) ? 0 : 1;
        }
        // Other errors could quote what was started.
        catch (Exception e) { return Tell(e is GraftException ? HiddenNames.Said(e.Message, Failed(app)) : Failed(app)); }
    }

    private static string Failed(LinkApp app) => app == LinkApp.Claude ? Phrase.Of("The link couldn’t be passed on to Claude. Start again in the Claude window you came from.")
        : app == LinkApp.ClaudeCode ? Phrase.Of("Claude Code couldn’t open this link.")
        : Phrase.Of($"The link couldn’t be passed on to {AppLinks.NameOf(app)}. Open {AppLinks.NameOf(app)} and use the link again.");
    private static int Tell(string why) { QuestionBox.Tell(null, why); return 1; }

    private static IReadOnlyList<AppLinks.Waiting> LookAround(LinkApp app)
    {
        var all = new AccountStore(AccountStore.DefaultRoot).All();
        var provider = AppLinks.ProviderOf(app);
        return app == LinkApp.ClaudeCode ? AppLinks.WhoCanRun(all) : AppLinks.WhoCanWait(provider, all, Running.Snapshot(), Apps.FindDesktop(provider));
    }

    /// The usual account gets it just as before, from the program that Claude Code told Windows about. It chooses the terminal itself, and not each one learns of another account, so for the others we open one.
    internal static void OpenTerminal(Account account, string? link)
    {
        if (!account.IsDefault) { LiveBackend.OpenInTerminal(new(AccountStore.DefaultRoot), account, TerminalLink.Read(link!) ?? throw new GraftException(Phrase.Of("This link can’t be opened."))); return; }
        using var process = Process.Start(HandOver(ClaudeCodeFile(), link!));
        // It ends as soon as the terminal is there. What it says could quote the link.
        if (process is not null && process.WaitForExit(TimeSpan.FromSeconds(30)) && process.ExitCode != 0) throw new GraftException(Failed(LinkApp.ClaudeCode));
    }

    /// Claude Code takes no terminal that lies below the folder it was started in. Windows Terminal lies below that of the person, and in its place would come a PowerShell that nobody sees. Below its own folder is none.
    internal static ProcessStartInfo HandOver(string claude, string link)
    {
        var start = Launcher.StartInfo(Launcher.CliPlan(Account.Default(Provider.Claude), claude, ["--handle-uri", link]));
        (start.CreateNoWindow, start.WorkingDirectory) = (true, Path.GetDirectoryName(claude)!);
        return start;
    }

    /// Never a script: its line would be read once more, with what a website wrote.
    private static string ClaudeCodeFile()
    {
        using var command = Registry.ClassesRoot.OpenSubKey(AppLinks.SchemeOf(LinkApp.ClaudeCode) + @"\shell\open\command");
        return new[] { command?.GetValue("") is string said ? AppLinkType.ExeOf(said) : null, Apps.FindCli(Provider.Claude) }
            .FirstOrDefault(f => f is not null && f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(f)) ?? throw new GraftException(Phrase.Of("Claude Code wasn’t found on this PC, so the link couldn’t be opened."));
    }

    /// False when the person gave up or the window is gone. Nothing was passed on then.
    internal static bool PassOn(LinkApp app, string link, Func<IReadOnlyList<AppLinks.Waiting>> lookAround, Func<IReadOnlyList<AppLinks.Waiting>, Account?> ask, Action<Account, string?> open)
    {
        var usual = Account.Default(AppLinks.ProviderOf(app));
        IReadOnlyList<AppLinks.Waiting> waiting = [];
        // Without an answer, it goes where it went before there was OmniGraft.
        if (AppLinks.KindOf(link) == AppLinkKind.Unsure) try { waiting = lookAround(); } catch (Exception e) when (e is not OutOfMemoryException) { }
        if (waiting.Count == 0) { open(usual, link); return true; }
        if (ask(waiting) is not { } chosen) return false;
        // Another person can have opened the account meanwhile, and its new window asked for nothing.
        if (!chosen.IsDefault && !lookAround().Any(w => w.Id == waiting.First(b => b.Account == chosen).Id && w.Account.Name == chosen.Name)) throw new GraftException(app == LinkApp.ClaudeCode ? Phrase.Of("This account was removed meanwhile, so nothing was opened.") : app == LinkApp.Claude
            ? Phrase.Of("That Claude was closed meanwhile, so nothing was passed on. Open it and start again there.") : Phrase.Of($"That {AppLinks.NameOf(app)} was closed meanwhile, so nothing was passed on. Open it and use the link again."));
        open(chosen, link);
        return true;
    }

    /// Its look follows the settings. The accounts of its model are made up, as nothing else of the app is wanted here.
    private static Account? Ask(LinkApp app, IReadOnlyList<AppLinks.Waiting> waiting)
    {
        var program = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var model = new MainModel(new DemoBackend { Look = Settings.Load(AccountStore.DefaultRoot) });
        HiddenNames.Follow(model);
        model.TakeLook();
        TextSize.Zoom = model.Zoom / 100.0;
        Schemes.Dress(program, model, model.Theme switch { Theme.Light => ThemeMode.Light, Theme.Dark => ThemeMode.Dark, _ => ThemeMode.System });
        Account? chosen = null;
        program.Dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
        {
            try
            {
                var dialog = new AppLinkDialog(model, app, [.. waiting.Select(w => w.Account)]);
                if (dialog.ShowDialog() == true) chosen = dialog.Chosen;
            }
            finally { program.Shutdown(); }
        });
        program.Run();
        return chosen;
    }
}
