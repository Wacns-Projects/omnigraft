using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>One project or chat that used a limit. Share is its percentage of what was counted here, and Amount what that share is of: a price, or tokens.</summary>
internal sealed record LimitPart(string Name, string Under, string Percent, string Amount, double Share)
{
    /// A project can be of several apps, and here all are of one, so it has no colour of its own.
    public Provider? Provider => null;
    public string Spoken => string.Join(", ", new[] { Name, Under, Percent, Amount }.Where(t => t.Length > 0));
    public override string ToString() => Spoken;
}

/// <summary>What a person asked to see about one limit, in words and columns: who used it, what one percent of it buys and how full it was before.</summary>
internal sealed record LimitLook(string Name)
{
    internal const int MostParts = 5;
    /// More would become a grey area.
    internal const int MostColumns = 30;

    public string UsedNote { get; init; } = "";
    public IReadOnlyList<LimitPart> Projects { get; init; } = [];
    public IReadOnlyList<LimitPart> Chats { get; init; } = [];
    public bool HasParts => Projects.Count > 0;

    /// "" when it can't be said, and WorthNote has the reason then.
    public string Tokens { get; init; } = "";
    public string TokensRange { get; init; } = "";
    public string Cost { get; init; } = "";
    public string CostRange { get; init; } = "";
    public string WorthNote { get; init; } = "";
    public string Change { get; init; } = "";

    public IReadOnlyList<TokenBar> Windows { get; init; } = [];
    public string From { get; init; } = "";
    public string To { get; init; } = "";
    public string PastText { get; init; } = "";
    public string PastNote { get; init; } = "";
    /// Resets that came before their time, or "".
    public string Early { get; init; } = "";

    private const string NoHistory = "No history of limits is kept now. You can turn it on in Settings.";

    /// Title and folder give the names that may be shown.
    public static LimitLook Of(string name, LimitCase its, LimitFacts facts, bool isFiltered, Func<Account, string> title, Func<string, string> folder, TokenChoices choices, DateTimeOffset now)
    {
        var shares = facts.Shares ?? LimitShares.Of([], new(choices));
        IReadOnlyList<LimitPart> Parts(IReadOnlyList<LimitTaker> all, Func<LimitTaker, (string, string)> says)
        {
            LimitPart Part(string its, string under, TokenSum sum, double share) => new(its, under, Percent(share), shares.ByPrice ? TokensModel.PriceOf(sum, choices) : $"{TokensModel.TokensOf(sum)} tokens", share * 100);
            // One more takes no more room than the line about the others.
            var shown = all.Count <= MostParts + 1 ? all : all.Take(MostParts).ToList();
            var parts = shown.Select(t => { var (its, under) = says(t); return Part(its, under, t.Sum, t.Share); }).ToList();
            if (all.Skip(shown.Count).ToList() is { Count: > 0 } rest)
                parts.Add(Part($"{Numbers.Count(rest.Count)} others", "", rest.Select(r => r.Sum).Aggregate((a, b) => a + b), rest.Sum(r => r.Share)));
            return parts;
        }
        var several = its.With.Count > 1;
        bool Is(LimitDoubt doubt) => facts.Doubt.HasFlag(doubt);
        var look = new LimitLook(name)
        {
            Projects = Parts(shares.Projects, t => (folder(t.First.Project), "")),
            Chats = Parts(shares.Chats, t => (folder(t.First.Project), $"{Wording.Capital(Wording.At(t.First.At, now))}{(several ? $", {title(t.Account)}" : "")}")),
            UsedNote = string.Join(" ", new[]
            {
                facts.Gap == NoWorth.Counting ? "Your chats are still being counted." : "",
                facts.HasReset ? "This limit has reset since it was read. What used it is shown once it was read again."
                    : facts.Since is null ? "It isn’t known when this limit last reset, so what used it since can’t be told."
                    : shares.Projects.Count == 0 ? Is(LimitDoubt.NoCounts) ? "It was used since the last reset, but the app saved no counts of that." : facts.Gap == NoWorth.Counting || facts.LeftOut > 0 || Is(LimitDoubt.Beside) ? "" : "Nothing was counted on this PC since the last reset." : $"Shares of {(shares.ByPrice ? "the estimated API price" : "the tokens")} counted on this PC since the last reset, not of the limit.",
                several ? $"Counted together, as they share this limit: {string.Join(" and ", its.With.Select(e => title(e.Account)))}." : "",
                shares.Projects.Count > 0 && Is(LimitDoubt.NoCounts) ? "More was used, but the app saved no counts of that." : "",
                shares.Whole.IsLow ? "The app marked some counts as too low, so it is at least that much." : "",
                facts.LeftOut > 0 ? $"{Wording.Tokens(facts.LeftOut)} tokens are left out, as they were used with another sign-in." : "",
                Is(LimitDoubt.SomebodyElse) ? "Somebody else may have been signed in for a part of it." : "",
                Is(LimitDoubt.OtherSignIn) ? "Some of it can be of another sign-in on this PC." : "",
                Is(LimitDoubt.OtherModels) ? $"The limit is only for {its.Limit.Covers}, and other models are counted here too." : "",
                Is(LimitDoubt.Beside) ? "Some chats of another entry or an added folder may have used this limit too. They aren’t counted here." : "",
                isFiltered ? "The filter above doesn’t count here." : "",
                facts.Gap == NoWorth.CountingOff ? "Counting is off." : facts.Gap == NoWorth.NotCounted ? "Some chats couldn’t be counted." : facts.Gap == NoWorth.None && Is(LimitDoubt.Missing) ? "Some chats may be missing." : "",
            }.Where(t => t.Length > 0)),
        };
        return WithPast(WithWorth(look, facts.Worth, choices, now), its, facts, now);
    }

