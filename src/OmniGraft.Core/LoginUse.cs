namespace OmniGraft.Core;

/// <summary>Says to every OmniGraft on this PC that a ChatGPT login is in use. Codex can renew a login whenever it runs, so
/// whatever OmniGraft starts with one shares this, and moving the login or signing in again needs it alone. Windows lets go of it when a program ends.
/// The usual account has none, because nothing is written into its folder.</summary>
internal static class LoginUse
{
    /// A check has 30 seconds to answer and then 60 to end, and a little more.
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(95);

    internal const string FileName = "omnigraft.lock";
    private static string? FileOf(Account account) => account is { Provider: Provider.ChatGpt, IsDefault: false, HomeDir: { } home } && Directory.Exists(home) ? Path.Combine(home, FileName) : null;

    /// Null when the account needs none.
    public static IDisposable? Share(Account account)
    {
        if (FileOf(account) is not { } file) return null;
        try { return Files.Retry(() => new FileStream(file, FileMode.OpenOrCreate, FileAccess.Read, FileShare.Read)); }
        catch (IOException e) when (Files.IsInUse(e)) { throw new GraftException(Phrase.Of($"The login of “{account.Name}” is being changed. Try again in a moment.")); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of($"OmniGraft can’t write in the folder of “{account.Name}”, so it can’t use its login safely.")); }
    }

    public static IDisposable? Alone(Account account, TimeSpan? wait = null)
    {
        if (FileOf(account) is not { } file) return null;
        for (var until = DateTime.UtcNow + (wait ?? Longest); ; Thread.Sleep(100))
            try { return new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException e) when (Files.IsInUse(e))
            {
                if (DateTime.UtcNow >= until) throw new GraftException(Phrase.Of($"A terminal or a check of the limits is using the login of “{account.Name}”. Close that terminal, or try again in a minute."));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of($"OmniGraft can’t write in the folder of “{account.Name}”, so its login can’t be changed.")); }
    }
}
