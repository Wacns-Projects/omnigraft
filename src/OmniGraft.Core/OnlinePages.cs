namespace OmniGraft.Core;

/// <summary>The pages of the site inside OmniGraft, for one account. The folder holds a live web sign-in, apart from that of the account's own browser.
/// It is made and deleted here, and nothing in it is ever read.</summary>
public static class OnlinePages
{
    /// For the usual accounts of the apps, which have no folder of ours.
    public const string FolderName = "online";
    private const string Inside = "inside";

    public static bool CanHave(Account account) => OwnBrowser.Pages(account.Provider).Count > 0 && (account.IsDefault || OwnBrowser.CanHave(account));

    public static string FolderOf(AccountStore store, Account account) =>
        account.IsDefault ? Path.Combine(store.Root, FolderName, Providers.Key(account.Provider)) : Path.Combine(OwnBrowser.FolderOf(account), Inside);

    /// Makes the folder, and says whether it is new.
    public static (string Folder, bool IsNew) Prepare(AccountStore store, Account account)
    {
        account.RefuseIfOnlyRead();
        var folder = CanHave(account) ? FolderOf(store, account) : throw new GraftException(Phrase.Of($"OmniGraft can’t open a web page as an account of {Providers.Label(account.Provider)} yet."));
        // The list can be edited by hand.
        if (!Files.IsInside(folder, store.Root)) throw new GraftException(Phrase.Of($"{folder} isn’t in OmniGraft’s folder, so no page was opened."));
        var isNew = !Directory.Exists(folder);
        void Make()
        {
            store.RefuseToOpen(account);
            Directory.CreateDirectory(folder);
            CodexSandbox.Protect(store.Root);
            if (isNew) OwnBrowser.SkipLogonCheck(Directory.CreateDirectory(Path.Combine(folder, "EBWebView")).FullName);
        }
        try
        {
            // A removal waits, so that no web sign-in is left where nothing shows it.
            if (account.IsDefault) Make();
            else if (!store.WhileListed(account, Make)) throw new GraftException(Phrase.Of($"“{account.Name}” isn’t in the list any more."));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of($"The browser’s folder couldn’t be made. {e.Message}")); }
        return (folder, isNew);
    }

    /// The page of the site that an address belongs to.
    public static string? PageOf(Provider provider, Uri address) => OwnBrowser.Pages(provider).Where(p => new Uri(p.Address) is var its && its.Host == address.Host
        && (address.AbsolutePath == its.AbsolutePath || its.AbsolutePath != "/" && address.AbsolutePath.StartsWith(its.AbsolutePath + "/", StringComparison.Ordinal))).Select(p => p.Key).FirstOrDefault();

    /// Whether a new window for this address belongs beside the page, as those of a sign-in do. Every other link opens in the person's usual browser.
    public static bool StaysInside(Uri address) => address.Scheme == Uri.UriSchemeHttps
        && new[] { "claude.ai", "claude.com", "chatgpt.com", "openai.com", "anthropic.com", "accounts.google.com", "appleid.apple.com", "login.microsoftonline.com" }.Any(h => address.Host == h || address.Host.EndsWith("." + h, StringComparison.Ordinal));

    /// What the browser is started with, so that it takes the same way to the internet as OmniGraft.
    public static string WayOut(InternetChoice choice) => choice.Proxy switch
    {
        ProxyUse.None => "--no-proxy-server",
        ProxyUse.Own when OwnProxy.Read(choice.Address).Its is { } its => $"--proxy-server=\"{OwnProxy.Text(its)}\""
            + (OwnProxy.Exceptions(choice.Except) is { Count: > 0 } except ? $" --proxy-bypass-list=\"{string.Join(';', except)}\"" : ""),
        _ => "",
    };
}
