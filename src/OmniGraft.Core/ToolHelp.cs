using System.Text;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>Has the assistant of an account look at a tool that is missing or doesn't work: in a terminal that the person sees, with a prompt they read before, and with the level that asks
/// before changes. Nothing of what was chosen for the account's own terminals counts here, as that could ask less.</summary>
public static partial class ToolHelp
{
    /// OmniGraft's window starts our command with it. Nobody types it, so the help doesn't name it.
    public const string Command = "repair-tool";
    public const int LongestPrompt = 4000;
    // Its encoding can begin with a line, and would be taken for an option.
    private const char Mark = 'p';

    /// Null for an app that can't be told to ask first. Kimi has only a level that plans.
    private static IReadOnlyList<string>? AskFirst(Provider app) => StartOptions.LevelsOf(app).FirstOrDefault(l => l.Key == (app == Provider.ChatGpt ? "read" : "ask")).Arguments;

    /// Whether an account can be asked at all.
    public static bool Can(Account account) => account is { LimitsOnly: false, IsExport: false, IsPlace: false } && AskFirst(account.Provider) is not null;

    /// Why this can't be asked, or null.
    public static string? WhyNot(Account account, string prompt) =>
        account.LimitsOnly ? Phrase.Of("This account is only for its limits.")
        : AskFirst(account.Provider) is null ? Phrase.Of($"{Apps.ProgramName(account.Provider)} can’t be told to ask before each change, so it isn’t used for this.")
        : prompt.Trim().Length == 0 ? Phrase.Of("Write what the assistant should do.")
        : prompt.Length > LongestPrompt ? Phrase.Count(LongestPrompt, $"The text is too long. At most 1 letter fits.", $"The text is too long. At most {MessageNumbers.Count(LongestPrompt):count} letters fit.")
        : prompt.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t')) ? Phrase.Of("The text has signs in it that can’t be sent.")
        // Behind the name of the program, a sign can begin an option or a command of the app, and a single word can be one.
        : !char.IsLetterOrDigit(prompt.Trim()[0]) || !prompt.Trim().Any(char.IsWhiteSpace) ? Phrase.Of("Begin with a word, and write a whole sentence.") : null;

    /// The program of the app, or why it can't be given a prompt.
    public static string ProgramOf(Provider app) => Checked(app, Apps.Cli(app));

    internal static string Checked(Provider app, string exe) => TakesPrompt(exe) ? exe
        : throw new GraftException(Phrase.Of($"{Path.GetFileName(exe)} is a script, which can’t be given a prompt safely. Install {Providers.Label(app)}’s command as a program."));

    /// What stands between quotation marks can still be read as a command by Windows' old command line.
    internal static bool TakesPrompt(string exe) => Path.GetExtension(exe).ToLowerInvariant() is not (".cmd" or ".bat");

    /// As antigravity.google/docs/cli/reference has it, seen on 1 January 2027. The others take the first word that is no option.
    internal static IReadOnlyList<string> Arguments(Provider app, string prompt) =>
        [.. AskFirst(app) ?? throw new ArgumentOutOfRangeException(nameof(app)), .. app == Provider.Antigravity ? new[] { "--prompt-interactive" } : [], prompt.Trim().ReplaceLineEndings("\n")];

    /// In signs that every terminal leaves alone.
    public static string Written(string prompt) => Mark + Convert.ToBase64String(Encoding.UTF8.GetBytes(prompt)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static string Read(string word)
    {
        try
        {
            if (word.Length < 2 || word[0] != Mark) throw new FormatException();
            var text = word[1..].Replace('-', '+').Replace('_', '/');
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(Convert.FromBase64String(text.PadRight((text.Length + 3) / 4 * 4, '=')));
        }
        catch (Exception e) when (e is FormatException or DecoderFallbackException) { throw new GraftException(Phrase.Of("The text for the assistant was damaged on its way, so nothing was started.")); }
    }

    /// In the terminal that the window opened.
    public static int Run(Account account, string word, AccountStarts starts)
    {
        var prompt = Read(word);
        if (WhyNot(account, prompt) is { } why) throw new GraftException(why);
        // Again, as another copy can have been chosen since.
        _ = ProgramOf(account.Provider);
        return Launcher.Run(account, Arguments(account.Provider, prompt), starts);
    }

    /// What is asked about a finding of the health check: its own words, and neither its accounts nor its file.
    public static string PromptFor(HealthFinding its, string home) =>
        Clean($"{Phrase.Of("OmniGraft’s health check found a problem on this Windows PC.")}\n\n{its.Title}. {its.Meaning} {its.Step?.Tell}".Trim(), home) + "\n\n"
            + $"{Phrase.Of("Find out why, tell me in plain words, and propose the smallest repair.")} {Rules}";

    /// <param name="onServer">It is missing on a server of the person and not here.</param>
    public static string PromptForMissing(Provider app, bool onServer)
    {
        var (name, program, maker) = (Apps.CliName(app), Apps.ProgramName(app), Commands.Maker(app));
        return onServer
            ? $"{Phrase.Of($"The command {name} of {program} is missing on a server of mine, or doesn’t work there.")} {ServerNote}\n\n{Phrase.Of($"Look whether it is there and only missing from the PATH. If it isn’t there, propose how to install it in the way that {maker} describes for that system.")} {Rules}"
            : $"{Phrase.Of($"The command {name} of {program} wasn’t found on this Windows PC.")}\n\n{Phrase.Of($"Look whether it is installed and only missing from the PATH. If it isn’t installed, propose this command of {maker}, which installs it:")}\n\n{Commands.InstallLine(app)}\n\n{Rules}";
    }

    public static string ServerNote => Phrase.Of("I reach the server with ssh. Ask me for its name, and use the ssh of this PC with my own settings. Don’t open, copy or change my ssh keys, and ask me before each command on the server.");
    private static string Rules => Phrase.Of("Ask me before you install, change or delete anything. Don’t open or show files with sign-ins, keys or passwords.");

    /// Without the name of the person in it, as Windows itself writes their folder, and without email addresses.
    internal static string Clean(string text, string home)
    {
        if (home.Length > 3) text = text.Replace(home.TrimEnd('\\'), "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        return Email().Replace(UserFolder().Replace(text, "%USERPROFILE%"), Phrase.Of("hidden email"));
    }

    /// Also that of another user, or the same one written in another way.
    [GeneratedRegex(@"[a-z]:[\\/]+users[\\/]+[^\\/""'’“”:;,\r\n]+(?=[\\/])|[a-z]:[\\/]+users[\\/]+[^\\/\s""'’“”:;,]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex UserFolder();
    [GeneratedRegex(@"[\w.+%-]+@[\w-]+(\.[\w-]+)+")] private static partial Regex Email();
}
