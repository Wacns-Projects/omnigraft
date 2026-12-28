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
}
