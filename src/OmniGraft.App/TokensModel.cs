using System.Windows;
using OmniGraft.Core;

namespace OmniGraft.App;

internal enum Period { Today, Week, Month, All }
internal enum SplitBy { Account, Model, Project, Chat }

/// <summary>One column of the chart. Height is a part of the highest, from 0 to 1.</summary>
internal sealed record TokenBar(string Spoken, double Height)
{
    public GridLength Above => new(1 - Height, GridUnitType.Star);
    public GridLength Filled => new(Height, GridUnitType.Star);
    public override string ToString() => Spoken;
}

/// <summary>One line of the list. Share is a percentage of the first line.</summary>
internal sealed record TokenLine(string Name, string Detail, string Tokens, string Price, double Share)
{
    public string PriceText => Price.Length > 0 ? Price : "-";
    public override string ToString() => $"{Name}, {Tokens} tokens, {(Price.Length > 0 ? Price : "no known price")}";
}

/// <summary>The tokens window: what was used in a period, over time and split up. Used from the UI thread only.</summary>
internal sealed class TokensModel : Observable
{
    internal const int MostLines = 50;
    private const string Every = "";

    private sealed record View(string Total, string Change, string Price, string PriceNote, string Reused, string ReusedNote, string Parts,
        IReadOnlyList<TokenBar> Bars, string From, string To, string Highest, IReadOnlyList<TokenLine> Lines, string More);
    private static readonly View Nothing = new("", "", "", "", "", "", "", [], "", "", "", [], "");

    private readonly IBackend backend;
    private readonly IReadOnlyList<Account> accounts;
    private readonly Func<DateTimeOffset> now;
    private readonly CancellationTokenSource closed;
    private readonly Dictionary<Account, IReadOnlyList<TokenUse>> counted = [];
    private View view = Nothing;
    private Period period = Period.Month;
    private SplitBy split;
    private string account = Every, state = "", problem = "";
    private bool byPrice = true, counting;
    private int asked;

    public TokensModel(IBackend backend, IReadOnlyList<Account> accounts, Func<DateTimeOffset> now, CancellationToken quitting)
    {
        (this.backend, this.now) = (backend, now);
        this.accounts = accounts.Where(a => TokenLog.Supports(a.Provider)).ToList();
        closed = CancellationTokenSource.CreateLinkedTokenSource(quitting);
        LeavesOutAntigravity = accounts.Any(a => !TokenLog.Supports(a.Provider));
    }

    public Period Period { get => period; set { Set(ref period, value); _ = ShowAsync(); } }
    public SplitBy Split { get => split; set { Set(ref split, value); _ = ShowAsync(); } }
    /// Whether the chart and the order of the list follow the price instead of the number of tokens.
    public bool ByPrice { get => byPrice; set { Set(ref byPrice, value); _ = ShowAsync(); } }
    /// A list that is being filled hands back null.
    public string? Account { get => account; set { if (value is null) return; Set(ref account, value); _ = ShowAsync(); } }
    public IReadOnlyList<KeyValuePair<string, string>> AccountChoices =>
        [new(Every, "All accounts"), .. accounts.Select(a => new KeyValuePair<string, string>(Key(a), Title(a)))];

    public string Total => view.Total;
    public string Change => view.Change;
    public string Price => view.Price;
    public string PriceNote => view.PriceNote;
    public string Reused => view.Reused;
    public string ReusedNote => view.ReusedNote;
    public string Parts => view.Parts;
    public IReadOnlyList<TokenBar> Bars => view.Bars;
    public string From => view.From;
    public string To => view.To;
    public string Highest => view.Highest;
    public IReadOnlyList<TokenLine> Lines => view.Lines;
    public string More => view.More;
    public string ChartName => byPrice ? "Estimated API price over time" : "Tokens over time";
    public bool HasUse => view.Lines.Count > 0;
    public bool IsEmpty => !counting && !HasUse && problem.Length == 0;

    /// What is being counted, or when that was last done.
    public string State { get => state; private set => Set(ref state, value); }
    public string Problem { get => problem; private set { Set(ref problem, value); Changed(nameof(IsEmpty)); } }
    public bool CanCount => !counting;
    private bool LeavesOutAntigravity { get; }

    public string About => $"The price is an estimate of what these tokens would cost through the API, at list prices of {Prices.Checked:d MMMM yyyy}. It is not what your plan costs. "
        + "OmniGraft reads only the counts in the chat records on this PC, and sends nothing anywhere. Claude Code inside an extra Claude window may be counted under Default."
        + (LeavesOutAntigravity ? " Antigravity doesn’t save counts, so it isn’t here." : "");

