using Microsoft.Win32;

namespace OmniGraft.Core;

/// <summary>Opens the web page of an account in the person's Edge or Chrome, with a browser data folder only for that account.
/// The folder holds a live web sign-in. It is made, renamed and deleted here, and nothing in it is ever read.</summary>
public static class OwnBrowser
{
    /// Key names the folder, as one browser can't use the data of another.
    public sealed record Browser(string Key, string Name, string Exe);

    internal const string FolderName = "browser";

    /// The page, and what to call it.
    public static (string Name, string Url) Site(Provider provider) => provider switch
    {
        Provider.Claude => ("claude.ai", "https://claude.ai/"),
        Provider.ChatGpt => ("chatgpt.com", "https://chatgpt.com/"),
        // Antigravity has no page for its accounts. They are Google Accounts.
        Provider.Antigravity => (Phrase.Of("the Google Account page"), "https://myaccount.google.com/"),
        _ => throw new GraftException(Phrase.Of($"OmniGraft can’t open a web page as an account of {Providers.Label(provider)} yet.")),
    };

    /// Pages of the site that list what an account has online. The person looks and searches there, on Anthropic's own pages.
    public static IReadOnlyList<(string Key, string Address)> Pages(Provider provider) => provider == Provider.Claude
        ? [("chats", "https://claude.ai/recents"), ("projects", "https://claude.ai/projects"), ("artifacts", "https://claude.ai/artifacts"), ("usage", "https://claude.ai/settings/usage")]
        : provider == Provider.ChatGpt ? [("usage", "https://chatgpt.com/codex/settings/usage"), ("chats", "https://chatgpt.com/")] : [];

    private static string AddressOf(Account account, string? page) => page is null ? Site(account.Provider).Url
        : Pages(account.Provider).Where(p => p.Key == page).Select(p => p.Address).FirstOrDefault() ?? throw new ArgumentException("No such page.", nameof(page));

    /// Beside the account's other folders: the home folder is open to the commands of Codex, and the data folder can belong to another tool.
    public static string FolderOf(Account account) => Path.Combine(Path.GetDirectoryName(Files.Full(account.HomeDir!))!, FolderName);

    /// Beside a folder that the person made is no place of ours.
    internal static bool CanHave(Account account) => account is { IsDefault: false, LimitsOnly: false, IsPlace: false, IsExport: false, IsPersonsFolder: false };

    /// Whether it was opened before, so that there may be a web sign-in.
    public static bool Has(Account account) => CanHave(account) && Directory.Exists(FolderOf(account));

    /// The folders on the disk that may hold a web sign-in, also one that an interrupted removal left under another name.
    public static IReadOnlyList<string> Left(Account account) =>
        CanHave(account) ? new[] { FolderOf(account), AccountStore.Aside(FolderOf(account)) }.Where(Directory.Exists).ToList() : [];

