using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>How a sign-in ended. Neither done nor a text means that it was cancelled.</summary>
internal sealed record SignInEnd(bool Done, Func<string> Text, bool IsAnother = false);

internal sealed partial class MainModel
{
    /// Codex uses one place on this PC for the answer of the browser, so a second sign-in could cancel the first.
    private readonly SemaphoreSlim signInTurn = new(1);

    /// Whether an extra ChatGPT account can be signed in from here.
    public bool CanSignIn { get; private set; }

    public async Task<SignInEnd> SignInAsync(AccountRow row, bool withCode, IProgress<SignInStep> show, CancellationToken cancel)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel, quitting.Token);
        var (account, problem, hasTurn) = (row.Account, (Func<string>?)null, false);
        SignIn? before = null, after = null;
        try
        {
            await signInTurn.WaitAsync(stop.Token);
            hasTurn = row.SigningIn = true;
            RefuseWhileErasing(account);
            // A check of its limits uses the same login.
            while (row.Reading) await Task.Delay(50, stop.Token);
            before = await Task.Run(() => backend.ReadSignIn(account));
            await Task.Run(() => backend.SignInAsync(account, withCode, show, stop.Token));
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { problem = () => ""; }
        catch (Exception e) { problem = () => Problem.Describe(e, Phrase.Of("The sign-in didn’t work.")); }
        finally
        {
            if (before is not null) after = await Task.Run(() => backend.ReadSignIn(account));
            if (hasTurn)
            {
                row.SigningIn = false;
                signInTurn.Release();
            }
        }
        // Without both, nothing is said about who it is.
        var isAnother = before?.Allowance is { } old && after?.Allowance is { } now && old != now;
        // It may have been finished at the moment it was cancelled or failed.
        if (problem is not null && !isAnother && !(before is { SignedIn: false } && after is { SignedIn: true }))
        {
            if (after != before) _ = ReadUsageAsync(row);
            return new(false, problem);
        }
        if (after is { SignedIn: false }) return new(false, () => account.Provider != Provider.ChatGpt ? Phrase.Of("The command finished the sign-in, but there is none in this account’s folder. Try again in a terminal.") : Phrase.Of("Codex finished the sign-in, but there is none in this account’s folder. Open the account and sign in inside the ChatGPT window."));
        // Signed in here by the person, so nobody has to be told of it.
        KeepPeople(account, after);
        _ = RefreshOneAsync(row);
        return new(true, () => isAnother ? Phrase.Of("Signed in, but as another account than before. Its earlier figures are no longer shown.")
            : after?.Email is { Length: > 0 } email && !HidesEmails ? Phrase.Of($"Signed in as {email}.") : Phrase.Of("Signed in."), isAnother);
    }

    /// Returns what is wrong, or null.
    public async Task<string?> OpenPageAsync(SignInStep step)
    {
        try { await Task.Run(() => backend.OpenPage(step)); }
        // Windows' own words hold the link.
        catch (Exception) { return $"{Phrase.Of("The browser couldn’t be opened.")} {Phrase.Of(step.Code is null ? "Copy the link instead." : "Open a browser yourself and type the address above.")}"; }
        return null;
    }

    /// The site for which the usual Kimi is set up here, else the first.
    public string KimiRegion => backend.KimiRegion ?? KimiGrok.Sites[0].Region;

    public async Task<string?> SignInToCommandAsync(AccountRow row, string? region = null)
    {
        try { await Task.Run(() => backend.SignInToCommand(row.Account, region)); }
        catch (Exception e) { return Problem.Describe(e, Phrase.Of("The terminal couldn’t be opened.")); }
        return null;
    }
}

/// <summary>Signs one account in. ChatGPT with its page in the browser or a short code, Claude Code and Antigravity with the browser or in a terminal, and the others in a terminal. The link and
/// the code are only ever here and on screen.</summary>
internal sealed class BrowserSignIn(MainModel model, AccountRow row, Action<string>? copy = null) : Observable
{
    private readonly Action<string> copy = copy ?? (text => System.Windows.Clipboard.SetDataObject(ExportAccountsDialog.Secret(text), copy: true));
    private readonly bool wasSignedIn = row.SignIn?.SignedIn == true;
    private CancellationTokenSource? attempt;
    private Task running = Task.CompletedTask;
    private SignInStep? step;
    /// What to do once the link or the code is there: what was pressed last.
    private Func<SignInStep, Task>? then;
    private bool withCode, isStarting, isDone, isAnother;
    private Func<string> status = () => "";

