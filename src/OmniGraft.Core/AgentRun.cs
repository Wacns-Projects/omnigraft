using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>What came of a prompt. Session is the ID of its conversation, as far as the app tells it.</summary>
public sealed record AgentAnswer(bool Done, string Text, string? Session, TimeSpan Took);

/// <summary>Gives an agent one prompt without a window and takes its answer, with the app's own command and its official way for scripts. Nobody can be asked for a permission meanwhile,
/// so without MayChange only reading is allowed. As on code.claude.com/docs/en/headless, antigravity.google/docs/cli/headless, moonshotai.github.io/kimi-code and in the help of codex and grok, seen on 1 January 2027.</summary>
public static class AgentRun
{
    public const int LongestPrompt = 20_000;
    private const int LongestAnswer = 4_000_000;

    /// Why this can't be asked so, or null.
    public static string? WhyNot(Account account, string prompt, bool mayChange) =>
        account.LimitsOnly ? Phrase.Of("This account is only for its limits.")
        : prompt.Trim().Length == 0 ? Phrase.Of("Write what the agent should do.")
        : prompt.Length > LongestPrompt ? Phrase.Count(LongestPrompt, $"The text is too long. At most 1 letter fits.", $"The text is too long. At most {MessageNumbers.Count(LongestPrompt):count} letters fit.")
        : prompt.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t')) ? Phrase.Of("The text has signs in it that can’t be sent.")
        : IsCommand(prompt) ? Phrase.Of("A text that begins with “/” is a command of the app and not a prompt. Begin with a word.")
        // Its command for scripts allows everything, and refuses to be told to only read.
        : account.Provider == Provider.Kimi && !mayChange ? Phrase.Of("Without a window Kimi changes files and runs commands without asking, and can’t be told to only read. Allow changes, or choose another app.") : null;

    private static bool IsCommand(string prompt) => prompt.TrimStart().StartsWith('/');
    /// The others have to be given it with their start.
    internal static bool ReadsPrompt(Provider app) => app is Provider.Claude or Provider.ChatGpt;

