using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>The boxes for the hours of a day and a week: what is typed in them, and what came of saving. Used from the UI thread only.</summary>
internal sealed class TokenHours(Func<TokenChoices> choices, Func<Func<TokenChoices, TokenChoices>, string> save) : Observable
{
    private string day = "", week = "", savedDay = "", savedWeek = "", answer = "";
    public string Day { get => day; set { if (value == day) return; Set(ref day, value); Say(""); } }
    public string Week { get => week; set { if (value == week) return; Set(ref week, value); Say(""); } }
    /// Not saved yet.
    public bool HasTyped => day.Trim() != savedDay || week.Trim() != savedWeek;
    /// Beside the button.
    public string Answer => answer;
    private void Say(string text) { answer = text; Changed(nameof(Answer)); }

    /// What was typed and not saved yet stays.
    public void Fill()
    {
        static string Written(double? hours) => hours is { } its ? Numbers.ToType(its) : "";
        var (nextDay, nextWeek) = (Written(choices().Hours?.Day), Written(choices().Hours?.Week));
        if (day == savedDay) day = nextDay;
        if (week == savedWeek) week = nextWeek;
        (savedDay, savedWeek) = (nextDay, nextWeek);
    }

    /// An empty box sets no hours.
    public void Save()
    {
        var (first, second) = (Read(day), Read(week));
        if (first is { } a && !OwnHours.FitsDay(a)) { Say(Phrase.Of($"Type a number above 0 and up to {Numbers.Count(24)} for a day. Nothing has changed yet.")); return; }
        if (second is { } b && !OwnHours.FitsWeek(b)) { Say(Phrase.Of($"Type a number above 0 and up to {Numbers.Count(168)} for a week. Nothing has changed yet.")); return; }
        if (first is null && second is null && choices().Hours is null) { Say(Phrase.Of("Type the hours first.")); return; }
        var problem = save(now => now with { Hours = first is null && second is null ? null : new(first, second) });
        if (problem.Length == 0) { (day, week) = (savedDay, savedWeek); Changed(nameof(Day)); Changed(nameof(Week)); }
        Say(problem.Length > 0 ? problem : Phrase.Of(first is null && second is null ? "The hours are removed." : "Saved."));
    }

    /// Null for an empty box, and a number that fits nowhere for one that is none.
    private static double? Read(string text) => text.Trim().Length == 0 ? null : Wording.Number(text.Trim()) ?? -1;

    /// The model that owns it shows everything anew.
    public void Again() => Changed("");

    public static string Written(double hours) => TokensModel.Tenths(hours);
}
