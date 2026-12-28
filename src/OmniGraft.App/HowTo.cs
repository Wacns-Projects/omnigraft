using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A short page of help: what to do, step by step, and where to begin.</summary>
internal sealed record HowTo(string Group, string Title, string Note, string Words, IReadOnlyList<string> Steps)
{
    public string Caution { get; init; } = "";
    /// The setting it leads to, by its name. Without one, it leads to the page.
    public string? Setting { get; init; }
    public Place Place { get; init; } = Place.Settings;
    public string Button => Setting is null ? $"Go to {MenuPages.Label(Place)}" : "Go to this setting";
}

/// <summary>The pages of help. Each says what Settings and the pages don't say by themselves: which steps belong together.</summary>
internal static class HowTos
{
    private const string Accounts = "Accounts", Limits = "Limits and cost", Work = "Conversations and agents";

    public static IReadOnlyList<HowTo> All { get; } =
    [
        new(Accounts, "Use a second account", "Two accounts of one app, open beside each other", "add another more several sign in",
        [
            "On the page Accounts, choose Add account. Choose the app, type a name and choose Add and open.",
            "The app opens in a window of its own. Sign in there once. For ChatGPT the button is usually Add and sign in, and you sign in with your browser.",
            "It stays signed in, and the account you already had stays as it is. Later, choose Open beside the account you want.",
        ]) { Place = Place.Accounts, Caution = ForClaude(SignIn.Caution(Provider.Claude)!) },
        new(Accounts, "See which account to use next", "The one with the most left, or whose limit resets soon", "best free compare sort",
        [
            "On the page Accounts, look above the list. With the limits of two accounts or more, it can say which one has the most left, and which one runs out first.",
            "With three accounts or more, you can also sort the list. Choose the filter button at the top, then Most left under Sort by.",
        ]) { Place = Place.Accounts },
        new(Accounts, "Take your accounts to a new PC", "With their names, tags and notes, but without conversations", "transfer move computer export",
        [
            "In Settings, choose Export, tick the accounts and save the file. Your usual account of each app isn’t in it.",
            "Take the file to the other PC, and choose Import at the same place there.",
            "Sign in to each account there. Only logins of ChatGPT can go along, behind a password, if you tick that.",
        ]) { Setting = "Move accounts to another PC in a file", Caution = "A login of ChatGPT that goes along is moved, not copied. Don’t use that account on this PC any more." },
        new(Limits, "Know before a limit runs out", "A notification while you work in another program", "alert warn told low",
        [
            "In Settings, choose how much may be left when OmniGraft tells you.",
            "For several levels, or others for one account, use Levels for each account, just below.",
            "Leave OmniGraft running. It can go on without its window.",
        ]) { Setting = "Tell me when a limit is low" },
        new(Limits, "Always see what is left", "In a small window or as rings at the edge", "widget overlay mini",
        [
            "In Settings, turn on Keep limits on screen. A small window shows the lowest limit of each account.",
            "To have rings at the edge of the screen instead, change Show the mini window as.",
            "To choose other limits, use Limits in the mini window.",
        ]) { Setting = "Keep limits on screen" },
        new(Limits, "See what your use would cost", "An estimate from API prices, and not a bill", "money price spend tokens budget",
        [
            "Open Usage and cost. It counts the chats on this PC, which can take some minutes the first time.",
            "On the tab Overview, choose the days, such as Last 30 days.",
            "Below that, under Where it went, compare accounts, models, projects or chats.",
            "On the tab Plans and budget, compare it with what you pay. For this, first add your plans under Subscriptions.",
        ]) { Place = Place.Usage },
        new(Work, "Find an old conversation", "By its words, title or folder", "search history chat",
        [
            "Open Conversations and type words you remember. Put words in quotes to keep them together.",
            "To see fewer, choose one under Account. In a narrow window, choose the filter button first.",
            "Open a conversation to read it.",
        ]) { Place = Place.Conversations },
        new(Work, "Find keys left in conversations", "Keys and passwords that were pasted or printed there", "secret token leak credentials safety privacy",
        [
            "Open Conversations and choose Look for keys and passwords above the list. In the window that opens, choose Look now.",
            "Choose one that was found, then Open conversation to see where it is.",
            "Get a new key from its maker first, and have the old one withdrawn there. Deleting the conversation doesn’t make it safe again.",
        ]) { Place = Place.Conversations },
        new(Work, "Continue a conversation", "In a terminal, with everything said so far", "resume go on chat",
        [
            "Open the conversation from the page Conversations.",
            "Choose Resume in a terminal. It uses the limits of the account that it goes on as.",
            "To leave the old one as it is, choose Resume as a copy instead. Kimi does that only when the conversation is closed everywhere, and conversations of Antigravity can’t be copied like this.",
        ]) { Place = Place.Conversations },
        new(Work, "Answer an agent without its window", "Allow or deny what it asks for, in a small window of OmniGraft", "permission approve hook",
        [
            "In Settings, choose the accounts and tick Let me answer here. For Codex, also trust the new entry in Codex itself.",
            "Begin a new session. One that is open already doesn’t ask here. With Codex, it has to be in a terminal.",
            "When the agent asks for something, a small window comes up, but not while you use the window of the session. Allow it or deny it there.",
        ]) { Setting = "Answer agents here", Caution = "What you allow is done with the rights the session has. Read a command to its end first." },
    ];

    /// What people on this page most likely want to know.
    public static HowTo? For(Place place) => place switch
    {
        Place.Accounts => Named("Use a second account"),
        Place.Usage or Place.Subscriptions => Named("See what your use would cost"),
        Place.Conversations => Named("Find an old conversation"),
        Place.Agents => Named("Answer an agent without its window"),
        _ => null,
    };

    private static string ForClaude(string caution) => $"For Claude, {char.ToLowerInvariant(caution[0])}{caution[1..]}";
    private static HowTo Named(string title) => All.First(h => h.Title == title);
}
