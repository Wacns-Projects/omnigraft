namespace OmniGraft.App;

/// <summary>The line above some bars that says what the mark on them is. A small picture of the mark stands before the text, so a screen reader is told what the text is about.</summary>
internal sealed record MarkKey(string Text)
{
    public string Spoken => $"The mark on a bar: {char.ToLowerInvariant(Text[0])}{Text[1..]}";
    public override string ToString() => Spoken;

    /// For the limits that are on screen. Null when none of them has a mark.
    public static MarkKey? For(IEnumerable<LimitRow?> limits) => limits.FirstOrDefault(l => l is { ShowsPace: true }) is { } limit
        ? new($"Where even use would be by now. A bar {(limit.ShowsUsed ? "going past" : "ending before")} it means faster use.") : null;

    /// Where the mark on one bar is, in words. Even is what would be left.
    public static string EvenUse(double even, bool showsUsed) => $"Even use would be at {(showsUsed ? Wording.Used(even) : Wording.Left(even))}";
}
