using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>The person's own order of the accounts, and their tags.</summary>
internal sealed partial class MainModel
{
    private readonly SemaphoreSlim moving = new(1);
    private string tag = "";

    /// Raised with what a screen reader should say about it.
    public event Action<AccountRow, string>? Moved;

    /// Goes past the next account on screen. Past one that is left out, nothing would be seen to happen.
    public Task MoveAsync(AccountRow row, bool up) => MoveAsync(row, () =>
    {
        var listed = Groups.First(g => g.Provider == row.Provider).Listed;
        var beside = listed.IndexOf(row) is >= 0 and var at ? listed.ElementAtOrDefault(up ? at - 1 : at + 1) : null;
        return beside is { IsExtra: true } ? (beside, !up) : null;
    });

    /// One after the other, and each looks where to go only when it is its turn, as the one before changes that.
    public async Task MoveAsync(AccountRow row, Func<(AccountRow Beside, bool After)?> where)
    {
        await moving.WaitAsync();
        try
        {
            if (!row.ShowsMove) return;
            if (where() is { } to && to.Beside != row && to.Beside.Provider == row.Provider)
            {
                try { await Task.Run(() => backend.Move(row.Account, to.Beside.Account, to.After)); }
                catch (Exception e) { Say(Problem.Describe(e, Phrase.Of("The account couldn’t be moved.")), true); return; }
                await LoadAsync();
            }
            var listed = Groups.First(g => g.Provider == row.Provider).Listed.Where(r => r.IsExtra).ToList();
            if (!listed.Contains(row)) return;
            var place = listed.IndexOf(row) + 1;
            (row.Placed, row.PlacedAt) = (LeavesOut ? Phrase.Of($"Place {place} of {listed.Count} shown") : Phrase.Of($"Place {place} of {listed.Count}"), now());
            Moved?.Invoke(row, LeavesOut ? Phrase.Of($"{row.Name}: place {place} of {listed.Count} shown") : Phrase.Of($"{row.Name}: place {place} of {listed.Count}"));
        }
        finally { moving.Release(); }
    }

    /// Under the mouse on the grip of an account.
    public string MoveHelp => Phrase.Of(LeavesOut ? "Drag to put accounts in your own order, or press Alt+Up and Alt+Down. It goes right beside the account you see there. Those left out keep their order."
        : "Drag to put accounts in your own order, or press Alt+Up and Alt+Down");
    /// Beside the choice, as the grips and Move up are gone then.
    public string SortNote => Settings.Sort == SortBy.MyOrder ? "" : Phrase.Of("To move accounts yourself, choose “My own order”.");

    /// Something is left out of the list.
    public bool LeavesOut => filter != Filter.All || tag.Length > 0 || search.Trim().Length > 0;
    /// Saved like the filter. Only accounts with it are shown.
    public string Tag { get => tag; set { if (value != tag) aside.Tag = ""; (tag, filter) = (value, Filter.All); KeepListed(); Changed(""); Arrange(); } }

    /// What the list shows, for one box: the name of a Filter, or # and a tag.
    public string? Shown
    {
        get => tag.Length > 0 ? "#" + tag : filter.ToString();
        // A list that is made again hands back null.
        set { if (value is null || value == Shown) return; if (value[0] == '#') Tag = value[1..]; else Filter = Enum.Parse<Filter>(value); }
    }

    public IReadOnlyList<Choice<string>> ShownChoices { get; private set; } = [];

    /// What was looked for when the names were hidden, as it can be one of them. Each is dropped when the person chooses another in its place, and not when a box only says again what it has.
    private (string Search, string Tag) aside = ("", "");
    private void PutAside(bool hides)
    {
        if (hides) (aside, search, tag) = ((search, tag), "", "");
        else
        {
            if (aside.Search.Length > 0) search = aside.Search;
            if (aside.Tag.Length > 0) tag = aside.Tag;
            aside = ("", "");
            // Before the accounts are there, what is in the file hasn't been read yet. Whoever calls this saves.
            if (wasListed) Settings.Listed = ToList;
        }
    }

    private void LookAtTags()
    {
        var tags = Sorted(Rows.SelectMany(r => r.Tags));
        // The last account with it is gone, or has it no more.
        if (tag.Length > 0)
        {
            tag = tags.FirstOrDefault(t => AccountTags.Same.Equals(t, tag)) ?? "";
            // Or it would come back by itself with an account that gets the tag much later.
            if (tag.Length == 0 && CanReadTags()) KeepListed();
        }
        List<Choice<string>> choices = [new(nameof(Filter.All), Phrase.Of("Every account")), new(nameof(Filter.Open), Phrase.Of("Open", "a state")), new(nameof(Filter.Low), Phrase.Of("Running low")),
            new(nameof(Filter.Plenty), Phrase.Of("Plenty left")), new(nameof(Filter.Attention), Phrase.Of("Needs attention")), .. tags.Select(t => new Choice<string>("#" + t, "#" + t))];
        // Made again only for another list, or it would close under the mouse every minute.
        if (!choices.SequenceEqual(ShownChoices)) { ShownChoices = choices; Changed(nameof(ShownChoices)); }
        Changed(nameof(Shown));
    }

    /// Accounts come without their tags when those can't be read, which says nothing about who has one.
    private bool CanReadTags()
    {
        if (AllRows.FirstOrDefault() is not { } row) return false;
        try { backend.TagsOf(row.Account); return true; }
        catch (Exception) { return false; }
    }

    private static List<string> Sorted(IEnumerable<string> tags) =>
        tags.Distinct(AccountTags.Same).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
    /// Every tag in use, to choose from.
    public IReadOnlyList<string> TagNames => Sorted(AllRows.SelectMany(r => r.Account.Tags));
    /// Throws when they can't be read.
    public Task<IReadOnlyList<string>> TagsOfAsync(AccountRow row) => Task.Run(() => backend.TagsOf(row.Account));
}