    /// The lists are made anew each time.
    public bool IsSame(LimitLook other) => Projects.SequenceEqual(other.Projects) && Chats.SequenceEqual(other.Chats) && Windows.SequenceEqual(other.Windows)
        && this == other with { Projects = Projects, Chats = Chats, Windows = Windows };

    private static string Percent(double share) => share is > 0 and < 0.01 ? "<1%" : $"{Numbers.Count(Math.Round(Math.Round(share * 100, 6), MidpointRounding.AwayFromZero))}%";

    private static LimitLook WithWorth(LimitLook look, LimitWorth worth, TokenChoices choices, DateTimeOffset now)
    {
        if (worth.Worth is not { } its) return look with { WorthNote = WhyNone(worth) };
        static string Tokens(double count) => Wording.Tokens((long)Math.Round(count));
        string Cost(double dollars) => Wording.Cost(dollars, choices);
        return look with
        {
            Tokens = $"About {Tokens(its.Tokens)}", TokensRange = $"Mostly {Tokens(its.LeastTokens)} to {Tokens(its.MostTokens)}",
            // Less than a cent is no exact figure already.
            Cost = its.Cost is not { } cost ? "" : Cost(cost) is ['<', ..] small ? small : $"About {Cost(cost)}",
            CostRange = its.Cost is null || Cost(its.MostCost!.Value) is ['<', ..] ? "" : $"Mostly {Cost(its.LeastCost!.Value)} to {Cost(its.MostCost.Value)}",
            Change = worth.Change is not { } change ? "" : $"Since about {Wording.At(change.Since, now)}, one percent seems to buy {Than(change.Times)}. {Behind(change, choices)} "
                + (change.IsSamePlan ? "The service may have changed, but steady use elsewhere would look the same." : "The service or your plan may have changed, but steady use elsewhere would look the same."),
            WorthNote = $"An estimate from {Numbers.Count(its.Windows)} windows since {Wording.At(its.From, now)}, with the models you used then. The service doesn’t say how it counts them. "
                + (worth.Elsewhere > 0 ? $"{(worth.Elsewhere == 1 ? "1 window with use" : $"{Numbers.Count(worth.Elsewhere)} windows with use")} elsewhere {(worth.Elsewhere == 1 ? "is" : "are")} left out. " : "")
                + "Use elsewhere that OmniGraft didn’t notice makes it too low.",
        };
    }

    /// What it goes by. Less than a cent is too rough to compare.
    private static string Behind(WorthChange change, TokenChoices choices)
    {
        var (was, now) = (Wording.Cost(change.Was, choices), Wording.Cost(change.Now, choices));
        return was is ['<', ..] || now is ['<', ..] || was == now ? $"This compares the {Numbers.Count(change.After)} windows since then with the {Numbers.Count(change.Before)} before."
            : $"By list price it was about {was} in the {Numbers.Count(change.Before)} windows before, and about {now} in the {Numbers.Count(change.After)} since then.";
    }

    /// Never more exact than the figures allow.
    internal static string Than(double times) => times >= 2 ? $"about {times.ToString("0.#", Numbers.Of())} times as much as before" : $"about {Numbers.Count(Math.Round(Math.Abs(times - 1) * 20) * 5)}% {(times < 1 ? "less" : "more")} than before";

