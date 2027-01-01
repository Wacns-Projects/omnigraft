using OmniGraft.Core;
using static Arguments;
using static Common;

/// <summary>Gives the agent of an account one prompt without a window and prints what it answers, for scripts and other programs.</summary>
internal static class AskCommand
{
    public const string Usage = "omnigraft ask <app> [<name>] [--text <text>] [--folder <folder>] [--edit] [--model <model>] [--thinking <level>] [--minutes <minutes>] [--json]";

    public static async Task<int> RunAsync(Input input, string? text, string? folder, int minutes, AgentRun.With? with = null)
    {
        // What a program hands over can have line breaks and quotation marks, which don't always survive as an argument.
        if (text is null && !Console.IsInputRedirected) throw new UsageError($"Say what the agent should do with --text, or hand it over on the input. Usage: {Usage}");
        text ??= await new StreamReader(Console.OpenStandardInput()).ReadToEndAsync();
        var (store, app) = (Store(), App(input.Words[0]));
        folder = Path.GetFullPath(folder ?? Environment.CurrentDirectory);
        var (account, _, why) = AccountCommands.WhomToRun(store, app, input.Words[1..], folder);
        // Not on the output, which a script reads.
        if (why is not null) Console.Error.WriteLine(why);
        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
        AgentAnswer answer;
        try { answer = await AgentRun.RunAsync(account, text, folder, input.Has("--edit"), new(store.Root), TimeSpan.FromMinutes(minutes), stop.Token, with: with); }
        catch (OperationCanceledException) { throw new GraftException("Stopped."); }
        if (input.Has("--json")) WriteJson(new { done = answer.Done, text = answer.Text, session = answer.Session, seconds = Math.Round(answer.Took.TotalSeconds, 1) });
        else (answer.Done ? Console.Out : Console.Error).WriteLine(answer.Text);
        return answer.Done ? 0 : 1;
    }
}