    /// The installed ones, the person's usual one first.
    public static IReadOnlyList<Browser> Installed()
    {
        var shared = new[] { "ProgramFiles", "ProgramFiles(x86)" }.Select(n => Environment.GetEnvironmentVariable(n) ?? "").Where(Path.IsPathFullyQualified);
        return InOrder([.. shared, Apps.Local], Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice", "ProgId", null) as string);
    }

    internal static IReadOnlyList<Browser> InOrder(IReadOnlyList<string> roots, string? usual)
    {
        Browser? Find(string key, string name, string place) => roots.Select(r => Path.Combine(r, place)).FirstOrDefault(File.Exists) is { } exe ? new(key, name, exe) : null;
        var (edge, chrome) = (Find("edge", "Microsoft Edge", @"Microsoft\Edge\Application\msedge.exe"), Find("chrome", "Google Chrome", @"Google\Chrome\Application\chrome.exe"));
        return (usual?.StartsWith("ChromeHTML", StringComparison.OrdinalIgnoreCase) == true ? new[] { chrome, edge } : [edge, chrome]).OfType<Browser>().ToList();
    }

    /// Whoever manages the PC can give a browser one folder, and then it doesn't use the one it is started with.
    private static bool HasFixedFolder(Browser browser)
    {
        var policy = @"\SOFTWARE\Policies\" + (browser.Key == "edge" ? @"Microsoft\Edge" : @"Google\Chrome");
        return new[] { "HKEY_LOCAL_MACHINE", "HKEY_CURRENT_USER" }.Any(root => Registry.GetValue(root + policy, "UserDataDir", null) is string { Length: > 0 });
    }

    /// The one the account was opened in before goes first, because the sign-in is there.
    internal static Browser Choose(Account account, IReadOnlyList<Browser> installed, Func<Browser, bool> hasFixedFolder)
    {
        if (installed.Count == 0) throw new GraftException(Phrase.Of("This needs Microsoft Edge or Google Chrome, and neither was found on this PC."));
        var usable = installed.Where(b => !hasFixedFolder(b)).ToList();
        return usable.FirstOrDefault(b => Directory.Exists(Path.Combine(FolderOf(account), b.Key))) ?? usable.FirstOrDefault()
            ?? throw new GraftException(Phrase.Of($"The policies of this PC give {installed.Select(b => b.Name).Aggregate((some, one) => Phrase.Of($"{some} and {one}"))} one data folder for everything, so an account can’t have its own."));
    }

    public static LaunchPlan Plan(Account account, Browser browser, string? page = null) => new(browser.Exe,
        ["--user-data-dir=" + Path.Combine(FolderOf(account), browser.Key), "--no-first-run", "--no-default-browser-check", AddressOf(account, page)], Launcher.Clean());

    /// Opens the page, in a new tab when that browser is open already. Hands back the browser's name.
    public static string Open(AccountStore store, Account account, string? page = null) => Open(store, account, Installed(), HasFixedFolder, Launcher.StartAndLeave, page);

    internal static string Open(AccountStore store, Account account, IReadOnlyList<Browser> installed, Func<Browser, bool> hasFixedFolder, Action<LaunchPlan> start, string? page = null)
    {
        account.RefuseIfOnlyRead();
        if (!CanHave(account)) throw new GraftException(Phrase.Of("The default account has no browser of its own. Use your usual browser for it."));
        var folder = FolderOf(account);
        // The list can be edited by hand.
        if (!Files.IsInside(folder, store.Root)) throw new GraftException(Phrase.Of($"{folder} isn’t in OmniGraft’s folder, so no browser was opened."));
        var browser = Choose(account, installed, hasFixedFolder);
        var opened = false;
        // A removal waits, so that no web sign-in is left where nothing shows it.
        store.WhileListed(account, () =>
        {
            store.RefuseToOpen(account);
            var data = Path.Combine(folder, browser.Key);
            var (isFirst, isNew) = (!Directory.Exists(folder), !Directory.Exists(data));
            try
            {
                Directory.CreateDirectory(data);
                CodexSandbox.Protect(store.Root);
                if (isNew) SkipLogonCheck(data);
                start(Plan(account, browser, page));
                opened = true;
            }
            catch (Exception e)
            {
                // No browser has used it, and it would look as if there were a sign-in.
                if (isNew) Files.DeleteTree(isFirst ? folder : data);
                if (e is IOException or UnauthorizedAccessException) throw new GraftException(Phrase.Of($"The browser’s folder couldn’t be made. {e.Message}"));
                throw;
            }
        });
        return opened ? browser.Name : throw new GraftException(Phrase.Of($"“{account.Name}” isn’t in the list any more."));
    }

    /// In a new folder, both browsers try to sign in to Windows with an empty password, to see whether the person has one. Windows counts that as a
    /// failed sign-in, and some PCs lock the person out after a few. So a new folder says that there is a password, as of now.
    internal static void SkipLogonCheck(string data)
    {
        // Microseconds since 1601, as the browsers count.
        var now = DateTime.UtcNow.ToFileTimeUtc() / 10;
        File.WriteAllText(Path.Combine(data, "Local State"), $$"""{"password_manager":{"os_password_blank":false,"os_password_last_changed":"{{now}}" } }""");
    }
}
