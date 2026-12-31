using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>How often the limits of one account are read. Every is one of Settings.RefreshChoices.</summary>
internal sealed record OwnPace(string Account, DateTimeOffset Created, int Every);

/// <summary>The accounts that are read more or less often than the others.</summary>
internal static class Paces
{
    /// The person's choice for this account, or null when it is read like the others.
    public static int? Chosen(Settings settings, AccountLink account) => settings.OwnPaces.Find(p => p.Account == account.Key && p.Created == account.Created)?.Every;

    public static void Choose(Settings settings, AccountLink account, int? every)
    {
        settings.OwnPaces.RemoveAll(p => p.Account == account.Key);
        if (every is { } its) settings.OwnPaces.Add(new(account.Key, account.Created, its));
    }

    public static string Text(int every) => every switch
    {
        Settings.OnlyByHand => Phrase.Of("Only when I choose Refresh"), Settings.WhenShown => Phrase.Of("When I open OmniGraft"), 60 => Phrase.Of("Every hour"),
        _ => Phrase.Count(every, $"Every minute", $"Every {Numbers.Count(every):count} minutes"),
    };
}
