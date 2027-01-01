namespace OmniGraft.Core;

/// <summary>Opens a conversation with the command of an account, as AgentRun does for a single prompt.</summary>
public static class LiveChats
{
    /// The first version whose way to talk to a program works well, from the makers' lists of changes, read on 1 January 2027. For the others there is none to tell.
    private static readonly Dictionary<Provider, Version> Least = new() { [Provider.Kimi] = new(2, 12, 0), [Provider.Grok] = new(1, 0, 29), [Provider.Antigravity] = new(1, 6, 4) };

    /// Why the account can't be talked to here, or null.
    public static string? WhyNot(Account account) =>
        account.LimitsOnly ? Phrase.Of("This account is only for its limits.")
        : account.IsPlace || account.IsExport ? Phrase.Of("This belongs to no account here.") : null;

    /// Why this can't begin, or null.
    public static string? WhyNot(LiveStart start) =>
        WhyNot(start.Account) ?? StartFolder.Problem(start.Folder)
        ?? (start.Session is { } id && !ChatResume.IsIdOf(start.Account.Provider, id) ? Phrase.Of("The ID of this conversation can’t be used in a command.")
            : !IsName(start.Model) || !IsName(start.Thinking) ? Phrase.Of("The name of the model has signs in it that can’t be sent.")
            : start.Instructions.Length > AgentRun.LongestPrompt ? Phrase.Count(AgentRun.LongestPrompt, $"The instructions are too long. At most 1 letter fits.", $"The instructions are too long. At most {MessageNumbers.Count(AgentRun.LongestPrompt):count} letters fit.") : null);

    private static bool IsName(string name) => name.Length <= 200 && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or '/' or ':' or '@' or '[' or ']');

    public static async Task<LiveChat> OpenAsync(LiveStart start, AccountStarts starts, Action<LiveEvent> tell, CancellationToken cancel)
    {
        var account = start.Account;
        account.RefuseIfOnlyRead();
        if (WhyNot(start) is { } why) throw new GraftException(why);
        var exe = Apps.Cli(account.Provider);
        var store = new AccountStore(AccountStore.DefaultRoot);
        var wire = await Task.Run(() =>
        {
            Launcher.Prepare(account, store);
            ChatShares.BeforeOpening(store, account);
            SetupShare.BeforeOpening(store, account);
            using var login = LoginUse.Share(account);
            var plan = Launcher.StartInfo(LocalProxy.With(Launcher.TerminalPlan(account, exe, Arguments(start, exe), starts, _ => { }, start.Service, start.Folder), account, starts));
            store.RefuseToOpen(account);
            plan.WorkingDirectory = start.Folder;
            return new LiveWire(plan);
        }, cancel);
        var chat = Of(wire, start);
        await chat.BeginAsync(tell, TimeSpan.FromMinutes(2), cancel);
        return chat;
    }

    internal static LiveChat Of(ILiveWire wire, LiveStart start) => start.Account.Provider switch
    {
        Provider.Claude => new ClaudeLive(wire, start),
        Provider.ChatGpt => new CodexLive(wire, start),
        _ => new AcpLive(wire, start, Least.GetValueOrDefault(start.Account.Provider)),
    };

    internal static IReadOnlyList<string> Arguments(LiveStart start, string exe) => start.Account.Provider switch
    {
        Provider.Claude => ClaudeLive.Arguments(start, isScript: Path.GetExtension(exe).ToLowerInvariant() is ".cmd" or ".bat"),
        Provider.ChatGpt => ["app-server"],
        Provider.Kimi or Provider.Antigravity => ["acp"],
        Provider.Grok => ["--no-auto-update", "agent", "stdio"],
        _ => throw new ArgumentOutOfRangeException(nameof(start)),
    };
}