    private static string WhyNone(LimitWorth worth) => worth.Why switch
    {
        NoWorth.Unrecorded => "This can’t be estimated, because the app doesn’t save the counts of everything.",
        NoWorth.SomeModels => "This can’t be estimated, because the limit is for some models only and it isn’t certain which replies count.",
        NoWorth.NotCounted => "This can’t be estimated now, because some chats couldn’t be counted.",
        NoWorth.CountingOff => "This can’t be estimated, because counting is off.",
        NoWorth.Unread => "The history couldn’t be read.",
        NoWorth.NewPlan => $"Your plan changed. It takes {LimitWorth.Needed} windows since then in which at least {LimitWorth.LeastUsed:0}% was used here while OmniGraft ran, and there {(worth.Windows == 1 ? "is 1" : $"are {Numbers.Count(worth.Windows)}")} so far.",
        NoWorth.Counting => "This can be estimated once your chats are counted.",
        NoWorth.NoHistory => NoHistory,
        NoWorth.Unsure => "This can’t be estimated, because it can’t be told whether enough of the readings and tokens are of one person.",
        NoWorth.PaidOtherwise => "This can’t be estimated, because another limit was often used up, and something else may have paid then.",
        NoWorth.Elsewhere => "This can’t be estimated, because the limit often fell while nothing was used on this PC.",
        NoWorth.TooMixed => "This can’t be estimated, because it differs too much from one window to the next.",
        _ => $"Not known yet. It takes {LimitWorth.Needed} windows in which at least {LimitWorth.LeastUsed:0}% was used here while OmniGraft ran, and there {(worth.Windows == 1 ? "is 1" : $"are {Numbers.Count(worth.Windows)}")} so far.",
    };

    private static string EarlyText(IReadOnlyList<EarlyReset> all, DateTimeOffset now) => all is not [.., var last] ? ""
        : (all.Count == 1 ? $"1 reset came before its time. It was seen {Wording.At(last.At, now)} with {Wording.Within(last.LeftBefore, false)}, and was due {Wording.Due(last.Due, now)}."
            : $"{Numbers.Count(all.Count)} resets came before their time. The last one was seen {Wording.At(last.At, now)} with {Wording.Within(last.LeftBefore, false)}, and was due {Wording.Due(last.Due, now)}.")
            + (last.MayBeSaved ? " Using a saved reset would look the same." : "") + (last.MayBePlan ? " A new plan would look the same." : "");

    private static LimitLook WithPast(LimitLook look, LimitCase its, LimitFacts facts, DateTimeOffset now)
    {
        var past = facts.Past;
        look = look with { Early = EarlyText(facts.EarlyResets, now) };
        var early = past.Early > 0 ? $"{(past.Early == 1 ? "1 window" : $"{Numbers.Count(past.Early)} windows")} that ended early {(past.Early == 1 ? "is" : "are")} left out." : "";
        if (past.Windows.Count == 0)
            return look with { PastText = !its.IsKept ? NoHistory : "No earlier window is known yet.", PastNote = early };
        var (all, shown) = (past.Windows, past.Windows.TakeLast(MostColumns).ToList());
        static string Full(double used) => Wording.Figure(100 - used, true);
        var unsure = all.Count(w => w.IsAtLeast);
        return look with
        {
            Windows = shown.Select(w => new TokenBar($"Until {Wording.At(w.Reset, now)}: {(w.IsUsedUp ? "all used" : $"{(w.IsAtLeast ? "at least " : "")}{Full(w.Used)} used")}", w.Used / 100)).ToList(),
            From = Wording.Capital(Wording.At(shown[0].Reset, now)), To = shown.Count > 1 ? Wording.Capital(Wording.At(shown[^1].Reset, now)) : "",
            PastText = all.Count == 1 ? $"1 earlier window is known: {(all[0].IsAtLeast ? "at least " : "")}{Full(all[0].Used)} used."
                : $"{(past.UsedUp == 0 ? "None" : Numbers.Count(past.UsedUp))} of {Numbers.Count(all.Count)} windows {(past.UsedUp == 1 ? "was" : "were")} used up. In half of them, {Full(past.Half)} or more was used{(past.UsedUp == 0 ? $", and {Full(past.Fullest)} in the fullest" : "")}.",
            PastNote = string.Join(" ", new[]
            {
                all.Count > shown.Count ? $"The latest {Numbers.Count(shown.Count)} are drawn, and the figures are of all." : "",
                unsure > 0 ? $"{(unsure == 1 ? "1 of them wasn’t" : $"{Numbers.Count(unsure)} of them weren’t")} read shortly before the reset and may have been fuller." : "",
                early,
                "Windows without use, or in which nothing was read, are missing.",
                facts.AreSure ? "" : "The sign-in doesn’t say whose these readings are, so they may be of more than one person.",
            }.Where(t => t.Length > 0)),
        };
    }
}
