using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>For the code, whatever the language is.</summary>
internal enum HelpPage { SecondAccount, WhichAccount, NewPc, BeforeLimit, SeeLeft, Cost, FindChat, FindKeys, GoOn, AnswerHere, GoOnElsewhere, LockIt }

/// <summary>A short page of help: what to do, step by step, and where to begin.</summary>
internal sealed record HowTo(HelpPage Page, string Group, string Title, string Note, string Words, IReadOnlyList<string> Steps)
{
    public string Caution { get; init; } = "";
    /// The setting it leads to, by its name. Without one, it leads to the page.
    public string? Setting { get; init; }
    public Place Place { get; init; } = Place.Settings;
    public string Button => Setting is null ? Phrase.Of($"Go to {MenuPages.Label(Place)}") : Phrase.Of("Go to this setting");
}

/// <summary>The pages of help. Each says what Settings and the pages don't say by themselves: which steps belong together.</summary>
internal static class HowTos
{
    private static string Accounts => Phrase.Of("Accounts");
    private static string Limits => Phrase.Of("Limits and cost");
    private static string Work => Phrase.Of("Conversations and agents");

    public static IReadOnlyList<HowTo> All =>
    [
        new(HelpPage.SecondAccount, Accounts, Phrase.Of("Use a second account"), Phrase.Of("Two accounts of one app, open beside each other"), Phrase.Of("add another more several sign in"),
        [
            Phrase.Of("On the page Accounts, choose Add account. Choose the app, type a name and choose Add and open."),
            Phrase.Of("The app opens in a window of its own. Sign in there once. For ChatGPT the button is usually Add and sign in, and you sign in with your browser."),
            Phrase.Of("It stays signed in, and the account you already had stays as it is. Later, choose Open beside the account you want."),
        ]) { Place = Place.Accounts,
            // As SignIn.Caution has it.
            Caution = Phrase.Of("For Claude, sign in with your email address and the code Claude emails you, not with Google, your company or an emailed link: those finish in the browser, which can sign in your usual Claude instead.") },
        new(HelpPage.WhichAccount, Accounts, Phrase.Of("See which account to use next"), Phrase.Of("The one with the most left, or whose limit resets soon"), Phrase.Of("best free compare sort"),
        [
            Phrase.Of("On the page Accounts, look above the list. With the limits of two accounts or more, it can say which one to use next, and which one runs out first. That is one whose limit still has something and resets within a day, or else the one with the most left. Open beside it opens it."),
            Phrase.Of("With three accounts or more, you can also sort the list. Choose the filter button at the top, then Most left under Sort by."),
        ]) { Place = Place.Accounts },
        new(HelpPage.NewPc, Accounts, Phrase.Of("Take your accounts to a new PC"), Phrase.Of("With their names, tags and notes, but without conversations"), Phrase.Of("transfer move computer export"),
        [
            Phrase.Of("In Settings, choose Export, tick the accounts and save the file. Your usual account of each app isn’t in it."),
            Phrase.Of("Take the file to the other PC, and choose Import at the same place there."),
            Phrase.Of("Sign in to each account there. If you tick it, the logins of the commands of Claude, ChatGPT, Kimi and Grok go along, behind a password. Those of Antigravity and of the Claude app can’t."),
        ]) { Setting = "Move accounts to another PC in a file", Caution = Phrase.Of("A login that goes along is moved, not copied. Don’t use that account on this PC any more.") },
        new(HelpPage.LockIt, Accounts, Phrase.Of("Lock OmniGraft"), Phrase.Of("With a password of its own or Windows Hello"), Phrase.Of("password fingerprint face pin privacy security"),
        [
            Phrase.Of("In Settings, turn on a password, Windows Hello or both."),
            Phrase.Of("Choose after how long without use it locks by itself. Lock now does it at once."),
            Phrase.Of("Notifications, widgets, shortcuts and the omnigraft command go on as before while it is locked."),
        ]) { Setting = "Unlock with a password", Caution = Phrase.Of("It keeps others from looking. The files on this PC stay as readable for your Windows account as before.") },
        new(HelpPage.BeforeLimit, Limits, Phrase.Of("Know before a limit runs out"), Phrase.Of("A notification while you work in another program"), Phrase.Of("alert warn told low"),
        [
            Phrase.Of("In Settings, choose how much may be left when OmniGraft tells you."),
            Phrase.Of("For several levels, or others for one account, use Levels for each account, just below."),
            Phrase.Of("Leave OmniGraft running. It can go on without its window."),
        ]) { Setting = "Tell me when a limit is low" },
        new(HelpPage.SeeLeft, Limits, Phrase.Of("Always see what is left"), Phrase.Of("In a small window or as rings at the edge"), Phrase.Of("widget overlay mini"),
        [
            Phrase.Of("In Settings, turn on Keep limits on screen. A small window shows the lowest limit of each account."),
            Phrase.Of("To have rings at the edge of the screen instead, change Show the mini window as."),
            Phrase.Of("To choose other limits, use Limits in the mini window."),
        ]) { Setting = "Keep limits on screen" },
        new(HelpPage.Cost, Limits, Phrase.Of("See what your use would cost"), Phrase.Of("An estimate from API prices, and not a bill"), Phrase.Of("money price spend tokens budget"),
        [
            Phrase.Of("Open Usage and cost. It counts the chats on this PC, which can take some minutes the first time."),
            Phrase.Of("On the tab Overview, choose the days, such as Last 30 days."),
            Phrase.Of("Below that, under Where it went, compare accounts, models, projects or chats."),
            Phrase.Of("On the tab Plans and budget, compare it with what you pay. For this, first add your plans under Subscriptions."),
        ]) { Place = Place.Usage },
        new(HelpPage.FindChat, Work, Phrase.Of("Find an old conversation"), Phrase.Of("By its words, title or folder"), Phrase.Of("search history chat"),
        [
            Phrase.Of("Open Conversations and type words you remember. Put words in quotes to keep them together."),
            Phrase.Of("To see fewer, choose one under Account. In a narrow window, choose the filter button first."),
            Phrase.Of("Open a conversation to read it."),
            Phrase.Of("If you don’t remember any words, choose Map of past work above the list. It shows what each project was about."),
        ]) { Place = Place.Conversations },
        new(HelpPage.FindKeys, Work, Phrase.Of("Find keys left in conversations"), Phrase.Of("Keys and passwords that were pasted or printed there"), Phrase.Of("secret token leak credentials safety privacy"),
        [
            Phrase.Of("Open Conversations and choose Look for keys and passwords above the list. In the window that opens, choose Look now."),
            Phrase.Of("Choose one that was found, then Open conversation to see where it is."),
            Phrase.Of("Get a new key from its maker first, and have the old one withdrawn there. Deleting the conversation doesn’t make it safe again."),
        ]) { Place = Place.Conversations },
        new(HelpPage.GoOn, Work, Phrase.Of("Continue a conversation"), Phrase.Of("In a terminal, with everything said so far"), Phrase.Of("resume go on chat"),
        [
            Phrase.Of("Open the conversation from the page Conversations."),
            Phrase.Of("Choose Resume in a terminal. It uses the limits of the account that it goes on as."),
            Phrase.Of("To leave the old one as it is, choose Resume as a copy instead. Kimi does that only when the conversation is closed everywhere, and conversations of Antigravity can’t be copied like this."),
        ]) { Place = Place.Conversations },
        new(HelpPage.GoOnElsewhere, Work, Phrase.Of("Go on with another account"), Phrase.Of("When one account has reached its limit"), Phrase.Of("share conversations setup skills switch"),
        [
            Phrase.Of("On the page Accounts, open the menu beside the account and choose Share conversations. Tick the accounts that should show the same ones."),
            Phrase.Of("Close both accounts first. From then on, OmniGraft brings them up to date each time one of them opens."),
            Phrase.Of("For the same skills, instructions and settings, choose Share setup in the same menu."),
        ]) { Place = Place.Accounts, Caution = Phrase.Of("The other account sends the whole conversation to its own service, so only share between accounts that may see it.") },
        new(HelpPage.AnswerHere, Work, Phrase.Of("Answer an agent without its window"), Phrase.Of("Allow or deny what it asks for, in a small window of OmniGraft"), Phrase.Of("permission approve hook"),
        [
            Phrase.Of("In Settings, choose the accounts and tick Let me answer here. For Codex, also trust the new entry in Codex itself."),
            Phrase.Of("Begin a new session. One that is open already doesn’t ask here. With Codex, it has to be in a terminal."),
            Phrase.Of("When the agent asks for something, a small window comes up, but not while you use the window of the session. Allow it or deny it there."),
            Phrase.Of("You can also be asked before an agent starts helpers while a limit is low. Choose the level in Settings, and tick it for the account."),
        ]) { Setting = "Answer agents here", Caution = Phrase.Of("What you allow is done with the rights the session has. Read a command to its end first.") },
    ];

    /// What people on this page most likely want to know.
    public static HowTo? For(Place place) => place switch
    {
        Place.Accounts => The(HelpPage.SecondAccount),
        Place.Usage or Place.Subscriptions => The(HelpPage.Cost),
        Place.Conversations => The(HelpPage.FindChat),
        Place.Agents => The(HelpPage.AnswerHere),
        _ => null,
    };

    private static HowTo The(HelpPage page) => All.First(h => h.Page == page);
}
