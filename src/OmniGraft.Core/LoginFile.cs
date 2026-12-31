using System.Text;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>The file with the ChatGPT login of an account, for whoever wants to look at it or change it by hand. Nothing of it is kept anywhere else.</summary>
public static class LoginFile
{
    public const int Longest = 256 * 1024;

    public static bool Has(Account account) => account is { Provider: Provider.ChatGpt, LimitsOnly: false, IsPlace: false };
    public static string PathOf(Account account) => CodexLogin.FileIn(account.HomeDir ?? TokenRecords.Home(account));

    public static string Read(Account account)
    {
        var file = PathOf(account);
        try
        {
            if (new FileInfo(file) is { Exists: true, Length: > Longest }) throw new GraftException(Phrase.Of("The login file is too large to be shown."));
            return File.ReadAllText(file, new UTF8Encoding(false, throwOnInvalidBytes: true));
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { throw new GraftException(Phrase.Of("There is no login file. ChatGPT makes one when you sign in.")); }
        catch (DecoderFallbackException) { throw new GraftException(Phrase.Of("The login file can’t be read as text.")); }
    }

    /// What is wrong with it, or null. Codex would only say that nobody is signed in.
    public static string? Problem(string text)
    {
        if (Encoding.UTF8.GetByteCount(text) > Longest) return Phrase.Of("This is too long for a login file.");
        try
        {
            using var its = JsonDocument.Parse(text);
            if (its.RootElement.ValueKind != JsonValueKind.Object) return Phrase.Of("A login file begins with { and ends with }.");
            // One with a key has no login of a person.
            if (its.RootElement.Field("OPENAI_API_KEY").Text() is { Length: > 0 }) return null;
            CodexLogin.Parse(its.RootElement);
            return null;
        }
        catch (JsonException e) { return Phrase.Of($"This is no valid JSON. Look at line {(e.LineNumber ?? 0) + 1}."); }
        catch (GraftException) { return Phrase.Of("ChatGPT couldn’t use this: a part of the login is missing or belongs to another one."); }
    }

    /// <param name="was">What was shown. When the file is another one by now, as after ChatGPT renewed the login, it is left alone.</param>
    /// <param name="isBack">It is what was there before, which goes back whatever it is.</param>
    public static void Save(Account account, string text, string was, bool isBack = false) => Save(account, text, was, home =>
        Running.Find(account) is not null ? Phrase.Of("ChatGPT is open as this account. Quit it first, then try again.") : new RunningCommands.OneLook().Why(home), isBack);

    internal static void Save(Account account, string text, string was, Func<string, string?> why, bool isBack = false)
    {
        account.RefuseIfOnlyRead();
        if (!isBack && Problem(text) is { } wrong) throw new GraftException(wrong);
        var home = account.HomeDir ?? TokenRecords.Home(account);
        if (why(home) is { } busy) throw new GraftException(busy);
        using var alone = LoginUse.Alone(account, TimeSpan.FromSeconds(5));
        if (Read(account) != was) throw new GraftException(Phrase.Of("The login was changed meanwhile, so nothing was saved. Open this again to see it."));
        Files.WriteAtomic(PathOf(account), text);
        CodexSandbox.LockLogin(home);
    }
}
