using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>One choice of how much the log takes in.</summary>
internal sealed record LogChoice(LogDetail Value, string Text)
{
    public override string ToString() => Text;
}

/// The log for problems, and the health check beside it.
internal sealed partial class MainModel
{
    public HealthModel Health { get; private set; } = null!;

    public static IReadOnlyList<LogChoice> LogChoices =>
    [
        new(LogDetail.Off, Phrase.Of("Nothing", "what goes into the log")), new(LogDetail.Problems, Phrase.Of("Problems")), new(LogDetail.Actions, Phrase.Of("Problems and actions")), new(LogDetail.Everything, Phrase.Of("Also every usage check")),
    ];

    public LogDetail LogDetail { get => Settings.LogDetail; set => Choose(() => Settings.ChooseLog(value)); }

    internal void Log(LogEntry entry)
    {
        if (entry.Level > Settings.LogNow) return;
        // A log that fails must not make another problem.
        try { backend.Log(entry); }
        catch (Exception e) when (e is not OutOfMemoryException) { }
    }

    /// For the end of OmniGraft.
    internal void EndLog()
    {
        Log(new(LogEvent.Ended));
        try { backend.EndLog(); }
        catch (Exception e) when (e is not OutOfMemoryException) { }
    }

    /// Returns what is wrong, or nothing.
    public async Task<string> ShowLogFolderAsync()
    {
        try { await Task.Run(backend.ShowLogFolder); return ""; }
        catch (Exception e) when (e is not OutOfMemoryException) { return Problem.Describe(e, Phrase.Of("The log couldn’t be shown.")); }
    }

    internal const int LinesToShare = 20;
    public Task<IReadOnlyList<string>> LastOfLogAsync() => Task.Run(() => backend.LastOfLog(LinesToShare));
}
