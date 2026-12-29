using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>What the person needs to finish a sign-in: a page to open and, when there is one, the code to type there. Both are
/// secret until they are used. A plain class, because a record would print them wherever it is turned into text.</summary>
public sealed class SignInStep(Uri page, string? code)
{
    public string Link => page.AbsoluteUri;
    /// The page without anything secret that may follow in its address.
    public string Address => page.Host + page.AbsolutePath.TrimEnd('/');
    public string? Code => code;
    /// The command has opened the page itself, and only the page it opened brings the answer back.
    public bool IsOpened { get; init; }
}

/// <summary>Signs a ChatGPT account in through Codex's app server, with the methods OpenAI documents for apps that use it
/// (learn.chatgpt.com/docs/app-server). Codex makes the link and writes the login; OmniGraft sees neither the password nor the tokens.</summary>
public static partial class Usage
{
    private static string NoCode => Phrase.Of("ChatGPT gave no code. Codes may have to be allowed in ChatGPT’s security settings, or by your workspace’s admin. You can sign in with the browser instead.");
    private static string LateSignIn => Phrase.Of("The sign-in wasn’t finished in time. Try again.");
    private static string UnknownPage => Phrase.Of("Codex gave a link that OmniGraft doesn’t know, so it wasn’t opened. Update OmniGraft, or sign in inside the ChatGPT window.");

    private static string Unfinished(bool withCode) =>
        Phrase.Of(withCode ? "ChatGPT didn’t finish the sign-in. Try again, or sign in with the browser." : "ChatGPT didn’t finish the sign-in. Try again, or use a code.");

    /// Returns once Codex has saved the new login and ended. Until then the old one stays. Also when it is cancelled, Codex has ended by the time this
    /// throws, but it may have finished at that very moment, so the caller looks at the account again. Blocks for a moment, so not for a window's thread.
    public static Task SignInToCodexAsync(Account account, bool withCode, Action<SignInStep> show, CancellationToken cancel) =>
        SignInToCodexAsync(account, () =>
        {
            var exe = Apps.FindCodexForLimits() ?? throw Apps.Missing(Provider.ChatGpt);
            Launcher.Prepare(account);
            return CodexStart(account, exe);
            // Codex itself waits 10 minutes for the browser and 15 for a code, and a little more lets it say so.
        }, () => Running.Find(account) is not null, withCode, show, TimeSpan.FromMinutes(withCode ? 16 : 11), cancel);

    internal static async Task SignInToCodexAsync(Account account, Func<ProcessStartInfo> start, Func<bool> isOpen, bool withCode, Action<SignInStep> show,
        TimeSpan patience, CancellationToken cancel, TimeSpan? lockWait = null)
    {
        if (account.Provider != Provider.ChatGpt) throw new GraftException(Phrase.Of("Only ChatGPT accounts can be signed in this way."));
        if (account.IsDefault) throw new GraftException(Phrase.Of("The default account is the one you already use, and signing in again here could sign you out of it. Sign in from ChatGPT itself, or add another account."));
        account.RefuseIfOnlyRead();
        var command = start();
        // The usage check that came before may still be ending.
        using var alone = LoginUse.Alone(account, lockWait ?? TimeSpan.FromSeconds(10));
        // It would go on with the login it has in memory, and write that over the new one.
        if (isOpen()) throw new GraftException(Phrase.Of($"Close “{account.Name}” first, then sign in."));
        if (HasServer(account)) throw new GraftException(Phrase.Of($"Codex still runs in the background for “{account.Name}”, also after its terminals were closed, and could write the old sign-in over the new one.") + " "
            + Phrase.Of($"When its work is done, run “omnigraft run codex {account.Name} app-server daemon stop” or restart the PC, then sign in."));
        cancel.ThrowIfCancellationRequested();
        try
        {
            // No user, because that would share the login which is held alone here.
            await WithCommandAsync(command, patience + TimeSpan.FromMinutes(2), "Codex", async (process, stop) =>
            {
                var id = await Within(TimeSpan.FromSeconds(60), Phrase.Of("Codex took too long to answer. Try again in a moment."), stop, soon => BeginAsync(process, withCode, show, soon));
                await Within(patience, LateSignIn, stop, late => WaitForEndAsync(process, id, withCode, late));
                await LetEndAsync(process);
                return true;
            }, cancel, TimeSpan.FromSeconds(5), "sign in", untilItEnds: true);
        }
        // The file is a new one.
        finally { CodexSandbox.LockLogin(account.HomeDir!); }
    }

