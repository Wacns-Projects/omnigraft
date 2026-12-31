namespace OmniGraft.Core;

/// <summary>The service has blocked this account, or wants it verified first. Page is the service's own page about that.</summary>
public sealed class BlockedException(string message, bool isVerifying, string page) : RefusedException(message, isVerifying ? "verify" : "blocked")
{
    /// The person can solve it with a verification.
    public bool IsVerifying => isVerifying;
    public string Page => page;
}

/// <summary>Tells from the words of a service whether an account is blocked. The words are only looked at and never shown, as they could name somebody or hold an address.</summary>
public static class BlockedAccounts
{
    /// Seen in public reports, as no service lists them.
    private static readonly string[] Verify = ["VALIDATION_REQUIRED", "verify your account to continue"],
        Blocked = ["organization has been disabled", "account has been disabled", "account has been suspended", "account_suspended", "account_disabled", "organization_disabled",
            "account_deactivated", "account has been deactivated", "deactivated_workspace", "workspace has been deactivated", "TOS_VIOLATION", "for violation of Terms of Service"];

    public static BlockedException? Find(Provider app, string? words)
    {
        bool Has(string[] some) => words is not null && some.Any(w => words.Contains(w, StringComparison.OrdinalIgnoreCase));
        if (PageOf(app) is not { } page) return null;
        // A verification comes first, as its text can name the terms too.
        if (app == Provider.Antigravity && Has(Verify))
            return new(Phrase.Of("Google wants you to verify this account before Antigravity works with it. Open this account and follow its link, or look at the help page."), true, "https://antigravity.google/docs/faq");
        return Has(Blocked) ? new(Phrase.Of($"{Providers.Label(app)}'s service has blocked this account. Its help page says why that happens and how to ask for a review."), false, page) : null;
    }

    private static string? PageOf(Provider app) => app switch
    {
        Provider.Claude => "https://support.claude.com/en/articles/8241253", Provider.ChatGpt => "https://help.openai.com/en/articles/10562188",
        Provider.Antigravity => "https://antigravity.google/docs/faq", _ => null,
    };
}
