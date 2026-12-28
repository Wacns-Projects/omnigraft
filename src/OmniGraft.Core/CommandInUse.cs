using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>Whether a program that runs is the command of Kimi or Grok. The file it was started from decides, as others have programs of the same names. The name only says which ones are looked at.</summary>
internal static partial class CommandInUse
{
    /// WinGet keeps the name of the file it downloaded, such as grok-1.0.116-windows-x86_64. The installer of Grok puts the same program there as agent and gork too.
    [GeneratedRegex("^kimi([-_.].*)?$", RegexOptions.IgnoreCase)] private static partial Regex NameOfKimi();
    [GeneratedRegex("^(grok([-_.].*)?|agent|gork)$", RegexOptions.IgnoreCase)] private static partial Regex NameOfGrok();

    /// The app that has a command of this name, whoever made this one.
    public static Provider? Named(string name) => NameOfKimi().IsMatch(name) ? Provider.Kimi : NameOfGrok().IsMatch(name) ? Provider.Grok : null;

    /// Null when Windows doesn't say the file, which is "" then.
    public static bool? IsOf(Provider app, string file) => file.Length == 0 ? null : IsOf(app, file, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Launcher.ChosenHome("GROK_HOME"));

    /// Wherever a copy of it can be, also where Commands doesn't look, such as in the folder of an account.
    internal static bool IsOf(Provider app, string file, string home, string? chosenHome)
    {
        try
        {
            if (KimiGrok.IsOfficial(app, file, home, chosenHome)) return true;
            var real = Files.Real(file);
            if (app == Provider.Kimi) return real.Contains(@"\MoonshotAI.KimiCodeCLI_", StringComparison.OrdinalIgnoreCase);
            if (real.Contains(@"\@xai-official", StringComparison.OrdinalIgnoreCase)) return true;
            // Its installer puts both there. Another project's grok stands alone, and an agent of others has no grok beside it.
            var folder = Path.GetDirectoryName(file)!;
            return Path.GetFileName(folder).Equals("bin", StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(folder, "grok.exe")) && KimiGrok.IsOfficial(app, Path.Combine(folder, "grok.exe"), home, Path.GetDirectoryName(folder));
        }
        // Then it is safer to take it for one.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
    }

    /// Why its update has to wait, or null: it goes on beside an open session, and that of Grok only asks to close all. The other commands have only the question that says to close them.
    public static string? Why(CommandCopy copy, IProgramTable programs) => Why(copy, programs, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Launcher.ChosenHome("GROK_HOME"));

    internal static string? Why(CommandCopy copy, IProgramTable programs, string home, string? chosenHome)
    {
        var app = copy.App;
        if (app is not (Provider.Kimi or Provider.Grok)) return null;
        var (all, title) = (programs.All(), app == Provider.Kimi ? "Kimi Code" : "Grok Build");
        if (all.Count == 0) return Phrase.Of($"Windows doesn’t say which programs run, so OmniGraft can’t tell whether {title} is open. Nothing was updated. If you know that it isn’t open, run this in PowerShell: {copy.UpdateLine}");
        var (unclear, hasLeader) = ((string?)null, false);
        foreach (var program in all)
        {
            bool? isIt = false;
            // Only Kimi from npm runs in Node. Grok from there starts a program of its own.
            if (program.Name.ToLowerInvariant() is "node" or "bun") isIt = app != Provider.Kimi || programs.CommandOf(program) is not { } its ? false : its.App is { } known ? known == app : null;
            else if (Named(program.Name) == app && programs.FileOf(program.Id) is { } file) isIt = file.Length == 0 ? null : IsOf(app, file, home, chosenHome);
            if (isIt is null) unclear ??= program.Name;
            else if (isIt == true && app == Provider.Grok && IsLeader(programs.WordsOf(program.Id))) hasLeader = true;
            else if (isIt == true) return Phrase.Of(app == Provider.Kimi ? "Kimi Code is open, such as in a terminal or as Kimi’s web page. Close it first, then update it."
                : "Grok Build is open, such as in a terminal. Close it first, then update it.");
        }
        if (unclear is not null)
            return Phrase.Of($"A program called {unclear} runs as administrator or for somebody else, and Windows doesn’t say whether it is {title}. Nothing was updated. Close it first, or, if it is something else, run this in PowerShell: {copy.UpdateLine}");
        // Its own update tells the server to start anew. WinGet takes the old file away first, fails at one in use and leaves no command behind.
        return hasLeader && copy.Source != CommandSource.Maker
            ? Phrase.Of("Grok Build still runs in the background. Run this in a terminal first: grok leader kill. For an account that you added, use a terminal of that account. Then update it.") : null;
    }

    /// Grok's server for several sessions, which can stay without one. Each session has a program of its own beside it.
    internal static bool IsLeader(string[]? words) => words is [_, "agent", "leader", ..];
}
