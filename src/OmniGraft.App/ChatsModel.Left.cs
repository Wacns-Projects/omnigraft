namespace OmniGraft.App;

/// The list over an update that is installed while the window is left behind others.
internal sealed partial class ChatsModel
{
    /// The person stopped the search, or let it go on in the helper agents, or the words wait until names are shown again. A new start couldn't put that back.
    /// The same goes for what a link led to.
    internal bool IsPartlySearched => unfound.Length > 0 || stopped || amongHelpers || aside.Length > 0;

    /// Once everything was read. Ends when the search has.
    internal async Task PutBackAsync(LeftPage left)
    {
        if (account == Every && AccountChoices.Any(a => a.Key == left.Account)) Account = left.Account;
        if (view == Current && ViewChoices.Any(v => v.Key == left.Part)) View = left.Part;
        if (left.Search.Length == 0 || search.Length > 0) return;
        Search = left.Search;
        await SearchNowAsync();
    }
}
