using OmniGraft.Core;

namespace OmniGraft.App;

/// Limits that the person guessed, figures of their own commands, and the file for monitoring systems.
internal sealed partial class MainModel
{
    private static readonly TimeSpan OwnFiguresEvery = TimeSpan.FromMinutes(10);
    private DateTimeOffset? ownRead;
    private bool readingOwn;
    private Dictionary<string, string> ownTexts = [];

    /// Called every few seconds. New rows get what is known, and every ten minutes all is read anew.
    public Task WatchOwnFiguresAsync()
    {
        ShowOwnFigures();
        return !ShowsList || readingOwn || ownRead is { } last && (now() - last).Duration() < OwnFiguresEvery ? Task.CompletedTask : ReadOwnFiguresAsync();
    }

    private void ShowOwnFigures()
    {
        foreach (var row in AllRows) row.OwnFigures = ownTexts.GetValueOrDefault(Figures.KeyOf(row.Account), "");
    }

    internal async Task ReadOwnFiguresAsync()
    {
        if (readingOwn) return;
        (readingOwn, ownRead) = (true, now());
        try
        {
            var texts = new Dictionary<string, string>();
            foreach (var its in await Task.Run(backend.LoadOwnFigures, quitting.Token))
            {
                if (AllRows.FirstOrDefault(r => Figures.KeyOf(r.Account) == its.Account) is not { } row) continue;
                var lines = new List<string>();
                // What the app itself says counts more than a guess.
                if (its.Guess is { } guess && !row.HasLimits)
                    try { lines.Add(await GuessTextAsync(row.Account, guess)); }
                    // The figures of the other accounts come all the same.
                    catch (Exception e) when (TokenCounting.IsUnreadable(e)) { lines.Add(Phrase.Of("Your guessed limit can’t be compared, as the tokens of this account couldn’t be counted.")); }
                if (its.Command.Length > 0) lines.AddRange(OwnWords(!backend.MayRun(its) ? new([], Phrase.Of("It doesn’t run until you allow it on this PC, under Own figures.")) : await backend.RunOwnFigureAsync(its, quitting.Token)));
                texts[its.Account] = string.Join(Environment.NewLine, lines);
            }
            ownTexts = texts;
            ShowOwnFigures();
        }
        // The window for them says what is wrong with the file.
        catch (Exception e) when (e is OperationCanceledException or GraftException || TokenCounting.IsUnreadable(e)) { }
        finally { readingOwn = false; }
    }

    internal static IReadOnlyList<string> OwnWords(FigureAnswer its) => its.Problem is { } problem ? [Phrase.Of($"Your own command: {problem}")]
        : [.. its.Figures.Select(f => Phrase.Of($"{f.Name}: {f.Value}, from your own command"))];

    private async Task<string> GuessTextAsync(Account account, GuessedLimit guess)
    {
        if ((await Task.Run(backend.LoadTokenChoices, quitting.Token)).Off) return Phrase.Of("Your guessed limit can’t be compared, as counting tokens is off.");
        var count = await backend.CountWhileListedAsync(account, () => AllRows.Any(r => Figures.KeyOf(r.Account) == Figures.KeyOf(account)), again: false, new Progress<double>(), quitting.Token);
        if (count is null) return "";
        var left = (long)Math.Floor(guess.LeftOf(count.Uses, now()) * 100);
        return Phrase.Of($"Guess: about {Numbers.Count(left)}% left of {Wording.Tokens(guess.Tokens)} tokens in {WindowText(guess.Hours)}. You set this limit, and only tokens on this PC count.");
    }

    public static string WindowText(int hours) => hours switch { 5 => Phrase.Of("5 hours"), 24 => Phrase.Of("24 hours"), 168 => Phrase.Of("7 days"), _ => Phrase.Of("30 days") };

    public async Task<OwnFigure> OwnFigureAsync(AccountRow row) => (await Task.Run(backend.LoadOwnFigures)).FirstOrDefault(f => f.Account == Figures.KeyOf(row.Account)) ?? new(Figures.KeyOf(row.Account), null, "", "");

    /// Runs only a command that the person was just asked about.
    public async Task<string?> SaveOwnFigureAsync(AccountRow row, GuessedLimit? guess, string command)
    {
        if (await TryAsync(() => { RefuseWhileErasing(row.Account); backend.SaveOwnFigure(row.Account, guess, command); }, Phrase.Of("Your own figures couldn’t be saved.")) is { } problem) return problem;
        while (readingOwn) await Task.Delay(50);
        await ReadOwnFiguresAsync();
        return null;
    }

    public Task<string> MetricsFolderAsync() => Task.Run(backend.LoadMetricsFolder);
    public Task<string?> SaveMetricsFolderAsync(string folder) => TryAsync(() => backend.SaveMetricsFolder(folder), Phrase.Of("The file for monitoring systems couldn’t be written."));
}