    /// In a terminal, nothing is waited for.
    public bool InTerminal { get; private set; } = !AppParts.SignsInHere(row.Account.Provider);
    /// Its own command does it, in the browser or, if that fails, in a terminal.
    private bool ByCommand => App is Provider.Claude or Provider.Antigravity;
    private string Command => Apps.ProgramName(App);
    private Provider App => row.Account.Provider;
    /// Kimi has two sites. A new account is asked for at one of them, and one that was signed in stays at its own.
    private string? region = row.Account.Provider == Provider.Kimi && row.SignIn?.SignedIn != true ? model.KimiRegion : null;
    private static string SiteOf(string region) => KimiGrok.Sites.First(s => s.Region == region).Site;
    private static string Other(string region) => KimiGrok.Sites.First(s => s.Region != region).Region;
    public string Title => row.IsInTerminal ? Phrase.Of($"Sign in to {Providers.Label(App)} as “{row.Name}”") : ByCommand ? Phrase.Of($"Sign in to {Command} as “{row.Name}”") : Phrase.Of($"Sign in to “{row.Name}”");
    public string Intro => row.IsInTerminal
        ? (region is null ? Phrase.Of($"A terminal opens and signs {Providers.Label(App)}’s own command in for this account.")
                : Phrase.Of($"A terminal opens and signs {Providers.Label(App)}’s own command in for this account, at {SiteOf(region)}."))
            + " " + Phrase.Of(App == Provider.Grok ? "It shows a link and a code. Open the link in the browser where you use this account, and compare the code."
                : "The link opens in your browser. To use another browser, copy it from the terminal.")
            + "\n\n" + Phrase.Of($"The sign-in that {Providers.Label(App)} already has on this PC isn’t copied, as two copies would sign each other out. It stays as it is.")
        : InTerminal
        ? Phrase.Of($"A terminal opens and signs in {Command} for this account.") + " " + OwnOfTheApp + "\n\n"
            + Phrase.Of("If the browser doesn’t come back, copy the link from the terminal and paste the code there. OmniGraft can’t see how the sign-in ends, or whether it is for the same person as before.")
        : ByCommand ? Phrase.Of($"{Command} signs in for this account, on its maker’s own page in your browser. OmniGraft doesn’t see your password.") + " " + OwnOfTheApp
        : Phrase.Of("Your browser opens ChatGPT’s own sign-in page. OmniGraft doesn’t see your password.")
            + (wasSignedIn ? " " + Phrase.Of("The name, chats and settings of this account stay. The old sign-in stays until the new one is finished.") : "");

    private string OwnOfTheApp => Phrase.Of($"The {Providers.Label(App)} app has a sign-in of its own: open the account for that.");

    /// Asked for anew when the names or emails are hidden, as it can have one.
    public string Status => status();
    public void FollowNames(bool follows) { if (follows) model.NamesChanged += NamesChanged; else model.NamesChanged -= NamesChanged; }
    private void NamesChanged() => Changed("");
    public string Code => step?.Code ?? "";
    public string CodeHelp => step?.Code is null ? "" : Phrase.Of($"Open {step.Address} and type this code there. Only type it on that page, and give it to nobody.");
    public string CloseText => isDone || InTerminal ? Phrase.Of("Close", "a button") : Phrase.Of("Cancel");

    public string MainAction => InTerminal ? Phrase.Of("_Open terminal") : isDone ? Phrase.Of("_Sign in again") : !withCode ? Phrase.Of("_Open browser") : step is null && !isStarting ? Phrase.Of("_Get a code") : Phrase.Of("_Open page");
    public string MainSpoken => MainAction.Replace("_", "");
    public string CopyAction => withCode ? Phrase.Of("_Copy code") : Phrase.Of("_Copy link");
    public string SwitchAction => region is { } at ? Phrase.Of($"_Use {SiteOf(Other(at))} instead") : ByCommand ? InTerminal ? Phrase.Of("_Use the browser instead") : Phrase.Of("_Use a terminal instead") : withCode ? Phrase.Of("_Use the browser instead") : Phrase.Of("_Use a code instead");
    public bool HasMain => !isDone || isAnother;
    /// Not where only the page that the command opened brings the answer back.
    public bool HasCopy => !InTerminal && !isDone && !(withCode && step is null) && App != Provider.Claude && step?.IsOpened != true;
    public bool HasSwitch => region is not null || (ByCommand || !InTerminal) && !isDone;
    /// Nothing is left to press but Close.
    public bool IsOver => isDone && !isAnother;

