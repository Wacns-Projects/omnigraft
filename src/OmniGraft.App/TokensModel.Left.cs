namespace OmniGraft.App;

/// What was chosen over an update that is installed while the window is left behind others.
internal sealed partial class TokensModel
{
    /// Null when a day is being typed, when it says what came of erasing the counts, or when more was chosen than is worth keeping.
    internal LeftUsage? Noted()
    {
        const int most = 300;
        if (DateProblem.Length > 0 || answer.Length > 0 || models.Count + projects.Count > most) return null;
        return new() { Period = period, From = ownFrom, To = ownTo, Split = split, ByPrice = byPrice, AllLines = allLines, Models = [.. models], Projects = [.. projects], Chat = openChat ?? "" };
    }

    /// Once everything was counted. What isn't there any more is left out, as after any other count, and what the person chose since before stays.
    internal Task PutBackAsync(LeftPage left, LeftUsage? before)
    {
        if (left.Usage is not { } its) return Task.CompletedTask;
        // One choice: the days belong to the period.
        if (before is not null && (period, ownFrom, ownTo) == (before.Period, before.From, before.To))
        {
            if (Enum.IsDefined(its.Period)) period = its.Period;
            if (its.From >= Oldest && its.From <= its.To && its.To <= now().LocalDateTime.Date.AddYears(1)) own = (ownFrom, ownTo) = (its.From.Date, its.To.Date);
        }
        if (split == before?.Split && Enum.IsDefined(its.Split)) split = its.Split;
        if (account == Every && AccountChoices.Any(a => a.Key == left.Account)) account = left.Account;
        if (byPrice == before?.ByPrice) byPrice = its.ByPrice;
        (allLines, filterOpen) = (allLines || its.AllLines, filterOpen || left.ShowsFilters);
        if (openChat is null && its.Chat.Length > 0) openChat = its.Chat;
        if (models.Count == 0) models.UnionWith(its.Models);
        if (projects.Count == 0) projects.UnionWith(its.Projects);
        Changed("");
        return ShowAsync();
    }
}
