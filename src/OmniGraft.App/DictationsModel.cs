using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>One past dictation, as it is listed.</summary>
internal sealed class DictationRow(PastDictation its, DateTimeOffset now, string heading, bool isLast) : TalkRow
{
    public PastDictation Its => its;
    public string Text => its.Text;
    public string Time { get; } = ClockTime.Text(Wording.Here(its.At, now));
    public override string Heading => heading;
    public override bool IsFirst => heading.Length > 0;
    public override bool IsLast => isLast;
    /// With the day, as the heading over the group isn't part of the row.
    public string Spoken { get; } = $"{its.Text} {Wording.At(its.At, now)}";
    public override string ToString() => Spoken;
}

/// <summary>The list of past dictations and what they come to.</summary>
internal sealed class DictationsModel(Dictation dictation) : Observable
{
    private bool whole = true;
    private DictationSum sum = new(0, null, TimeSpan.Zero, null);
    private DictationRow? chosen;
    private string answer = "";

    public IReadOnlyList<DictationRow> Rows { get; private set; } = [];
    public bool HasRows => Rows.Count > 0;
    public DictationRow? Chosen { get => chosen; set { Set(ref chosen, value); Changed(nameof(HasChosen)); } }
    public bool HasChosen => chosen is not null;
    public bool CanDeleteAll => HasRows || !whole;
    /// What came of the last button.
    public string Answer { get => answer; set => Set(ref answer, value); }

    /// Not for writing without spaces, in which words can't be counted.
    public bool HasFigures => sum.Words is not null;
    public string WordCount => sum.Words is { } words ? Numbers.Count(words) : "";
    public string TimeSpoken => sum.Spoken < TimeSpan.FromMinutes(1) ? Phrase.Of($"{(int)Math.Round(sum.Spoken.TotalSeconds)} s") : Phrase.Of($"{Numbers.Count((long)Math.Round(sum.Spoken.TotalMinutes))} min");
    public string Speed => sum.PerMinute is { } speed ? Numbers.Count(speed) : "–";
    public string About => Phrase.Count(sum.Count, $"1 dictation, on this PC only. It is deleted {Dictation.DaysInWords(dictation.PastDays ?? 0)} after you spoke it.", $"{Numbers.Count(sum.Count):count} dictations, on this PC only. Each is deleted {Dictation.DaysInWords(dictation.PastDays ?? 0)} after you spoke it.");
    public string Note { get; private set; } = "";
    public string EmptyTitle { get; private set; } = "";
    public string EmptyHint { get; private set; } = "";

    public async Task LoadAsync()
    {
        IReadOnlyList<PastDictation> all;
        var problem = "";
        try { (all, whole) = await dictation.LoadPastAsync(); }
        catch (Exception e) when (e is not OutOfMemoryException) { (all, whole, problem) = ([], true, Problem.Describe(e, Dictation.NotRead)); }
        var (now, was) = (dictation.Now(), chosen?.Its.Id);
        Rows = all.GroupBy(d => Wording.Here(d.At, now).Date).SelectMany(day => day.Select((d, i) => new DictationRow(d, now, i == 0 ? PastNoticesModel.DayOf(d.At, now) : "", i == day.Count() - 1))).ToList();
        sum = DictationSum.Of(all);
        chosen = Rows.FirstOrDefault(r => r.Its.Id == was);
        Note = string.Join(" ", new[]
        {
            whole ? "" : Phrase.Of("A part of the list was damaged and is left out."),
            dictation.KeepsPast ? "" : Phrase.Of("New dictations aren’t added, because this is turned off in Settings."),
        }.Where(t => t.Length > 0));
        (EmptyTitle, EmptyHint) = HasRows ? ("", "") : problem.Length > 0 ? (Phrase.Of("The list can’t be shown"), problem)
            : !whole ? (Phrase.Of("The list is damaged"), Phrase.Of("Nothing in it can be read. Delete all… removes it."))
            : dictation.KeepsPast ? (Phrase.Of("No dictations yet"), Phrase.Of("What you dictate from now on is listed here."))
            : (Phrase.Of("Dictations aren’t kept"), Phrase.Of("Settings › Dictation has the switch for it."));
        Changed("");
    }
}
