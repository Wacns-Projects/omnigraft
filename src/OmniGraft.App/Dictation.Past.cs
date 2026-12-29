using OmniGraft.Core;

namespace OmniGraft.App;

/// The dictations of before, if the person wants them kept.
internal sealed partial class Dictation
{
    /// Made-up ones in the demo.
    public IPastDictations Past { get; set; } = new DemoDictations();
    internal Func<DateTimeOffset> Now { get; init; } = () => DateTimeOffset.Now;
    /// Not while OmniGraft erases everything.
    public Func<bool> MayKeep { get; init; } = () => true;
    /// Not while nobody knows for how long the person wants them, as their settings couldn't be read.
    public Func<bool> MayTrim { get; init; } = () => true;

    public bool KeepsPast { get => settings.KeepPast; set { settings.KeepPast = value; PastProblem = ""; Saved(); } }
    public int? PastDays { get => settings.PastDays; set { if (value is { } days) _ = ChooseDaysAsync(days, ConfirmsDays); } }
    /// Asks the person, in the window that shows the choice.
    public Func<string, bool> ConfirmsDays { get; set; } = _ => false;
    public IReadOnlyList<KeyValuePair<int, string>> DayChoices => [.. DictationSettings.DayChoices.Select(d => new KeyValuePair<int, string>(d, DaysInWords(d)))];
    internal static string DaysInWords(int days) => days == 365 ? Phrase.Of("1 year") : Phrase.Count(days, $"1 day", $"{Numbers.Count(days):count} days");
    /// Why the last one wasn't kept, or old ones weren't deleted, beside the choice.
    public string PastProblem { get; private set { field = value; Changed(nameof(PastProblem)); } } = "";
    /// One came or went.
    public event Action? PastChanged;

    /// Never what may have been meant for a password: not when the box was one at any time, nor when its program didn't say. Until its first letter is typed, a program can also have named only its
    /// whole window or page, which tells nothing about the box in it.
    private static bool MayBeKept(TypingBox? spokenInto, int typed, string problem) =>
        spokenInto is { IsPassword: false } box && (typed > 0 || problem.Length == 0 || !box.IsWhole) && problem != InPassword && problem != NoAnswer;

    /// The words are typed or shown already, so nothing here may stop that.
    private async Task KeepAsync(string text, TimeSpan spoken)
    {
        if (!settings.KeepPast || !MayKeep()) return;
        var (one, at, days, past) = (new PastDictation(Guid.NewGuid(), Now(), text, Math.Round(spoken.TotalSeconds, 1)), Now(), settings.PastDays, Past);
        try
        {
            await Task.Run(() => past.Add(one, at, days));
            PastProblem = "";
        }
        catch (Exception e) when (e is not OutOfMemoryException) { PastProblem = Problem.Describe(e, Phrase.Of("The last dictation couldn’t be kept.")); return; }
        PastChanged?.Invoke();
    }

    /// At the start and every hour, also when no more are kept.
    public async Task TrimPastAsync()
    {
        if (!MayKeep() || !MayTrim()) return;
        var (at, days, past) = (Now(), settings.PastDays, Past);
        try { await Task.Run(() => past.Trim(at, days)); }
        catch (Exception e) when (e is not OutOfMemoryException) { PastProblem = Problem.Describe(e, Phrase.Of("Old dictations couldn’t be deleted.")); return; }
        PastChanged?.Invoke();
    }

    public Task<(IReadOnlyList<PastDictation> Dictations, bool Whole)> LoadPastAsync() { var (at, days, past) = (Now(), settings.PastDays, Past); return Task.Run(() => past.Load(at, days)); }

    public async Task RemovePastAsync(IReadOnlySet<Guid> ids)
    {
        var past = Past;
        await Task.Run(() => past.Remove(ids));
        PastProblem = "";
        PastChanged?.Invoke();
    }

    /// A shorter time deletes some at once, so it asks for that.
    public async Task ChooseDaysAsync(int days, Func<string, bool> confirm)
    {
        if (days == settings.PastDays) return;
        PastProblem = "";
        if (days < settings.PastDays)
        {
            int goes;
            var at = Now();
            try { goes = (await LoadPastAsync()).Dictations.Count(d => PastDictations.IsOld(d, at, days)); }
            catch (Exception e) when (e is not OutOfMemoryException) { PastProblem = Problem.Describe(e, NotRead); Changed(nameof(PastDays)); return; }
            if (goes > 0 && !confirm($"{Phrase.Of($"Keep dictations for {DaysInWords(days)}?")}\n\n{Phrase.Count(goes, $"1 of them is older and is deleted now. This can’t be undone.", $"{Numbers.Count(goes):count} of them are older and are deleted now. This can’t be undone.")}"))
            {
                Changed(nameof(PastDays));
                return;
            }
        }
        settings.PastDays = days;
        Saved();
        await TrimPastAsync();
    }
    internal static string NotRead => Phrase.Of("The past dictations couldn’t be read.");

    /// To the clipboard, and not into its history. Says what came of it.
    public string CopyPast(PastDictation one) => desk is null ? Phrase.Of("Nothing is copied in the demo.") : TryCopy(one.Text) ? Phrase.Of("Copied.") : Phrase.Of("Another program is using the clipboard. Try again.");
}

/// <summary>Made-up past dictations, in memory only.</summary>
internal sealed class DemoDictations : IPastDictations
{
    private readonly Lock gate = new();
    private List<PastDictation>? all;
    /// For a picture of the empty list.
    public bool IsEmpty { get; init; }

    public (IReadOnlyList<PastDictation> Dictations, bool Whole) Load(DateTimeOffset now, int days)
    {
        lock (gate) return ([.. Made(now).Where(d => !PastDictations.IsOld(d, now, days)).OrderByDescending(d => d.At)], true);
    }
    public void Add(PastDictation dictation, DateTimeOffset now, int days) { lock (gate) Made(now).Add(dictation); }
    public void Trim(DateTimeOffset now, int days) { }
    public void Remove(IReadOnlySet<Guid> ids) { lock (gate) all?.RemoveAll(d => ids.Contains(d.Id)); }

    private List<PastDictation> Made(DateTimeOffset now)
    {
        PastDictation Of(double hours, double seconds, string text) => new(Guid.NewGuid(), now.AddHours(-hours), text, seconds);
        return all ??= IsEmpty ? [] :
        [
            Of(0.4, 5.2, Phrase.Of("Please send me the notes from this morning’s meeting before lunch.")),
            Of(1.1, 14.6, Phrase.Of("Add a test for the case where the file is empty. Then run all of them again and tell me which ones fail, but don’t change anything else yet.")),
            Of(26, 3.1, Phrase.Of("Thanks, that works for me.")),
            Of(27.5, 9.8, Phrase.Of("The second picture should be a little smaller, and the text below it can stay as it is for now.")),
        ];
    }
}
