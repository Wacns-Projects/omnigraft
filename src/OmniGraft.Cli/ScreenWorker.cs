using OmniGraft.Core;

/// <summary>What came of something. Question asks before it is done, and Ends says that the view has to go.</summary>
internal sealed record Outcome(string Say, bool IsProblem = false, string? Question = null, ScreenWork? Next = null, bool Ends = false);

/// <summary>Does what was asked for in the full-screen view, by the same rules as the command for it. Not on the thread that shows it.</summary>
/// <param name="title">The name of an account as it is shown now.</param>
internal sealed class ScreenWorker(string root, string version, Func<Account, string> title, string? launcher)
{
    /// Its window gets a mark of its own once it shows, which can take a while. Nobody has to wait for that before the next thing.
    public Task Dressing { get; private set; } = Task.CompletedTask;

    /// Whether another open account lists a conversation of this one.
    internal Func<Account, IReadOnlyList<Account>, bool> SharesChats { get; init; } = (account, all) => SameChats.Question(account, all) is not null;

    private AccountStore Store() => new(root) { UserPath = WindowsPath.OfThisPerson() };

    public async Task<Outcome> DoAsync(ScreenWork work)
    {
        try
        {
            return work.Do switch
            {
                Do.Open => Open(work.Account!, work.IsSure),
                Do.Close => Close(work.Account!),
                Do.Web => new($"Opening {OwnBrowser.Site(work.Account!.Provider).Name} as {title(work.Account)} in {OwnBrowser.Open(Store(), Store().Now(work.Account))}. It has a sign-in of its own, apart from your usual browser."),
                Do.Set => Said(SettingsView.Change(root, work.Text, work.Value, version, _ => work.IsSure)),
                Do.LookForUpdate => await LookForUpdate(),
                Do.InstallUpdate => Install(work.Value),
                Do.Add => Add(work.Text),
                Do.Rename => Rename(work.Account!, work.Text),
                Do.Tags => Said(AccountCommands.Tags(Store(), Words(work), work.Account)),
                Do.Note => Said(AccountCommands.Note(Store(), Words(work), work.Account)),
                Do.MoveUp or Do.MoveDown => Move(work.Account!, work.Do == Do.MoveDown),
                _ => new(""),
            };
        }
        catch (Exception e) when (e is GraftException or UsageError) { return new(e.Message, true); }
        catch (Exception e) when (e is not OutOfMemoryException) { return new($"Something went wrong: {e.Message}", true); }
    }

    private static Outcome Said(IEnumerable<string> lines) => new(string.Join(" ", lines));

    private static Input Words(ScreenWork work)
    {
        string[] whom = [Providers.Key(work.Account!.Provider), work.Account.Name];
        return work.Text.Length == 0 ? new(whom, ["--clear"]) : new([.. whom, work.Text], []);
    }

    private Outcome Open(Account account, bool isSure)
    {
        account = Store().Now(account);
        account.RefuseIfOnlyRead();
        if (!isSure && SharesChats(account, Store().All()))
            return new("", Question: $"Open {title(account)}? Another open account of Claude lists a conversation that it lists too. Don't continue the same one in both: parts of it can be lost.", Next: new(Do.Open, account));
        var warning = Launcher.Warning(account);
        var isNew = !account.IsDefault && SignIn.Read(account).SignedIn == false;
        Launcher.Open(account);
        if (launcher is not null) Dressing = Task.WhenAll(Dressing, Task.Run(() => Taskbar.DressWhenShown(account, launcher, root, TimeSpan.FromSeconds(15))));
        return new(string.Join(" ", new[] { $"Opening {title(account)}.", warning, isNew ? SignIn.Caution(account.Provider) : null }.OfType<string>()));
    }

    private Outcome Close(Account account)
    {
        account = Store().Now(account);
        account.RefuseIfOnlyRead();
        if (Running.Find(account) is null) return new($"{title(account)} isn't open.");
        return Running.Close(account, TimeSpan.FromSeconds(15)) switch
        {
            CloseResult.Hidden => new($"{title(account)} has no window open but keeps running. To stop it, and all that it is still working on, use omnigraft close with --quit.", true),
            CloseResult.StillOpen => new($"{title(account)} is still open. It may be asking you something: check its window.", true),
            _ => new($"Closed {title(account)}."),
        };
    }

    private Outcome Add(string typed)
    {
        if (typed.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) is not [var app, var name]) return new("Type the app and a name, such as: claude work. The apps are claude, chatgpt, antigravity, kimi and grok.", true);
        var account = Store().Add(Providers.Parse(app), name);
        if (!AppParts.HasDesktop(account.Provider)) return new($"Added {title(account)}. To sign in, run this in a terminal: omnigraft login {Providers.Key(account.Provider)} {account.Name}");
        return new($"Added {title(account)}. Choose it and press O to open it, and sign in there. {SignIn.Caution(account.Provider)}");
    }

    private Outcome Rename(Account account, string name)
    {
        var renamed = Store().Rename(account, name);
        return Said(AccountCommands.AfterRename(Store(), renamed).Prepend($"It is now {title(renamed)}.").Concat(renamed.LimitsOnly ? [] : ["A desktop shortcut with the old name no longer works."]));
    }

    private Outcome Move(Account account, bool down)
    {
        account = Store().Now(account);
        var own = Store().All().Where(a => a.Provider == account.Provider && !a.IsDefault).ToList();
        var to = own.FindIndex(a => a.Name == account.Name) + (down ? 1 : -1);
        if (to < 0 || to >= own.Count) return new(down ? "It is the last already." : "It is the first already, after the default account.");
        Store().Move(account, own[to], down);
        return new($"{title(account)} is now number {to + 1} of {own.Count} in your own order.");
    }

    private async Task<Outcome> LookForUpdate()
    {
        var found = await UpdateView.FindAsync(() => Releases.NewestAsync(Releases.WantsTests(root)));
        return !Releases.IsNewer(found, version) ? new($"This is OmniGraft {version}, the newest version.")
            : new("", Question: $"OmniGraft {found} is out. This is {version}. To install it, this view ends, and OmniGraft closes and comes back by itself. Your accounts and terminals stay open. Install it?", Next: new(Do.InstallUpdate, Value: found));
    }

    /// The app waits until this program has ended, so the view goes and never waits for the update.
    private Outcome Install(string found)
    {
        var answer = UpdateView.AskApp(root, new(AppAsk.Update, Value: found) { Callers = RunningApp.Callers() });
        return answer is null ? new("The open OmniGraft didn't answer, so nothing was installed. Install the update in its window.", true) : new(answer.Say, !answer.Done, Ends: answer.Done);
    }
}