    /// The model and how much it thinks, where the command has options for them.
    public sealed record With(string Model = "", string Thinking = "");
    private static bool IsName(string name) => name.Length is > 0 and <= 200 && char.IsAsciiLetterOrDigit(name[0]) && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or '/' or ':' or '[' or ']');
    public static bool HasModel(Provider app) => app != Provider.Antigravity;
    public static bool HasThinking(Provider app) => app is Provider.Claude or Provider.ChatGpt or Provider.Grok;

    internal static IReadOnlyList<string> Arguments(Provider app, string prompt, bool mayChange, With? with = null)
    {
        var all = Arguments(app, prompt, mayChange);
        if (with is null) return all;
        if (with.Model.Length > 0 && !IsName(with.Model) || with.Thinking.Length > 0 && !IsName(with.Thinking)) throw new GraftException(Phrase.Of("The name of the model has signs in it that can’t be sent."));
        var more = new List<string>();
        if (with.Model.Length > 0 && HasModel(app)) more.AddRange(["--model", with.Model]);
        if (with.Thinking.Length > 0 && HasThinking(app)) more.AddRange(app == Provider.ChatGpt ? ["--config", $"model_reasoning_effort={with.Thinking}"] : ["--effort", with.Thinking]);
        // After “exec” for Codex, whose last word says where the prompt is.
        return app == Provider.ChatGpt ? [all[0], .. more, .. all.Skip(1)] : [.. more, .. all];
    }

    private static IReadOnlyList<string> Arguments(Provider app, string prompt, bool mayChange) => app switch
    {
        // What would need a permission is refused then, as nobody is there to give it. What the person allowed for good, or the folder brings along, counts without a question, so only what reads is there at all.
        Provider.Claude => ["--print", "--output-format", "json", "--permission-mode", .. mayChange ? new[] { "acceptEdits" } : ["default", "--tools", "Read,Glob,Grep", "--strict-mcp-config", "--setting-sources", "user"]],
        Provider.ChatGpt => ["exec", "--json", "--skip-git-repo-check", "--sandbox", mayChange ? "workspace-write" : "read-only", "-"],
        // An empty mode would let it choose one that asks less.
        Provider.Antigravity => ["--print", prompt, "--output-format", "json", "--disable-slash-commands", "--settings",
            mayChange ? """{"agentMode":"accept-edits","toolPermission":"request-review"}""" : """{"agentMode":"plan","toolPermission":"request-review"}"""],
        Provider.Kimi => ["--prompt", prompt, "--output-format", "stream-json"],
        Provider.Grok => ["--single", prompt, "--output-format", "plain", "--permission-mode", mayChange ? "acceptEdits" : "plan"],
        _ => throw new ArgumentOutOfRangeException(nameof(app)),
    };

    /// <param name="starts">The service of the account goes along with it.</param>
    public static async Task<AgentAnswer> RunAsync(Account account, string prompt, string folder, bool mayChange, AccountStarts starts, TimeSpan timeout, CancellationToken cancel, string? service = null, With? with = null)
    {
        account.RefuseIfOnlyRead();
        if (Environment.GetEnvironmentVariable(McpControl.Asked) is { Length: > 0 }) throw new GraftException(Phrase.Of("An agent that was asked by OmniGraft can’t ask others."));
        if (WhyNot(account, prompt, mayChange) is { } why) throw new GraftException(why);
        if (StartFolder.Problem(folder) is { } wrong) throw new GraftException(wrong);
        var exe = Apps.Cli(account.Provider);
        // What stands between quotation marks there can still be read as a command by Windows' old command line.
        if (!ReadsPrompt(account.Provider) && !ToolHelp.TakesPrompt(exe))
            throw new GraftException(Phrase.Of($"{Path.GetFileName(exe)} is a script, which can’t be given a prompt safely. Install {Providers.Label(account.Provider)}’s command as a program."));
        var store = new AccountStore(AccountStore.DefaultRoot);
        Launcher.Prepare(account, store);
        ChatShares.BeforeOpening(store, account);
        SetupShare.BeforeOpening(store, account);
        using var login = LoginUse.Share(account);
        var start = Launcher.StartInfo(LocalProxy.With(Launcher.TerminalPlan(account, exe, Arguments(account.Provider, prompt, mayChange, with), starts, _ => { }, service, folder), account, starts));
        store.RefuseToOpen(account);
        start.WorkingDirectory = folder;
        start.Environment[McpControl.Asked] = "1";
        return await AskAsync(start, account.Provider, prompt, timeout, cancel);
    }

    internal static async Task<AgentAnswer> AskAsync(ProcessStartInfo start, Provider app, string prompt, TimeSpan timeout, CancellationToken cancel)
    {
        (start.CreateNoWindow, start.UseShellExecute) = (true, false);
        start.RedirectStandardInput = start.RedirectStandardOutput = start.RedirectStandardError = true;
        start.StandardInputEncoding = start.StandardOutputEncoding = start.StandardErrorEncoding = new UTF8Encoding(false);
        var label = Providers.Label(app);
        var took = Stopwatch.StartNew();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(timeout);
        Process process;
        try { process = Process.Start(start) ?? throw new GraftException(Phrase.Of($"The {label} command didn't start.")); }
        catch (Win32Exception e) { throw new GraftException(Phrase.Of($"{Path.GetFileName(start.FileName)} didn't start: {Files.Reason(e)}")); }
        using (process)
        // A crash or a closed terminal ends it too, or it would work on with nobody to stop it.
        using (OneProgram.EndsWithUs(process))
            try
            {
                var (output, errors) = (ReadAsync(process.StandardOutput), ReadAsync(process.StandardError));
                try
                {
                    if (ReadsPrompt(app)) await process.StandardInput.WriteAsync(prompt.AsMemory(), limit.Token);
                    process.StandardInput.Close();
                }
                // It ended before it read all, and says why.
                catch (IOException) { }
                await process.WaitForExitAsync(limit.Token);
                // Something that it left running can hold the output open.
                var text = await output.WaitAsync(TimeSpan.FromSeconds(10), limit.Token);
                var (said, session, failed) = Read(app, text);
                if (said.Length == 0) (said, failed) = (LastLine(errors.IsCompletedSuccessfully ? errors.Result : "") is { Length: > 0 } last ? last : Phrase.Of($"{label} gave no answer. Check in a terminal that this account is signed in."), true);
                return new(!failed && process.ExitCode == 0, said, session, took.Elapsed);
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { throw new GraftException(Phrase.Of($"{label} wasn’t done in the time it had, and was stopped.")); }
            catch (TimeoutException) { throw new GraftException(Phrase.Of($"{label} ended, but something it started keeps running.")); }
            finally
            {
                try { process.Kill(entireProcessTree: true); }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException or AggregateException) { }
            }
    }

    internal static async Task<string> ReadAsync(StreamReader from)
    {
        var (all, part) = (new StringBuilder(), new char[16_384]);
        while (await from.ReadAsync(part) is > 0 and var count) if (all.Length < LongestAnswer) all.Append(part, 0, count);
        return all.ToString();
    }

    internal static string LastLine(string text)
    {
        var line = string.Concat((text.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0) ?? "").Where(c => !char.IsControl(c)));
        return line.Length > 500 ? line[..500] : line;
    }

    /// What the app answered, whatever else it printed. Anything unknown is left out.
    internal static (string Text, string? Session, bool Failed) Read(Provider app, string output)
    {
        if (app == Provider.Grok) return (output.Trim(), null, false);
        var (text, session, failed) = ("", (string?)null, false);
        foreach (var line in Objects(app, output))
            switch (app)
            {
                case Provider.Claude:
                    // With all its messages, only the last one is the answer.
                    if (line.Field("type").Text() is not (null or "result")) break;
                    (text, session, failed) = (line.Field("result").Text() ?? text, line.Field("session_id").Text() ?? session, line.Field("is_error") is { ValueKind: JsonValueKind.True });
                    break;
                case Provider.Antigravity:
                    failed = line.Field("status").Text() is not "SUCCESS";
                    (text, session) = (line.Field("response").Text() is { Length: > 0 } said ? said : line.Field("error").Text() ?? text, line.Field("conversation_id").Text() ?? session);
                    break;
                case Provider.ChatGpt:
                    session = line.Field("thread_id").Text() ?? session;
                    if (line.Field("type").Text() is "turn.failed") (text, failed) = (line.Field("error").Field("message").Text() ?? text, true);
                    else if (line.Field("item").Field("type").Text() is "agent_message") text = line.Field("item").Field("text").Text() ?? text;
                    break;
                case Provider.Kimi:
                    session = line.Field("session_id").Text() ?? session;
                    if (line.Field("role").Text() is "assistant" && line.Field("tool_calls") is null && line.Field("content").Text() is { Length: > 0 } last) text = last;
                    break;
            }
        return (text.Trim(), session is not null && ChatResume.IsIdOf(app, session) ? session : null, failed);
    }

    /// One in all, or one on each line.
    private static IEnumerable<JsonElement> Objects(Provider app, string output)
    {
        foreach (var part in app is Provider.Claude or Provider.Antigravity ? [output] : output.Split('\n'))
        {
            // Claude Code gives a list of all its messages when it is told to say more.
            if (part.IndexOf(app == Provider.Claude && part.TrimStart().StartsWith('[') ? '[' : '{') is not (>= 0 and var at)) continue;
            JsonElement its;
            try { using var read = JsonDocument.Parse(part[at..]); its = read.RootElement.Clone(); }
            catch (JsonException) { continue; }
            if (its.ValueKind == JsonValueKind.Object) yield return its;
            else if (its.ValueKind == JsonValueKind.Array) foreach (var one in its.EnumerateArray().Where(o => o.ValueKind == JsonValueKind.Object)) yield return one;
        }
    }
}
