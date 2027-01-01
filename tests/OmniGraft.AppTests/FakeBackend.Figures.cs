using OmniGraft.Core;

namespace OmniGraft.AppTests;

internal sealed partial class FakeBackend
{
    public List<OwnFigure> OwnList { get; } = [];
    public FigureAnswer OwnAnswer { get; set; } = new([new("Credits", "42 %")], null);
    public List<string> OwnRuns { get; } = [];
    public string MetricsFolder { get; set; } = "";
    public Exception? MetricsProblem { get; set; }
    public int MetricsWritten { get; private set; }
    public IReadOnlyList<OwnFigure> LoadOwnFigures() => [.. OwnList];
    public void SaveOwnFigure(Account account, GuessedLimit? guess, string command)
    {
        OwnList.RemoveAll(f => f.Account == OmniGraft.Core.Figures.KeyOf(account));
        if (guess is not null || command.Length > 0) OwnList.Add(new(OmniGraft.Core.Figures.KeyOf(account), guess, command, ""));
    }
    public bool Allows { get; set; } = true;
    public bool MayRun(OwnFigure its) => Allows;
    public Task<FigureAnswer> RunOwnFigureAsync(OwnFigure its, CancellationToken cancel) { OwnRuns.Add(its.Command); return Task.FromResult(OwnAnswer); }
    public string LoadMetricsFolder() => MetricsFolder;
    public void SaveMetricsFolder(string folder) { if (MetricsProblem is { } e) throw e; MetricsFolder = folder; }
    public void WriteMetrics() => MetricsWritten++;
}