    private static string Key(Account a) => $"{a.Provider}/{a.DataDir}";
    private static string Title(Account a) => $"{Providers.Label(a.Provider)}: {(a.IsDefault ? "Default" : a.Name)}";

    /// Shows the last count at once, then adds what is new.
    public async Task CountAsync(bool again = false)
    {
        if (counting) return;
        counting = true;
        Problem = "";
        Changed("");
        var cancel = closed.Token;
        try
        {
            State = "Counting…";
            if (!again && counted.Count == 0)
            {
                foreach (var a in accounts) counted[a] = await Task.Run(() => backend.SavedTokens(a), cancel);
                await ShowAsync();
            }
            var failed = new List<string>();
            foreach (var a in accounts)
            {
                try
                {
                    // Made here, so that it reports on this thread.
                    var progress = new Progress<double>(part => { if (counting) State = $"Counting {Title(a)}: {Math.Floor(part * 100):0}%"; });
                    counted[a] = await Task.Run(() =>
                    {
                        if (again) backend.ForgetTokens(a);
                        return backend.CountTokens(a, progress, cancel);
                    }, cancel);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or GraftException or AggregateException) { failed.Add(Title(a)); }
                await ShowAsync();
            }
            if (failed.Count > 0) Problem = $"The records of {string.Join(" and ", failed)} couldn’t be read. Try again in a moment.";
            State = $"Counted {Wording.At(now(), now())}";
        }
        catch (OperationCanceledException) { }
        finally
        {
            counting = false;
            Changed("");
        }
    }

    public void Close() => closed.Cancel();

    /// The replies on screen, for a file.
    public Task<string> ExportAsync()
    {
        var (first, _) = Start(now().LocalDateTime);
        var chosen = Chosen();
        return Task.Run(() => TokenExport.Csv(chosen.SelectMany(c => c.Uses.Where(u => u.At.LocalDateTime >= first).Select(u => (c.Account, u)))));
    }

    private List<(Account Account, IReadOnlyList<TokenUse> Uses)> Chosen() =>
        counted.Where(c => account == Every || Key(c.Key) == account).Select(c => (c.Key, c.Value)).ToList();

    private (DateTime First, int Days) Start(DateTime time) => period switch
    {
        Period.Today => (time.Date, 1),
        Period.Week => (time.Date.AddDays(-6), 7),
        Period.Month => (time.Date.AddDays(-29), 30),
        _ => (DateTime.MinValue, 0),
    };

    private async Task ShowAsync()
    {
        var turn = ++asked;
        var (uses, time, choice) = (Chosen(), now().LocalDateTime, (period, split, byPrice));
        var (first, days) = Start(time);
        // Hundreds of thousands of replies take a moment to add up.
        var made = await Task.Run(() => Make(uses, time, first, days, choice.period, choice.split, choice.byPrice));
        if (turn != asked) return; // Something else was chosen meanwhile.
        view = made;
        Changed("");
    }

