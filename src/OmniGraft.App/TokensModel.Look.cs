using OmniGraft.Core;

namespace OmniGraft.App;

/// The closer look at one limit. Nothing of it is read or added up until a limit is chosen, and it goes by what was read and counted already.
internal sealed partial class TokensModel
{
    private const string NoLimit = "";
    private string lookAt = NoLimit;
    private bool lookChoosing;
    private int looks;

    /// What is known about a limit, but for the counts. Without one, there is no closer look.
    internal Func<Account, string, Task<LimitCase?>>? Story { get; init; }

    public IReadOnlyList<KeyValuePair<string, string>> LookChoices { get; private set; } = [new(NoLimit, Phrase.Of("Choose a limit"))];
    /// Also while the chosen limit has reset and no other runs, as its past is still known.
    public bool HasLooks => Story is not null && (HasReset || lookAt != NoLimit);
    public LimitLook? Look { get; private set; }
    public bool HasLook => Look is not null;
    /// A list that is being filled hands back null.
    public string? LookAt { get => lookChoosing ? null : lookAt; set { if (value is null || value == lookAt) return; lookAt = value; Changed(); Changed(nameof(HasLooks)); Changed(nameof(HasNoReset)); _ = LookAsync(); } }
    public bool LookByChat { get; set { Set(ref field, value); Changed(nameof(LookParts)); } }
    public IReadOnlyList<LimitPart> LookParts => (LookByChat ? Look?.Chats : Look?.Projects) ?? [];

    /// What the texts were made of, for a test.
    internal LimitFacts? Facts { get; private set; }
    /// What is being looked up now, for a test.
    internal Task Looking { get; private set; } = Task.CompletedTask;
    private Task LookAsync() => Looking = LookUpAsync();

    private static string LookKey(Account account, string label) => $"{Key(account)}\n{label}";
    /// The choice for a limit of the usual account, for the pictures. Null while there is none.
    internal string? LookKeyOf(Provider app, string label) =>
        accounts.Where(a => a.Provider == app && a.IsDefault).Select(a => LookKey(a, "")).SelectMany(k => LookChoices.Where(c => c.Key.StartsWith(k, StringComparison.Ordinal) && c.Key[k.Length..].Equals(label, StringComparison.OrdinalIgnoreCase))).FirstOrDefault().Key;
    private string LookName(Account account, string label) => $"{Title(account)}, {Wording.LimitName(label)}";

    /// The limits that run now, as in the list above it, and the chosen one. That leaves the other list at its reset until it is read again, or with the filter, and the choice stays.
    private void ListLooks()
    {
        List<KeyValuePair<string, string>> choices = [new(NoLimit, Phrase.Of("Choose a limit")), .. shownWindows.Select(w => KeyValuePair.Create(LookKey(w.Account, w.Label), LookName(w.Account, w.Label)))
            .Where(c => c.Key == lookAt || SinceReset.Any(l => l.Name == c.Value)).DistinctBy(c => c.Key)];
        if (choices.All(c => c.Key != lookAt))
        {
            if (accounts.FirstOrDefault(a => lookAt.StartsWith(LookKey(a, ""), StringComparison.Ordinal)) is { } its) choices.Add(new(lookAt, LookName(its, lookAt[LookKey(its, "").Length..])));
            else lookAt = NoLimit;
        }
        if (!choices.SequenceEqual(LookChoices))
        {
            // The box would lose its choice while its list changes.
            lookChoosing = true;
            Changed(nameof(LookAt));
            LookChoices = choices;
            Changed(nameof(LookChoices));
            lookChoosing = false;
        }
        Changed(nameof(LookAt));
        Changed(nameof(HasLooks));
        Changed(nameof(HasNoReset));
        _ = LookAsync();
    }

    /// With its counts, and why they aren't whole.
    private LimitEntry Counted(LimitEntry entry)
    {
        var key = Key(entry.Account);
        var its = entry with
        {
            Count = counted.GetValueOrDefault(key), Until = countedTo.GetValueOrDefault(key),
            Gap = !IsOn ? NoWorth.CountingOff : missing.Contains(key) && !away.Contains(key) ? NoWorth.NotCounted : countedTo.ContainsKey(key) ? NoWorth.None
                // Those of before are shown until then.
                : counting && ChoicesProblem.Length == 0 ? NoWorth.Counting : NoWorth.NotCounted,
        };
        return away.Contains(key) ? its.Lost() : its;
    }

    /// The same for a limit that nobody has to have chosen. Null when the account shows no such limit.
    private async Task<(LimitCase Case, LimitFacts Facts, PriceTable Prices, DateTimeOffset At)?> FactsOfAsync(Account account, string label)
    {
        if (Story is null || await Story(account, label) is not { } known) return null;
        // The folders the person added are in no list of accounts, and nothing says who was signed in there.
        var folders = accounts.Where(a => a.IsPlace && a.Provider == account.Provider).Select(a => new LimitEntry(a, null, null, null, null, []));
        known = known with { With = [.. known.With.Select(Counted)], Beside = [.. known.Beside.Concat(folders).Select(Counted)] };
        var (own, at) = (prices, now());
        return (known, await Task.Run(() => known.Look(own, at)), own, at);
    }

    /// Whether one percent of it seems to buy less or more than before, for a notification. Not when no plan or another one was named, or something else on this PC may have used it too.
    internal async Task<WorthChange?> ChangeOfAsync(Account account, string label) => await FactsOfAsync(account, label) is { Facts.Worth.Change: { IsOnePlan: true, IsAlone: true } change } ? change : null;

    private async Task LookUpAsync()
    {
        var turn = ++looks;
        var (made, facts) = ((LimitLook?)null, (LimitFacts?)null);
        if (Story is not null && lookAt != NoLimit)
        {
            var name = LookChoices.FirstOrDefault(c => c.Key == lookAt).Value ?? "";
            if (accounts.FirstOrDefault(a => lookAt.StartsWith(LookKey(a, ""), StringComparison.Ordinal)) is { } account)
            {
                (LimitCase Case, LimitFacts Facts, PriceTable Prices, DateTimeOffset At)? known = null;
                try { known = await FactsOfAsync(account, lookAt[LookKey(account, "").Length..]); }
                catch (Exception e) when (IsUnreadable(e)) { made = new(name) { UsedNote = App.Problem.Describe(e, Phrase.Of("The history couldn’t be read.")) }; }
                if (turn != looks) return;
                if (known is var (its, found, own, at)) (made, facts) = (LimitLook.Of(name, its, found, IsFiltered, Title, Folder, own.Choices, at), found);
            }
            made ??= new(name) { UsedNote = Phrase.Of("This limit isn’t shown now. It may be hidden in Settings, not be part of the account any more, or not have been read yet.") };
        }
        Facts = facts;
        // The same again would only take the place in it away.
        if (made is not null && Look is not null && made.IsSame(Look)) return;
        Look = made;
        foreach (var changed in new[] { nameof(Look), nameof(HasLook), nameof(LookParts) }) Changed(changed);
    }
}
