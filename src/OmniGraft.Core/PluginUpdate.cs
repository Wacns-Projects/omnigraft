using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>Updates a plugin of an account with the app's own command. As on code.claude.com/docs/en/plugins/cli-reference and in the user guide of github.com/xai-org/grok-build, seen on 1 January 2027.
/// Codex, Kimi and Antigravity have no command for it.</summary>
public static class PluginUpdate
{
    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(3);

    public static bool Can(Account account, Tool tool) => tool.Kind == ToolKind.Plugin && ToolShelf.CanChange(account) && Commands(account.Provider, tool).Count > 0;

    /// None where there is no command, or where the name could be read as something else on a command line.
    internal static IReadOnlyList<IReadOnlyList<string>> Commands(Provider app, Tool tool) => app switch
    {
        // The list of the marketplace first, as the plugin is compared with that. Without the scope it would depend on the folder.
        Provider.Claude when IsName(tool.Name) && IsName(tool.What) => [["plugin", "marketplace", "update", tool.What], ["plugin", "update", $"{tool.Name}@{tool.What}", "--scope", "user"]],
        // Its settings can have user/a1b2c3/name, and its command takes the name.
        Provider.Grok when tool.What.Length == 0 && tool.Name.Split('/')[^1] is var name && IsName(name) => [["plugin", "update", name]],
        _ => [],
    };
    private static bool IsName(string name) => Regex.IsMatch(name, @"^[A-Za-z0-9][A-Za-z0-9._-]{0,99}\z");

    /// Hands back the last line that the command said.
    public static async Task<string> RunAsync(Account account, Tool tool, AccountStarts starts, CancellationToken cancel = default)
    {
        if (!Can(account, tool)) throw new GraftException(Phrase.Of("This can only be changed in the app itself."));
        Internet.Require();
        var exe = Apps.Cli(account.Provider);
        Launcher.Prepare(account);
        using var login = LoginUse.Share(account);
        var said = "";
        foreach (var words in Commands(account.Provider, tool))
        {
            var start = Launcher.StartInfo(LocalProxy.With(Launcher.CliPlan(account, exe, words), account, starts));
            start.WorkingDirectory = account.HomeDir!;
            said = await AskAsync(start, Providers.Label(account.Provider), Patience, cancel);
        }
        return said;
    }

    internal static async Task<string> AskAsync(ProcessStartInfo start, string label, TimeSpan patience, CancellationToken cancel)
    {
        (start.CreateNoWindow, start.UseShellExecute) = (true, false);
        start.RedirectStandardInput = start.RedirectStandardOutput = start.RedirectStandardError = true;
        start.StandardOutputEncoding = start.StandardErrorEncoding = new UTF8Encoding(false);
        start.Environment[RunningCommands.Mark] = "1";
        start.Environment["NO_COLOR"] = "1";
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(patience);
        Process process;
        try { process = Process.Start(start) ?? throw new GraftException(Phrase.Of($"The {label} command didn't start.")); }
        catch (Win32Exception e) { throw new GraftException(Phrase.Of($"{Path.GetFileName(start.FileName)} didn't start: {Files.Reason(e)}")); }
        using (process)
        using (OneProgram.EndsWithUs(process))
            try
            {
                var (output, errors) = (AgentRun.ReadAsync(process.StandardOutput), AgentRun.ReadAsync(process.StandardError));
                // A question gets no answer, as only the person may give it.
                process.StandardInput.Close();
                await process.WaitForExitAsync(limit.Token);
                var (said, wrong) = (AgentRun.LastLine(await output.WaitAsync(TimeSpan.FromSeconds(10), limit.Token)), AgentRun.LastLine(await errors.WaitAsync(TimeSpan.FromSeconds(10), limit.Token)));
                if (process.ExitCode != 0) throw new GraftException(Phrase.Of($"{label} couldn’t update it. Try it in a terminal of this account.") + ((wrong.Length > 0 ? wrong : said) is { Length: > 0 } why ? " " + Phrase.Of($"It said: {why}") : ""));
                return said;
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { throw new GraftException(Phrase.Of($"{label} wasn’t done in the time it had, and was stopped.")); }
            catch (TimeoutException) { throw new GraftException(Phrase.Of($"{label} ended, but something it started keeps running.")); }
            finally
            {
                try { process.Kill(entireProcessTree: true); }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException or AggregateException) { }
            }
    }
}