    private static View Make(List<(Account Account, IReadOnlyList<TokenUse> Uses)> accounts, DateTime time, DateTime first, int days, Period period, SplitBy split, bool byPrice)
    {
        var every = accounts.SelectMany(a => a.Uses.Select(u => (a.Account, Use: u, At: u.At.LocalDateTime))).ToList();
        var chosen = every.Where(u => u.At >= first).ToList();
        if (chosen.Count == 0) return Nothing;
        var sum = TokenSum.Of(chosen.Select(u => u.Use));

        // As far into the period before as this one has come, or a day just begun would always look quiet.
        var change = "";
        if (period != Period.All)
        {
            var before = TokenSum.Of(every.Where(u => u.At >= first.AddDays(-days) && u.At <= time.AddDays(-days)).Select(u => u.Use));
            var (is_, was) = byPrice ? (sum.Cost, before.Cost) : (sum.Total, (double)before.Total);
            var than = period switch { Period.Today => "yesterday by this time", Period.Week => "the 7 days before", _ => "the 30 days before" };
            if (was > 0) change = $"{(byPrice ? "Price" : "Tokens")}: " + (Math.Round((is_ / was - 1) * 100) switch
            {
                0 => $"about the same as {than}",
                >= 100 => $"{is_ / was:0.#} times {than}",
                > 0 and var more => $"{more:0}% more than {than}",
                var less => $"{-less:0}% less than {than}",
            });
        }

        double Measure(TokenSum s) => byPrice ? s.Cost : s.Total;
        string Says(TokenSum s) => byPrice ? PriceOf(s) is { Length: > 0 } price ? price : "no known price" : $"{Wording.Tokens(s.Total)} tokens";

        var begin = period == Period.All ? chosen.Min(u => u.At).Date : first;
        var columns = Columns(begin, time, period);
        var filled = new List<TokenUse>[columns.Count];
        foreach (var (_, use, at) in chosen)
        {
            var column = columns.FindLastIndex(c => c.From <= at);
            if (column >= 0) (filled[column] ??= []).Add(use);
        }
        var sums = filled.Select(f => TokenSum.Of(f ?? [])).ToList();
        var highest = sums.Max(Measure);
        var bars = columns.Select((c, i) => new TokenBar($"{c.Name}: {(sums[i].Replies == 0 ? "nothing" : Says(sums[i]))}", highest > 0 ? Measure(sums[i]) / highest : 0)).ToList();

        var groups = chosen.GroupBy(u => split switch
        {
            SplitBy.Account => Key(u.Account),
            SplitBy.Model => u.Use.Model,
            SplitBy.Project => u.Use.Project.ToLowerInvariant(),
            _ => $"{Key(u.Account)}/{u.Use.Session}",
        }).Select(g => (g.First().Account, First: g.MinBy(u => u.At), Sum: TokenSum.Of(g.Select(u => u.Use))))
            .OrderByDescending(g => Measure(g.Sum)).ThenByDescending(g => g.Sum.Total).ToList();
        var most = Measure(groups[0].Sum);
        var lines = groups.Take(MostLines).Select(g =>
        {
            var use = g.First.Use;
            var (name, detail) = split switch
            {
                SplitBy.Account => (Title(g.Account), ""),
                SplitBy.Model => (use.Model.Length > 0 ? use.Model : "Model not recorded", ""),
                SplitBy.Project => (Folder(use.Project), use.Project),
                _ => (Folder(use.Project), $"{g.First.At:g}, {Title(g.Account)}"),
            };
            return new TokenLine(name, detail, Wording.Tokens(g.Sum.Total), PriceOf(g.Sum), most > 0 ? Measure(g.Sum) / most * 100 : 0);
        }).ToList();

        return new(Wording.Tokens(sum.Total), change, PriceOf(sum) is { Length: > 0 } all ? all : "Unknown",
            sum.Unpriced > 0 ? $"Without {Wording.Tokens(sum.Unpriced)} tokens whose model has no known price" : "",
            sum.Reused is { } reused ? $"{Math.Floor(reused * 100):0}%" : "", sum.Saved > 0 ? $"Saved about {Wording.Dollars(sum.Saved)}" : "",
            $"Input {Wording.Tokens(sum.Input)}, read from cache {Wording.Tokens(sum.CacheRead)}, written to cache {Wording.Tokens(sum.CacheWrite)}, output {Wording.Tokens(sum.Output)}",
            bars, columns[0].Name, columns.Count > 1 ? columns[^1].Name : "", highest > 0 ? $"Highest: {bars.MaxBy(b => b.Height)!.Spoken}" : "", lines,
            groups.Count > MostLines ? $"The {MostLines} largest of {groups.Count:N0} are shown. Export has all of them." : "");
    }

    /// "+" where part of the tokens has no known price, and nothing where none has.
    private static string PriceOf(TokenSum sum) => sum.Unpriced == sum.Total ? "" : Wording.Dollars(sum.Cost) + (sum.Unpriced > 0 ? "+" : "");

    private static string Folder(string path) => path.Length == 0 ? "Project not recorded"
        : path.LastIndexOf('\\') is var at && at >= 0 && at < path.Length - 1 ? path[(at + 1)..] : path;

    /// Hours for a day, days for up to two months, and months beyond that.
    internal static List<(DateTime From, string Name)> Columns(DateTime begin, DateTime end, Period period)
    {
        var columns = new List<(DateTime, string)>();
        if (period == Period.Today)
            for (var hour = 0; hour < 24; hour++) columns.Add((begin.AddHours(hour), begin.AddHours(hour).ToString("t")));
        else if ((end - begin).TotalDays <= 62)
            for (var day = begin.Date; day <= end; day = day.AddDays(1)) columns.Add((day, day.ToString("ddd d MMM")));
        else
            for (var month = new DateTime(begin.Year, begin.Month, 1); month <= end; month = month.AddMonths(1)) columns.Add((month, month.ToString("MMM yyyy")));
        return columns;
    }
}
