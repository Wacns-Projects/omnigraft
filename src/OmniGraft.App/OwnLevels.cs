using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>When one account, or every account if Account is "", is told that a limit is low. Below is one of the keys in Levels. Long is for limits of a day or more.</summary>
internal sealed record OwnLevel(string Account, DateTimeOffset Created, bool Long, string Below);

/// <summary>The levels at which a limit is low, for each account and for its short and long limits.</summary>
internal static class Levels
{
    public const string Usual = "";
    /// The percentages of each choice, the highest first. "0" is never.
    public static readonly string[] Choices = ["0", "5", "10", "20", "30", "50", "20 5", "50 20 5"];

    public static string Text(string key) => Of(key) switch
    {
        [] => Phrase.Of("Never"),
        [var one] => Phrase.Of($"Below {one}% left"),
        [.. var first, var last] => Phrase.Of($"Below {Percents(first)} and {last}%"),
    };
    /// After the name of the usual choice. Another language can need other words or letters there.
    public static string UsualText(string key) => Of(key) switch
    {
        [] => Phrase.Of("Usual: never"),
        [var one] => Phrase.Of($"Usual: below {one}% left"),
        [.. var first, var last] => Phrase.Of($"Usual: below {Percents(first)} and {last}%"),
    };
    private static string Percents(int[] all) => string.Join(Phrase.Comma, all.Select(p => $"{p}%"));

    public static int[] Of(string key) => key.Split(' ').Select(int.Parse).Where(p => p > 0).ToArray();

    /// Without its length, a limit counts as a long one unless its name says otherwise.
    public static bool IsLong(Limit limit) => limit.Window is { } window ? window >= TimeSpan.FromDays(1) : limit.Name != "5-hour";

    /// The person's choice for exactly this, or Usual. Null is every account.
    public static string Chosen(Settings settings, AccountLink? account, bool isLong) =>
        settings.OwnLevels.Find(l => l.Long == isLong && l.Account == (account?.Key ?? "") && l.Created == (account?.Created ?? default))?.Below ?? Usual;

    public static void Choose(Settings settings, AccountLink? account, bool isLong, string below)
    {
        settings.OwnLevels.RemoveAll(l => l.Long == isLong && l.Account == (account?.Key ?? ""));
        if (below != Usual) settings.OwnLevels.Add(new(account?.Key ?? "", account?.Created ?? default, isLong, below));
    }

    /// What holds in the end: the account's own choice, that for every account, or the one in Settings.
    public static string Holds(Settings settings, AccountLink? account, bool isLong) =>
        account is not null && Chosen(settings, account, isLong) is { Length: > 0 } own ? own
        : Chosen(settings, null, isLong) is { Length: > 0 } all ? all : settings.AlertBelow.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
