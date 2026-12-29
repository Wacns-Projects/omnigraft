using System.Diagnostics;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>Signs an account in through the sign-in command of Claude Code or Antigravity itself, without a terminal. The command makes the link, takes the browser's
/// answer and saves the login; OmniGraft sees neither the password nor the tokens. Tried with Claude Code 2.1.334 and agy 1.5.20 on 29 December 2026.</summary>
public static partial class Usage
{
    /// What the command is started with, here and in a terminal.
    public static string[] SignInArguments(Provider app) => app switch
    {
        Provider.Claude => ["auth", "login"], Provider.Antigravity => ["login"], _ => throw new ArgumentOutOfRangeException(nameof(app)),
    };

    /// Returns once the command has saved the login and ended.
    public static Task SignInByCommandAsync(Account account, Action<SignInStep> show, CancellationToken cancel) =>
        SignInByCommandAsync(account, () =>
        {
            var exe = Apps.Cli(account.Provider);
            Launcher.Prepare(account);
            return CommandStart(account, exe, SignInArguments(account.Provider));
        }, show, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(11), cancel);

    internal static async Task SignInByCommandAsync(Account account, Func<ProcessStartInfo> start, Action<SignInStep> show, TimeSpan patienceForLink, TimeSpan patience, CancellationToken cancel)
    {
        if (account.IsDefault) throw new GraftException(Phrase.Of($"The default account is the one you already use, and signing in again here could sign you out of it. Sign in from {Providers.Label(account.Provider)} itself, or add another account."));
        account.RefuseIfOnlyRead();
        var command = start();
        var name = Apps.ProgramName(account.Provider);
        // agy would start the browser with the account's own home folder, where the person's browser has nothing. So it may start none, and the page is opened from here.
        // Claude Code opens a link that brings the answer back by itself, and prints another one that ends with a code to type.
        var alone = account.Provider == Provider.Antigravity && !OneProgram.IsStarter(command.FileName);
        await WithCommandAsync(command, patience + TimeSpan.FromMinutes(1), name, async (process, stop) =>
        {
            var link = await Within(patienceForLink, Phrase.Of($"{name} gave no page to sign in on. Update it, then try again, or use a terminal."), stop, soon => LinkOf(process, soon))
                ?? throw new GraftException(Phrase.Of($"{name} stopped before the sign-in was finished. Try again, or use a terminal."));
            if (SignInPage(account.Provider, link) is not { } page) throw new GraftException(Phrase.Of($"{name} gave a link that OmniGraft doesn’t know, so it wasn’t opened. Update OmniGraft, or use a terminal."));
            show(new(page, null) { IsOpened = !alone });
            await Within(patience, LateSignIn, stop, async late =>
            {
                // What it says can hold the link or name the account.
                await process.StandardOutput.BaseStream.CopyToAsync(Stream.Null, CancellationToken.None).WaitAsync(late);
                await process.WaitForExitAsync(late);
                return true;
            });
            return process.ExitCode == 0 ? true : throw new GraftException(Phrase.Of($"{name} didn’t finish the sign-in. Try again, or use a terminal."));
        }, cancel, TimeSpan.FromSeconds(5), "sign in", untilItEnds: true, alone: alone);
    }

    private static async Task<string?> LinkOf(Process process, CancellationToken stop)
    {
        while (await process.StandardOutput.ReadLineAsync(CancellationToken.None).AsTask().WaitAsync(stop) is { } line)
            if (Link().Match(line) is { Success: true } found) return found.Value;
        return null;
    }

    /// Null unless it is a page of the maker's own, because the person is about to type a password there.
    internal static Uri? SignInPage(Provider app, string link) =>
        Uri.TryCreate(link, UriKind.Absolute, out var page) && page is { Scheme: "https", IsDefaultPort: true, UserInfo: "" }
        && (app == Provider.Antigravity ? ["accounts.google.com"] : new[] { "claude.ai", "claude.com", "platform.claude.com", "console.anthropic.com" }).Contains(page.IdnHost) ? page : null;

    [GeneratedRegex(@"https://\S+")] private static partial Regex Link();
}
