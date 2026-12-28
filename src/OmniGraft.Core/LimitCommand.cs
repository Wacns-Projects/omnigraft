using System.Diagnostics;
using System.Globalization;

namespace OmniGraft.Core;

/// <summary>What happened to a limit, for a program of the person's own. Kind is one of the words below.</summary>
public sealed record LimitEvent(string Kind, Provider App, string Account)
{
    public const string Low = "low", UsedUp = "used-up", Back = "back", TooFast = "too-fast", MuchLeft = "much-left", ResetExpires = "reset-expires", EarlyReset = "early-reset", WorthChange = "worth-change", Test = "test";

    /// As the service calls it.
    public string Limit { get; init; } = "";
    /// In percent.
    public double? Left { get; init; }
    public DateTimeOffset? Resets { get; init; }
    public DateTimeOffset? Expires { get; init; }
}

/// <summary>Starts the program the person chose for limit events. It is started directly, without a shell, and what happened is told only in
/// environment variables.</summary>
public static class LimitCommand
{
    private static readonly TimeSpan WaitsFor = TimeSpan.FromMinutes(1);

    /// Why this program can't be used, or null. Windows hands a batch file to its command prompt, so only a real program is taken.
    public static string? Problem(string program) => Unusable(program) ?? (File.Exists(program) ? null : Missing);

    public static string Missing => Phrase.Of("This program isn’t there.");

    /// Only from the path itself, without looking for the program.
    public static string? Unusable(string program) =>
        program.Length == 0 ? Phrase.Of("Choose a program first.")
        : !Path.IsPathFullyQualified(program) ? Phrase.Of("Give the whole path of the program, such as C:\\Tools\\notify.exe.")
        : !Path.GetExtension(program).Equals(".exe", StringComparison.OrdinalIgnoreCase) ? Phrase.Of("Choose a program that ends in .exe. For a script, choose the program that runs it, such as powershell.exe, and name the script below.") : null;

    /// Arguments has one on each line, which are handed over as they are.
    public static ProcessStartInfo Start(string program, string arguments, LimitEvent what)
    {
        var start = new ProcessStartInfo(program, arguments.Split('\n').Select(a => a.TrimEnd('\r')).Where(a => a.Length > 0))
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        };
        foreach (var (name, value) in Variables(what))
            if (value.Length > 0) start.Environment[name] = value; else start.Environment.Remove(name);
        return start;
    }

    internal static IReadOnlyDictionary<string, string> Variables(LimitEvent what) => new Dictionary<string, string>
    {
        ["OMNIGRAFT_EVENT"] = Plain(what.Kind),
        ["OMNIGRAFT_APP"] = Providers.Key(what.App),
        ["OMNIGRAFT_ACCOUNT"] = Plain(what.Account),
        ["OMNIGRAFT_LIMIT"] = Plain(what.Limit),
        ["OMNIGRAFT_LEFT"] = what.Left is { } left ? Math.Floor(Math.Clamp(left, 0, 100)).ToString(CultureInfo.InvariantCulture) : "",
        ["OMNIGRAFT_RESETS"] = Time(what.Resets),
        ["OMNIGRAFT_EXPIRES"] = Time(what.Expires),
    };

    private static string Time(DateTimeOffset? time) => time?.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture) ?? "";

    /// A script may put a value into a command without quotes, so nothing that means something to a shell stays in it, and it can't begin like an option.
    private static string Plain(string text) =>
        new string(text.Select(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.' or ':' or '+' or '@' ? c : '_').ToArray()).Trim().TrimStart('-');

    /// The code it ended with. Null when it still runs after a minute, and then it goes on by itself.
    public static async Task<int?> RunAsync(string program, string arguments, LimitEvent what, CancellationToken cancel, TimeSpan? wait = null)
    {
        if (Problem(program) is { } problem) throw new GraftException(problem);
        using var process = Process.Start(Start(program, arguments, what)) ?? throw new GraftException(Phrase.Of("The program didn’t start."));
        try
        {
            await process.WaitForExitAsync(cancel).WaitAsync(wait ?? WaitsFor, cancel);
            return process.ExitCode;
        }
        catch (TimeoutException) { return null; }
    }
}