    /// Whether the server that Codex starts by itself, and that outlives its terminals, runs for this account.
    private static bool HasServer(Account account) => AgentWatch.ServerFilesOf(account).Any(its =>
    {
        try
        {
            using var process = Process.GetProcessById(its.Id);
            // The number is written down once the server has begun. A Codex that began later only has the same number.
            return process.ProcessName.Equals("codex", StringComparison.OrdinalIgnoreCase)
                && process.StartTime.ToUniversalTime() <= File.GetLastWriteTimeUtc(its.File) + TimeSpan.FromMinutes(1);
        }
        // It has ended.
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return false; }
        // It runs as administrator.
        catch (Win32Exception) { return true; }
    });

    /// Hands back the ID of the sign-in.
    private static async Task<string> BeginAsync(Process process, bool withCode, Action<SignInStep> show, CancellationToken stop)
    {
        var ask = await GreetAsync(process, withCode ? NoCode : Unfinished(withCode), Phrase.Of("The Codex command stopped early. Update it, then try again."), stop);
        var answer = (JsonElement?)await ask("account/login/start", new { type = withCode ? "chatgptDeviceCode" : "chatgpt" });
        var (id, link, code) = (answer.Field("loginId").Text(), answer.Field(withCode ? "verificationUrl" : "authUrl").Text(), withCode ? answer.Field("userCode").Text() : null);
        if (id is null || link is null || withCode && !IsCode(code)) throw new GraftException(withCode ? NoCode : Unfinished(withCode));
        show(new(PageOf(link) ?? throw new GraftException(UnknownPage), code));
        return id;
    }

    private static async Task<bool> WaitForEndAsync(Process process, string id, bool withCode, CancellationToken stop)
    {
        // A read already waiting on a pipe can't always be cancelled, so the wait is.
        while (await process.StandardOutput.ReadLineAsync(CancellationToken.None).AsTask().WaitAsync(stop) is { } line)
        {
            if (JsonFields.Parse(line) is not { } message || message.Field("method").Text() != "account/login/completed") continue;
            var end = message.Field("params");
            if (end.Field("loginId").Text() != id) continue;
            // Its own words can hold the link or name the account.
            return end.Field("success") is { ValueKind: JsonValueKind.True } ? true : throw new GraftException(Unfinished(withCode));
        }
        throw new GraftException(Phrase.Of("Codex stopped before the sign-in was finished. Try again."));
    }

    /// So that nothing else uses the login while Codex may still write it.
    private static async Task LetEndAsync(Process process)
    {
        try
        {
            process.StandardInput.Close();
            await process.StandardOutput.BaseStream.CopyToAsync(Stream.Null, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(15));
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            return;
        }
        catch (Exception e) when (e is TimeoutException or IOException) { }
        try
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or AggregateException or TimeoutException) { }
    }

    private static async Task<T> Within<T>(TimeSpan time, string late, CancellationToken stop, Func<CancellationToken, Task<T>> action)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(time);
        try { return await action(limit.Token); }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested) { throw new GraftException(late); }
    }

    private static bool IsCode(string? code) => code is { Length: > 0 and <= 40 } && code.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    /// Null unless it is a page of OpenAI's own, because the person is about to type a password there.
    internal static Uri? PageOf(string link) =>
        Uri.TryCreate(link, UriKind.Absolute, out var page) && page is { Scheme: "https", IsDefaultPort: true, UserInfo: "" }
        && new[] { "chatgpt.com", "openai.com" }.Any(d => page.IdnHost == d || page.IdnHost.EndsWith("." + d, StringComparison.Ordinal)) ? page : null;
}
