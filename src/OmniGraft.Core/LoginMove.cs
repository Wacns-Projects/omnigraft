namespace OmniGraft.Core;

/// <summary>Makes an account of the login that the usual ChatGPT and Codex have now, so that it stays when somebody else signs in there. The login moves:
/// each can be renewed only once, so a copy would sign the other one out.</summary>
public static class LoginMove
{
    public static bool CanMove(Account account) => account is { IsDefault: true, Provider: Provider.ChatGpt };

    public static Account Keep(AccountStore store, string name) => Keep(store, name, TokenRecords.Home(Account.Default(Provider.ChatGpt)), home =>
        Running.Find(Account.Default(Provider.ChatGpt)) is not null ? Phrase.Of("Your usual ChatGPT is open. Quit it first, then try again.") : new RunningCommands.OneLook().Why(home));

    /// <param name="why">What still uses the login, or null.</param>
    internal static Account Keep(AccountStore store, string name, string home, Func<string, string?> why)
    {
        var file = CodexLogin.FileIn(home);
        if (!File.Exists(file)) throw new GraftException(Phrase.Of("Nobody is signed in to your usual ChatGPT."));
        if (why(home) is { } busy) throw new GraftException(busy);
        if (JsonFields.ReadFile(file).Field("OPENAI_API_KEY").Text() is { Length: > 0 }) throw new GraftException(Phrase.Of("An API key is saved together with this login, and it would be lost. Nothing was changed."));
        var login = CodexLogin.Read(file);
        if (login.UserOf(store.All().Where(a => !a.IsDefault), []) is { } user) throw new GraftException(Phrase.Of($"“{user.Name}” uses this login already."));
        var account = store.Add(Provider.ChatGpt, name);
        try
        {
            login.Write(account.HomeDir!, store.Root);
            // Not before the new one can be read back, and only while it is still the same.
            if (CodexLogin.Saved(account.HomeDir!)?.IsSame(login) != true || CodexLogin.Saved(home)?.IsSame(login) != true || why(home) is not null)
                throw new GraftException(Phrase.Of("The login was changed meanwhile, so nothing was moved. Try again."));
            Files.Retry(() => { File.Delete(file); return true; });
            LoginBackup.Drop(store.Root, [Account.Default(Provider.ChatGpt)]);
            return account;
        }
        catch (Exception e) when (e is GraftException or IOException or UnauthorizedAccessException)
        {
            // It is where it was, so the second one goes.
            if (File.Exists(file)) store.Remove(Provider.ChatGpt, account.Name, deleteData: true);
            throw e as GraftException ?? new GraftException(Phrase.Of($"The login couldn’t be moved. {e.Message}"));
        }
    }
}
