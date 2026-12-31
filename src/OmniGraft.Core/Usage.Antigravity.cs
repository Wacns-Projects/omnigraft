using System.Text.Json;

namespace OmniGraft.Core;

public static partial class Usage
{
    private static async Task<UsageReport> ReadAntigravityAsync(Account account, Action take, CancellationToken cancel)
    {
        var start = AntigravityStart(account, Apps.Cli(Provider.Antigravity));
        // Links the person's folders before agy can make its own in their place.
        Launcher.Prepare(account);
        AntigravityWork.RefuseIfAny(AntigravityData(start));
        return await AskAntigravityAsync(start, CommandTimeout, take, cancel);
    }

    /// Where the command that is about to start keeps its conversations.
    internal static string AntigravityData(System.Diagnostics.ProcessStartInfo start) => Path.Combine(start.Environment["USERPROFILE"] ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".gemini");

    // "/usage" must reach agy exactly as written: a shell such as Git Bash turns it into a file path,
    // and agy would then spend quota answering it as a question.
    internal static System.Diagnostics.ProcessStartInfo AntigravityStart(Account account, string exe)
    {
        var start = CommandStart(account, exe, ["-p", "/usage", "--output-format", "json", "--print-timeout", "20s"]);
        start.Environment["AGY_CLI_DISABLE_AUTO_UPDATE"] = "true";
        return start;
    }

    // Programs that answered /usage as a question, which spends quota. They aren't asked again until they are updated.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(string Exe, DateTime Saved), bool> TooOld = new();

    internal static async Task<UsageReport> AskAntigravityAsync(System.Diagnostics.ProcessStartInfo start,
        TimeSpan timeout, Action take, CancellationToken cancel)
    {
        var program = (start.FileName, File.GetLastWriteTimeUtc(start.FileName));
        if (TooOld.ContainsKey(program)) throw CannotReport();
        take();
        var asksToSignIn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var output = await WithCommandAsync<string?>(start, timeout, "Antigravity", async (process, stop) =>
        {
            process.StandardInput.Close();
            var answer = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
            // Then it has nothing left to save, so it needn't be waited for.
            return await Task.WhenAny(answer, asksToSignIn.Task).WaitAsync(stop) == answer ? await answer : null;
        }, cancel, listen: errors => WaitForSignInAsync(errors, asksToSignIn),
            // When it can't renew its sign-in, such as without internet, agy opens the browser to sign in anew. Nobody asked for that here.
            alone: !OneProgram.IsStarter(start.FileName));
        if (output is null)
            throw new GraftException(Phrase.Of("Antigravity couldn't use its saved sign-in. Check the internet connection. If that works, open this account and sign in again."));
        if (AnsweredAsQuestion(output)) TooOld[program] = true;
        return ParseAntigravity(output);
    }

    /// What it says may hold the address to sign in, so it is dropped, but read to the end: a full pipe would stop the command.
    private static async Task WaitForSignInAsync(StreamReader errors, TaskCompletionSource asksToSignIn)
    {
        try
        {
            while (await errors.ReadLineAsync() is { } line)
                if (line.StartsWith("Authentication required", StringComparison.OrdinalIgnoreCase)) asksToSignIn.TrySetResult();
        }
        // The command has been ended.
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { }
    }

    private static bool AnsweredAsQuestion(string output) =>
        JsonFields.Parse(output) is { } answer && answer.Field("status").Text() == "SUCCESS"
        && answer.Field("command").Field("name").Text() != "usage";

    private static GraftException CannotReport() =>
        new(Phrase.Of("This version of the Antigravity command can't report usage. Update it, then try again."));

    internal static UsageReport ParseAntigravity(string output)
    {
        if (JsonFields.Parse(output) is not { } answer || answer.Field("status").Text() != "SUCCESS")
            throw BlockedAccounts.Find(Provider.Antigravity, output) ?? new GraftException(Phrase.Of("Antigravity couldn't report usage. Check that this account is signed in."));
        if (AnsweredAsQuestion(output)) throw CannotReport();

        var (limits, unread) = (new List<Limit>(), new List<string>());
        foreach (var group in answer.Field("command").Field("data").Field("groups").Items())
        foreach (var bucket in group.Field("buckets").Items())
        {
            var name = AntigravityName(group.Field("name").Text(), bucket.Field("window").Text());
            if (bucket.Field("remaining_fraction").Number() is { } left)
                limits.Add(new(name,
                    Math.Clamp(left * 100, 0, 100), bucket.Field("reset_time").Date(), bucket.Field("window").Text() switch
                    {
                        "5h" => TimeSpan.FromHours(5), "weekly" => TimeSpan.FromDays(7), _ => null,
                    }) { Covers = group.Field("name").Text() });
            else if (bucket.ValueKind == JsonValueKind.Object && bucket.Field("disabled") is not { ValueKind: JsonValueKind.True }) unread.Add(name);
        }
        return limits.Count > 0 ? new(limits) { Unread = unread } : throw new GraftException(Phrase.Of("Antigravity didn't report any limits for this account."));
    }

    private static string AntigravityName(string? group, string? window)
    {
        window = window switch { "5h" => "5-hour", null => "usage", _ => window };
        if (group is null) return char.ToUpperInvariant(window[0]) + window[1..];
        if (group.EndsWith(" models", StringComparison.OrdinalIgnoreCase)) group = group[..^7];
        return $"{group} {window}";
    }
}
