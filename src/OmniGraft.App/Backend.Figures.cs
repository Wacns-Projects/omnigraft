using OmniGraft.Core;

namespace OmniGraft.App;

/// Figures that the person added, and the file for monitoring systems.
internal partial interface IBackend
{
    IReadOnlyList<OwnFigure> LoadOwnFigures();
    void SaveOwnFigure(Account account, GuessedLimit? guess, string command);
    /// Whether the person let this command run on this PC.
    bool MayRun(OwnFigure its);
    Task<FigureAnswer> RunOwnFigureAsync(OwnFigure its, CancellationToken cancel);
    /// "" while no file is written.
    string LoadMetricsFolder();
    void SaveMetricsFolder(string folder);
    void WriteMetrics();
}

internal sealed partial class LiveBackend
{
    private OwnFigures Own { get; } = new(AccountStore.DefaultRoot);
    private Metrics Metrics { get; } = new(AccountStore.DefaultRoot);
    public IReadOnlyList<OwnFigure> LoadOwnFigures() => Own.Load();
    public void SaveOwnFigure(Account account, GuessedLimit? guess, string command) => Own.Save(account, guess, command);
    public bool MayRun(OwnFigure its) => OwnFigures.MayRun(its);
    public Task<FigureAnswer> RunOwnFigureAsync(OwnFigure its, CancellationToken cancel) => Task.Run(() => OwnFigures.RunAsync(its, cancel), cancel);
    public string LoadMetricsFolder() => Metrics.Load();
    public void SaveMetricsFolder(string folder) => Metrics.Save(folder);
    public void WriteMetrics() => Metrics.Write();
}

/// Made up. No command runs and no file is written.
internal partial class DemoBackend
{
    private readonly Dictionary<string, OwnFigure> figures = new()
    {
        ["Kimi/default"] = new("", new(40_000_000, 7 * 24), "", ""),
        ["Claude/work"] = new("", null, @"powershell -File C:\Users\you\credits.ps1", "demo"),
    };
    public IReadOnlyList<OwnFigure> LoadOwnFigures() { lock (gate) return [.. accounts.Where(a => figures.ContainsKey(Id(a))).Select(a => figures[Id(a)] with { Account = Figures.KeyOf(a) })]; }
    public void SaveOwnFigure(Account account, GuessedLimit? guess, string command)
    {
        if (guess is null && command.Length == 0) figures.Remove(Id(account)); else figures[Id(account)] = new("", guess, command, "demo");
    }
    public bool MayRun(OwnFigure its) => true;
    public Task<FigureAnswer> RunOwnFigureAsync(OwnFigure its, CancellationToken cancel) => Task.FromResult(new FigureAnswer([new("Credits", "42 %"), new("Build minutes", "1310")], null));
    private string metrics = @"D:\Monitoring";
    public string LoadMetricsFolder() => metrics;
    public void SaveMetricsFolder(string folder) => metrics = folder;
    public void WriteMetrics() { }
}
