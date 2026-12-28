using OmniGraft.Core;

/// <summary>Reads the words and options of a command.</summary>
internal static class Arguments
{
    public static string? TakeValue(ref string[] args, string option, string what) =>
        TakeValues(ref args, option, what) is var given && given.Count < 2 ? given.FirstOrDefault() : throw new UsageError($"Use {option} only once.");

    public static List<string> TakeValues(ref string[] args, string option, string what)
    {
        var values = new List<string>();
        while (Array.FindIndex(args, a => a.Equals(option, StringComparison.OrdinalIgnoreCase)) is >= 0 and var at)
        {
            if (at + 1 == args.Length || args[at + 1].Length == 0 || args[at + 1][0] == '-') throw new UsageError($"{option} needs {what}.");
            values.Add(args[at + 1]);
            args = [.. args[..at], .. args[(at + 2)..]];
        }
        return values;
    }

    public static int? TakeNumber(ref string[] args, string option, string of, int most)
    {
        var what = $"a whole number of {of} from 1 to {most}";
        if (TakeValue(ref args, option, what) is not { } text) return null;
        return int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var number) && number >= 1 && number <= most
            ? number : throw new UsageError($"{option} needs {what}, not '{text}'.");
    }

    public static DateTime? TakeDate(ref string[] args, string option)
    {
        const string what = "a date like 2026-12-31";
        if (TakeValue(ref args, option, what) is not { } text) return null;
        return DateTime.TryParseExact(text, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var day)
            ? day : throw new UsageError($"{option} needs {what}, not '{text}'.");
    }

    public static Input Read(string[] args, string usage, int least, int most, params string[] options)
    {
        var words = args.Where(a => !a.StartsWith('-')).ToArray();
        var chosen = args.Where(a => a.StartsWith('-')).Select(a => a.ToLowerInvariant()).ToHashSet();
        if (chosen.FirstOrDefault(o => !options.Contains(o)) is { } unknown)
            throw new UsageError($"'{unknown}' isn't an option here. Usage: {usage}");
        if (words.Length < least || words.Length > most) throw new UsageError($"Usage: {usage}");
        return new(words, chosen);
    }

    /// An app, a name and a text of the person's own, which can begin with a hyphen, such as "-20% until March".
    public static Input ReadText(string[] args, string usage, params string[] options)
    {
        if (args.Length < 3 || !args[2].StartsWith('-') || args[2].StartsWith("--")) return Read(args, usage, 2, 3, options);
        var rest = Read([.. args[..2], .. args[3..]], usage, 2, 2, options);
        return rest with { Words = [.. rest.Words, args[2]] };
    }

    public static Provider App(string text)
    {
        try { return Providers.Parse(text); }
        catch (GraftException e) { throw new UsageError(e.Message); }
    }
}
