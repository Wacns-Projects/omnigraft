using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>One project or chat that used a limit. Share is its percentage of what was counted here, and Amount what that share is of: a price, or tokens.</summary>
internal sealed record LimitPart(string Name, string Under, string Percent, string Amount, double Share)
{
    /// A project can be of several apps, and here all are of one, so it has no colour of its own.
    public Provider? Provider => null;
    public string Spoken => string.Join(Phrase.Comma, new[] { Name, Under, Percent, Amount }.Where(t => t.Length > 0));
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

    private static string NoHistory => Phrase.Of("No history of limits is kept now. You can turn it on in Settings.");

    /// Title and folder give the names that may be shown.
    public static LimitLook Of(string name, LimitCase its, LimitFacts facts, bool isFiltered, Func<Account, string> title, Func<string, string> folder, TokenChoices choices, DateTimeOffset now)
    {
        var shares = facts.Shares ?? LimitShares.Of([], new(choices));
        IReadOnlyList<LimitPart> Parts(IReadOnlyList<LimitTaker> all, Func<LimitTaker, (string, string)> says)
        {
            LimitPart Part(string its, string under, TokenSum sum, double share) => new(its, under, Percent(share), shares.ByPrice ? TokensModel.PriceOf(sum, choices) : Phrase.Of($"{TokensModel.TokensOf(sum)} tokens"), share * 100);
            // One more takes no more room than the line about the others.
            var shown = all.Count <= MostParts + 1 ? all : all.Take(MostParts).ToList();
            var parts = shown.Select(t => { var (its, under) = says(t); return Part(its, under, t.Sum, t.Share); }).ToList();
            if (all.Skip(shown.Count).ToList() is { Count: > 0 } rest)
                parts.Add(Part(Phrase.Count(rest.Count, $"1 other", $"{Numbers.Count(rest.Count):count} others", "projects or chats"), "", rest.Select(r => r.Sum).Aggregate((a, b) => a + b), rest.Sum(r => r.Share)));
            return parts;
        }
        var several = its.With.Count > 1;
        bool Is(LimitDoubt doubt) => facts.Doubt.HasFlag(doubt);
        var look = new LimitLook(name)
        {
            Projects = Parts(shares.Projects, t => (folder(t.First.Project), "")),
            Chats = Parts(shares.Chats, t => (folder(t.First.Project), $"{Wording.Capital(Wording.At(t.First.At, now))}{(several ? Phrase.Comma + title(t.Account) : "")}")),
            UsedNote = string.Join(" ", new[]
            {
                facts.Gap == NoWorth.Counting ? Phrase.Of("Your chats are still being counted.") : "",
                facts.HasReset ? Phrase.Of("This limit has reset since it was read. What used it is shown once it was read again.")
                    : facts.Since is null ? Phrase.Of("It isn’t known when this limit last reset, so what used it since can’t be told.")
                    : shares.Projects.Count == 0 ? Is(LimitDoubt.NoCounts) ? Phrase.Of("It was used since the last reset, but the app saved no counts of that.") : facts.Gap == NoWorth.Counting || facts.LeftOut > 0 || Is(LimitDoubt.Beside) ? "" : Phrase.Of("Nothing was counted on this PC since the last reset.") : shares.ByPrice ? Phrase.Of("Shares of the estimated API price counted on this PC since the last reset, not of the limit.") : Phrase.Of("Shares of the tokens counted on this PC since the last reset, not of the limit."),
                several ? Phrase.Of($"Counted together, as they share this limit: {Wording.And(its.With.Select(e => title(e.Account)))}.") : "",
                shares.Projects.Count > 0 && Is(LimitDoubt.NoCounts) ? Phrase.Of("More was used, but the app saved no counts of that.") : "",
                shares.Whole.IsLow ? Phrase.Of("The app marked some counts as too low, so it is at least that much.") : "",
                facts.LeftOut > 0 ? Phrase.Of($"{Wording.Tokens(facts.LeftOut)} tokens are left out, as they were used with another sign-in.") : "",
                Is(LimitDoubt.SomebodyElse) ? Phrase.Of("Somebody else may have been signed in for a part of it.") : "",
                Is(LimitDoubt.OtherSignIn) ? Phrase.Of("Some of it can be of another sign-in on this PC.") : "",
                Is(LimitDoubt.OtherModels) ? Phrase.Of($"The limit is only for {its.Limit.Covers}, and other models are counted here too.") : "",
                Is(LimitDoubt.Beside) ? Phrase.Of("Some chats of another entry or an added folder may have used this limit too. They aren’t counted here.") : "",
                isFiltered ? Phrase.Of("The filter above doesn’t count here.") : "",
                facts.Gap == NoWorth.CountingOff ? Phrase.Of("Counting is off.") : facts.Gap == NoWorth.NotCounted ? Phrase.Of("Some chats couldn’t be counted.") : facts.Gap == NoWorth.None && Is(LimitDoubt.Missing) ? Phrase.Of("Some chats may be missing.") : "",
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
            Tokens = Phrase.Of($"About {Tokens(its.Tokens)}"), TokensRange = Phrase.Of($"Mostly {Tokens(its.LeastTokens)} to {Tokens(its.MostTokens)}"),
            // Less than a cent is no exact figure already.
            Cost = its.Cost is not { } cost ? "" : Cost(cost) is ['<', ..] small ? small : Phrase.Of($"About {Cost(cost)}"),
            CostRange = its.Cost is null || Cost(its.MostCost!.Value) is ['<', ..] ? "" : Phrase.Of($"Mostly {Cost(its.LeastCost!.Value)} to {Cost(its.MostCost.Value)}"),
            Change = worth.Change is not { } change ? "" : $"{Phrase.Of($"Since about {Wording.At(change.Since, now)}, one percent seems to buy {Than(change.Times)}.")} {Behind(change, choices)} "
                + (change.IsSamePlan ? Phrase.Of("The service may have changed, but steady use elsewhere would look the same.") : Phrase.Of("The service or your plan may have changed, but steady use elsewhere would look the same.")),
            WorthNote = Phrase.Count(its.Windows, $"An estimate from 1 window since {Wording.At(its.From, now)}, with the models you used then. The service doesn’t say how it counts them.",
                    $"An estimate from {Numbers.Count(its.Windows):count} windows since {Wording.At(its.From, now)}, with the models you used then. The service doesn’t say how it counts them.") + " "
                + (worth.Elsewhere > 0 ? Phrase.Count(worth.Elsewhere, $"1 window with use elsewhere is left out.", $"{Numbers.Count(worth.Elsewhere):count} windows with use elsewhere are left out.") + " " : "")
                + Phrase.Of("Use elsewhere that OmniGraft didn’t notice makes it too low."),
        };
    }

    /// What it goes by. Less than a cent is too rough to compare.
    private static string Behind(WorthChange change, TokenChoices choices)
    {
        var (was, now) = (Wording.Cost(change.Was, choices), Wording.Cost(change.Now, choices));
        return was is ['<', ..] || now is ['<', ..] || was == now
            ? Phrase.Count(change.After, $"This compares the 1 window since then with the {Numbers.Count(change.Before)} before.", $"This compares the {Numbers.Count(change.After):count} windows since then with the {Numbers.Count(change.Before)} before.")
            : Phrase.Count(change.Before, $"By list price it was about {was} in the 1 window before, and about {now} in the {Numbers.Count(change.After)} since then.",
                $"By list price it was about {was} in the {Numbers.Count(change.Before):count} windows before, and about {now} in the {Numbers.Count(change.After)} since then.");
    }

    /// Never more exact than the figures allow.
    internal static string Than(double times)
    {
        if (times >= 2) return Phrase.Of($"about {times.ToString("0.#", Numbers.Of())} times as much as before");
        var percent = $"{Numbers.Count(Math.Round(Math.Abs(times - 1) * 20) * 5)}%";
        return times < 1 ? Phrase.Of($"about {percent} less than before") : Phrase.Of($"about {percent} more than before");
    }

    private static string WhyNone(LimitWorth worth) => worth.Why switch
    {
        NoWorth.Unrecorded => Phrase.Of("This can’t be estimated, because the app doesn’t save the counts of everything."),
        NoWorth.SomeModels => Phrase.Of("This can’t be estimated, because the limit is for some models only and it isn’t certain which replies count."),
        NoWorth.NotCounted => Phrase.Of("This can’t be estimated now, because some chats couldn’t be counted."),
        NoWorth.CountingOff => Phrase.Of("This can’t be estimated, because counting is off."),
        NoWorth.Unread => Phrase.Of("The history couldn’t be read."),
        NoWorth.NewPlan => Phrase.Count(worth.Windows, $"Your plan changed. It takes {LimitWorth.Needed} windows since then in which at least {LimitWorth.LeastUsed:0}% was used here while OmniGraft ran, and there is 1 so far.",
            $"Your plan changed. It takes {LimitWorth.Needed} windows since then in which at least {LimitWorth.LeastUsed:0}% was used here while OmniGraft ran, and there are {Numbers.Count(worth.Windows):count} so far."),
        NoWorth.Counting => Phrase.Of("This can be estimated once your chats are counted."),
        NoWorth.NoHistory => NoHistory,
        NoWorth.Unsure => Phrase.Of("This can’t be estimated, because it can’t be told whether enough of the readings and tokens are of one person."),
        NoWorth.PaidOtherwise => Phrase.Of("This can’t be estimated, because another limit was often used up, and something else may have paid then."),
        NoWorth.Elsewhere => Phrase.Of("This can’t be estimated, because the limit often fell while nothing was used on this PC."),
        NoWorth.TooMixed => Phrase.Of("This can’t be estimated, because it differs too much from one window to the next."),
        _ => Phrase.Count(worth.Windows, $"Not known yet. It takes {LimitWorth.Needed} windows in which at least {LimitWorth.LeastUsed:0}% was used here while OmniGraft ran, and there is 1 so far.",
            $"Not known yet. It takes {LimitWorth.Needed} windows in which at least {LimitWorth.LeastUsed:0}% was used here while OmniGraft ran, and there are {Numbers.Count(worth.Windows):count} so far."),
    };

    private static string EarlyText(IReadOnlyList<EarlyReset> all, DateTimeOffset now) => all is not [.., var last] ? ""
        : Phrase.Count(all.Count, $"1 reset came before its time.", $"{Numbers.Count(all.Count):count} resets came before their time.") + " "
            + (all.Count == 1 ? Phrase.Of($"It was seen {Wording.At(last.At, now)} with {Wording.Within(last.LeftBefore, false)}, and was due {Wording.Due(last.Due, now)}.")
                : Phrase.Of($"The last one was seen {Wording.At(last.At, now)} with {Wording.Within(last.LeftBefore, false)}, and was due {Wording.Due(last.Due, now)}."))
            + (last.MayBeSaved ? " " + Phrase.Of("Using a saved reset would look the same.") : "") + (last.MayBePlan ? " " + Phrase.Of("A new plan would look the same.") : "");

    private static LimitLook WithPast(LimitLook look, LimitCase its, LimitFacts facts, DateTimeOffset now)
    {
        var past = facts.Past;
        look = look with { Early = EarlyText(facts.EarlyResets, now) };
        var early = past.Early > 0 ? Phrase.Count(past.Early, $"1 window that ended early is left out.", $"{Numbers.Count(past.Early):count} windows that ended early are left out.") : "";
        if (past.Windows.Count == 0)
            return look with { PastText = !its.IsKept ? NoHistory : Phrase.Of("No earlier window is known yet."), PastNote = early };
        var (all, shown) = (past.Windows, past.Windows.TakeLast(MostColumns).ToList());
        static string Full(double used) => Wording.Figure(100 - used, true);
        string OfAll() => Phrase.Count(all.Count, $"1 window", $"{Numbers.Count(all.Count):count} windows", "of which some were used up");
        var unsure = all.Count(w => w.IsAtLeast);
        return look with
        {
            Windows = shown.Select(w => new TokenBar(w.IsUsedUp ? Phrase.Of($"Until {Wording.At(w.Reset, now)}: all used") : w.IsAtLeast ? Phrase.Of($"Until {Wording.At(w.Reset, now)}: at least {Full(w.Used)} used")
                : Phrase.Of($"Until {Wording.At(w.Reset, now)}: {Full(w.Used)} used"), w.Used / 100)).ToList(),
            From = Wording.Capital(Wording.At(shown[0].Reset, now)), To = shown.Count > 1 ? Wording.Capital(Wording.At(shown[^1].Reset, now)) : "",
            PastText = all.Count == 1 ? all[0].IsAtLeast ? Phrase.Of($"1 earlier window is known: at least {Full(all[0].Used)} used.") : Phrase.Of($"1 earlier window is known: {Full(all[0].Used)} used.")
                : past.UsedUp == 0 ? Phrase.Count(all.Count, $"None of 1 window was used up.", $"None of {Numbers.Count(all.Count):count} windows were used up.") + " " + Phrase.Of($"In half of them, {Full(past.Half)} or more was used, and {Full(past.Fullest)} in the fullest.")
                : Phrase.Count(past.UsedUp, $"1 of {OfAll()} was used up.", $"{Numbers.Count(past.UsedUp):count} of {OfAll()} were used up.") + " " + Phrase.Of($"In half of them, {Full(past.Half)} or more was used."),
            PastNote = string.Join(" ", new[]
            {
                all.Count > shown.Count ? Phrase.Of($"The latest {Numbers.Count(shown.Count)} are drawn, and the figures are of all.") : "",
                unsure > 0 ? Phrase.Count(unsure, $"1 of them wasn’t read shortly before the reset and may have been fuller.", $"{Numbers.Count(unsure):count} of them weren’t read shortly before the reset and may have been fuller.") : "",
                early,
                Phrase.Of("Windows without use, or in which nothing was read, are missing."),
                facts.AreSure ? "" : Phrase.Of("The sign-in doesn’t say whose these readings are, so they may be of more than one person."),
            }.Where(t => t.Length > 0)),
        };
    }
}
