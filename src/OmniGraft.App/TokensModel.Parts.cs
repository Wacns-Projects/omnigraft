using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A line of the window about speed and savings. Share is a percentage of the largest line.</summary>
internal sealed record PartLine(string Name, string Detail, string Price, double Share)
{
    public override string ToString() => string.Join(Phrase.Comma, new[] { Name, Price, Detail }.Where(t => t.Length > 0));
}

/// <summary>What could cost less. Most is the account with most of it, and Opens whether its settings have something for it.</summary>
internal sealed record TipLine(string Title, string Text, Account Most, bool Opens);

/// <summary>What the window about speed and savings shows.</summary>
internal sealed record SpentView(string About, IReadOnlyList<TipLine> Tips, IReadOnlyList<PartLine> Models, IReadOnlyDictionary<TokenPart, IReadOnlyList<PartLine>> Parts);

/// Where the cost went and what could make it less, for what is chosen on the page.
internal sealed partial class TokensModel
{
    public Task<SpentView> SpentAsync()
    {
        var (uses, own, choices) = (view.Uses, prices, Choices);
        // Hundreds of thousands of replies take a moment.
        return Task.Run(() =>
        {
            var once = TokenCopies.Once(uses).ToList();
            var those = once.Select(u => u.Use).ToList();
            var whole = TokenSum.Of(those, own);
            return new SpentView(those.Count == 0 ? Phrase.Of("Nothing was counted for what is chosen on the page.") : Phrase.Of($"{Wording.Cost(whole.Cost, choices)} for the period, accounts, models and projects that are chosen on the page. Prices are estimated at API prices and aren’t a bill."),
                [.. SavingTips.Of([.. once.Select(u => (u.From, u.Use))], own).Select(t => Told(t, choices))],
                PartLines(TokenParts.Models(those, own), m => ModelOf(m.Model), m => AboutModel(m, choices), m => m.Sum, choices),
                Enum.GetValues<TokenPart>().ToDictionary(p => p, p => PartLines(TokenParts.By(p, those, own), s => NameOf(p, s), s => Replies(s.Sum.Replies) + Phrase.Comma + Phrase.Of($"{Wording.Tokens(s.Sum.Total)} tokens"), s => s.Sum, choices)));
        });
    }

    private static IReadOnlyList<PartLine> PartLines<T>(IReadOnlyList<T> all, Func<T, string> name, Func<T, string> detail, Func<T, TokenSum> sum, TokenChoices choices)
    {
        // By tokens where nothing has a price, or there would be no bars at all.
        double Size(T its) => all.Any(a => sum(a).Cost > 0) ? sum(its).Cost : sum(its).Total;
        var most = all.Select(Size).DefaultIfEmpty().Max();
        var lines = all.Take(MostLines).Select(a => new PartLine(name(a), detail(a), sum(a).Cost > 0 ? Wording.Cost(sum(a).Cost, choices) : Phrase.Of("no known price"), most > 0 ? Size(a) / most * 100 : 0)).ToList();
        if (all.Count > MostLines) lines.Add(new(Phrase.Count(all.Count - MostLines, $"1 more", $"{Numbers.Count(all.Count - MostLines):count} more"), "", Wording.Cost(all.Skip(MostLines).Sum(a => sum(a).Cost), choices), 0));
        return lines;
    }

    private static string Replies(int count) => Phrase.Count(count, $"1 reply", $"{Numbers.Count(count):count} replies");

    private static string AboutModel(ModelSum its, TokenChoices choices)
    {
        var parts = new List<string> { Replies(its.Sum.Replies) };
        if (its.Sum.Cost > 0) parts.Add(Phrase.Of($"{Wording.Cost(its.Sum.Cost / its.Sum.Replies, choices)} a reply"));
        if (its.Speed is { } speed)
        {
            parts.Add(Phrase.Of($"{Tenths(speed.Seconds)} seconds a reply"));
            if (speed.PerSecond is { } tokens) parts.Add(Phrase.Of($"{Numbers.Count(tokens)} tokens a second"));
        }
        else parts.Add(Phrase.Of("speed not recorded"));
        return string.Join(Phrase.Comma, parts);
    }

    internal static string Tenths(double number) => number.ToString("0.#", Numbers.Of());

    private static string NameOf(TokenPart part, PartSum its) => part switch
    {
        _ when its.Name is null => Phrase.Of("Not recorded"),
        TokenPart.Helper => its.Name.Length == 0 ? Phrase.Of("The conversation itself") : its.Name == UseDetails.Nameless ? Phrase.Of("Helpers without a name") : its.Name,
        TokenPart.Branch => its.Name.Length == 0 ? Phrase.Of("No branch") : Phrase.Of($"{its.Name} in {Folder(its.Project)}"),
        TokenPart.Pull => its.Name.Length == 0 ? Phrase.Of("No pull request") : its.Name,
        _ => its.Name.Length == 0 ? Phrase.Of("Answers without a tool") : its.Name,
    };

    private static TipLine Told(SavingTip its, TokenChoices choices)
    {
        var (cost, less) = (Wording.Cost(its.Cost, choices), Wording.Cost(its.Less ?? 0, choices));
        var (title, text, opens) = its.Kind switch
        {
            TipKind.Fast => (Phrase.Of("Fast mode"), Phrase.Of($"{cost} went to replies in fast mode. At the usual speed, the same tokens would cost about {less} less. Type /fast in a conversation to turn it off."), false),
            TipKind.HelperModel => (Phrase.Of("The model of helpers"), Phrase.Of($"{cost} went to helpers with {its.Model}. At the price of {its.Other}, the same tokens would cost about {less} less. You can ask for a smaller model for helpers, or name one in the file of a helper."), false),
            TipKind.Model => (Phrase.Of("The model for simple work"), Phrase.Of($"{cost} went to {its.Model}. At the price of {its.Other}, the same tokens would cost about {less} less. This doesn’t say whether its answers would be good enough, so try it with simple work first. Type /model in a conversation to change it."), true),
            TipKind.CacheAgain => (Phrase.Of("Long conversations after a break"), Phrase.Of($"After a break, Claude had to store the text of a conversation again, which cost about {less} more than going on at once. After a long break, a new conversation with a short summary is cheaper."), false),
            _ => (Phrase.Of("Very long conversations"), Phrase.Of($"{cost} went to replies with more than {Numbers.Count(SavingTips.LongPrompt)} tokens before them, as the whole conversation is sent each time. Begin a new one for a new task, or type /compact. Claude can also shorten them by itself."), its.Most.Provider == Provider.Claude),
        };
        return new(title, text, its.Most, opens && CodeSettings.Has(its.Most) && ToolShelf.CanChange(its.Most));
    }
}