    private void Update(string say) => Update(() => say);
    private void Update(Func<string> say)
    {
        // Emptied first, so that the same words are read out again.
        status = () => "";
        Changed(nameof(Status));
        status = say;
        Changed("");
    }

    /// The first button.
    public async Task OpenAsync()
    {
        if (InTerminal)
        {
            Update(await model.SignInToCommandAsync(row, region) ?? (row.IsInTerminal ? Phrase.Of("Finish the sign-in in the terminal. The account then shows it by itself.")
                : Phrase.Of("Finish the sign-in in the terminal, then choose Refresh usage in the account’s menu.")));
            return;
        }
        if (step is { IsOpened: false } known) await OpenPageAsync(known);
        else if (isStarting) Then(OpenPageAsync, withCode ? Phrase.Of("The page opens as soon as the code is there.") : Phrase.Of("The browser opens as soon as the link is there."));
        else await StartAsync(withCode ? null : OpenPageAsync);
    }

    public async Task CopyAsync()
    {
        if (step is { } known) Copy(known);
        else if (isStarting) Then(CopyLater, Phrase.Of("The link is copied as soon as it is there."));
        else await StartAsync(CopyLater);
    }

    private Task CopyLater(SignInStep its)
    {
        Copy(its);
        return Task.CompletedTask;
    }

    private void Then(Func<SignInStep, Task> what, string say)
    {
        then = what;
        Update($"{Phrase.Of("Starting…")} {say}");
    }

    public Task SwitchAsync()
    {
        if (region is { } at)
        {
            region = Other(at);
            Update(Phrase.Of($"The sign-in will be at {SiteOf(region)}."));
            return Task.CompletedTask;
        }
        if (ByCommand)
        {
            Cancel();
            (InTerminal, step, isStarting, attempt) = (!InTerminal, null, false, null);
            Update(InTerminal ? Phrase.Of("The sign-in will be in a terminal.") : Phrase.Of("The sign-in will be in your browser."));
            return Task.CompletedTask;
        }
        withCode = !withCode;
        return StartAsync(withCode ? null : OpenPageAsync);
    }

    /// Codex ends a moment later, without anybody waiting for it.
    public void Cancel() => attempt?.Cancel();

    private static string Waiting => Phrase.Of("Waiting for you to finish in the browser…");

    private async Task OpenPageAsync(SignInStep its)
    {
        var problem = await model.OpenPageAsync(its);
        // It may be over by now.
        if (step == its) Update(problem ?? Waiting);
    }

    private void Copy(SignInStep its)
    {
        try { copy(its.Code ?? its.Link); }
        // Another program can be holding the clipboard.
        catch (Exception) { Update(Phrase.Of("It couldn’t be copied. Try again.")); return; }
        Update(its.Code is null ? Phrase.Of("Link copied. Open it in a browser on this PC, and don’t share it.") : $"{Phrase.Of("Code copied.")} {Waiting}");
    }

    private async Task StartAsync(Func<SignInStep, Task>? first)
    {
        attempt?.Cancel();
        var mine = attempt = new();
        var (last, ended) = (running, new TaskCompletionSource());
        running = ended.Task;
        (step, then, isStarting, isDone, isAnother) = (null, first, true, false, false);
        Update(Phrase.Of("Starting…"));
        try
        {
            await last;
            // The one before was finished after all, or the window was closed.
            if (isDone || mine.IsCancellationRequested) return;
            var end = await model.SignInAsync(row, withCode, new Progress<SignInStep>(async its =>
            {
                if (attempt != mine || mine.IsCancellationRequested || !isStarting) return;
                (step, isStarting) = (its, false);
                Update(its.Code is null ? Waiting : $"{Phrase.Of("The code is ready.")} {Waiting}");
                if (then is not null && !its.IsOpened) await then(its);
            }), mine.Token);
            if (!end.Done && attempt != mine) return;
            (step, isStarting, isDone, isAnother) = (null, false, end.Done, end.IsAnother);
            Update(end.Text);
        }
        finally { ended.SetResult(); }
    }
}
