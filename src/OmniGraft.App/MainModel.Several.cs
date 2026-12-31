using OmniGraft.Core;

namespace OmniGraft.App;

/// One account after another, for what is done with several of them. Each answer says what went wrong, without the name of the account, or nothing. It is asked for
/// whenever it is shown: a sentence of ours stays whole while names are hidden, and what comes from outside goes through HiddenNames (Problem.Describe).
internal sealed partial class MainModel
{
    private static string AtWork(bool alone = false) => Phrase.Of(alone ? "It is being opened or closed. Try again in a moment." : "it is being opened or closed. Try again in a moment.");

    /// What is under way for several accounts, and what came of it.
    public SeveralWork Several => field ??= new(this);

    /// Before the app quits. The account in hand is finished first.
    public Task QuitWhenDoneAsync()
    {
        if (Several.HoldsQuit) Say(() => Phrase.Of("OmniGraft quits as soon as it is done with the account it is working on."));
        else if (Backup.IsErasing) Say(() => Phrase.Of("OmniGraft quits as soon as the account it is erasing is in the Recycle Bin."));
        else if (ClaudeInstaller.HoldsQuit) Say(() => Phrase.Of("OmniGraft quits as soon as Claude is updated and your accounts are open again."));
        else if (HoldsPages) Say(() => Phrase.Of("OmniGraft quits as soon as Kimi’s web page has ended."));
        // Also without one that is seen here, as nothing may start any more.
        return Task.WhenAll(Several.QuitAsync(), Backup.QuitAsync(), ClaudeInstaller.QuitAsync(), Task.Run(backend.StopKimiPages));
    }

    /// Asks the app to end, and stops one that only hides its window. Null for a problem means that it was done as far as anyone can tell.
    /// Gently only asks that one once more, and stops nothing.
    private async Task<(CloseResult Result, Exception? Problem)> EndAsync(AccountRow row, bool gently = false)
    {
        (row.Closes, row.Busy) = (true, true);
        FollowerOf(row.Provider)?.Closes(row.Account);
        try
        {
            var result = await Task.Run(() => backend.Close(row.Account));
            if (gently && result == CloseResult.Hidden) result = await Task.Run(() => backend.AskToEnd(row.Account)) ? CloseResult.Closed : CloseResult.StillOpen;
            // A ChatGPT that is signed out does not answer at all. It has no unsaved files to ask about.
            if (!gently && (result == CloseResult.Hidden || result == CloseResult.StillOpen && row.Account.Provider == Provider.ChatGpt))
            {
                await Task.Run(() => backend.Quit(row.Account));
                Log(new(LogEvent.Closed, row.Account));
                return (CloseResult.Closed, null);
            }
            if (result == CloseResult.StillOpen) FollowerOf(row.Provider)?.StaysOpen(row.Account);
            else if (result == CloseResult.Closed) Log(new(LogEvent.Closed, row.Account));
            return (result, null);
        }
        catch (Exception e) { FollowerOf(row.Provider)?.StaysOpen(row.Account); return (CloseResult.StillOpen, e); }
        finally { (row.Closes, row.Busy) = (false, false); }
    }

    private async Task<Reason?> CloseNowAsync(AccountRow row, bool gently = false) => await EndAsync(row, gently) switch
    {
        (_, { } e) => alone => Problem.Describe(e, Phrase.Of(alone ? "It couldn’t be closed." : "it couldn’t be closed.")),
        (CloseResult.StillOpen, _) => StillOpen,
        _ => null,
    };

    /// Asks it to end, also an app's own account, and never stops it by force. False when it is still there.
    internal async Task<bool> EndGentlyAsync(AccountRow row)
    {
        if (row.Busy) return false;
        (row.Closes, row.Busy) = (true, true);
        FollowerOf(row.Provider)?.Closes(row.Account);
        var ended = false;
        try { ended = await Task.Run(() => backend.AskToEnd(row.Account)); }
        catch (Exception e) when (e is not OutOfMemoryException) { }
        finally { (row.Closes, row.Busy) = (false, false); }
        if (ended) { row.IsOpen = false; Log(new(LogEvent.Closed, row.Account)); }
        else FollowerOf(row.Provider)?.StaysOpen(row.Account);
        return ended;
    }

    private static string StillOpen(bool alone = false) => Phrase.Of(alone ? "It is still open. It may be asking you something: check its window. To stop it anyway, choose Quit in its menu."
        : "it is still open. It may be asking you something: check its window. To stop it anyway, choose Quit in its menu.");

    internal async Task<Reason?> CloseOneAsync(AccountRow row) => row.Busy ? AtWork : await CloseNowAsync(row);

    /// Closes it and opens it again. One that is still there would only be brought forward, so Windows is asked first whether it has ended.
    /// Together are the accounts that were open just before, beside which it may open again without a question.
    internal async Task<Reason?> RestartOneAsync(AccountRow row, IReadOnlyList<Account> together, Func<Task> wait, bool gently = false)
    {
        if (row.Busy) return AtWork;
        // The person can have closed it since they were asked.
        if (await IsOpenAsync(row) == false) return alone => Phrase.Of(alone ? "It was closed already, so it wasn’t started." : "it was closed already, so it wasn’t started.");
        if (row.Busy) return AtWork;
        try
        {
            if (await CloseNowAsync(row, gently) is { } problem) return alone => $"{problem(alone)} {Phrase.Of("It wasn’t started again.")}";
            // Until it is open again, nobody may remove, rename or open it here.
            row.Busy = true;
            for (var i = 0; ; i++)
            {
                var isOpen = await IsOpenAsync(row);
                if (isOpen == false) break;
                if (i == 4) return alone => Phrase.Of(isOpen != true ? "Windows doesn’t say whether it has closed, so it wasn’t started again."
                    : alone ? "It is still open, so it wasn’t started again." : "it is still open, so it wasn’t started again.");
                await wait();
            }
            row.IsOpen = false;
            // A command can have removed it meanwhile, and opening would make its folder again.
            await LoadAsync();
            if (!AllRows.Contains(row)) return alone => Phrase.Of(alone ? "It was closed. It isn’t in the list any more, so it wasn’t started again." : "it was closed. It isn’t in the list any more, so it wasn’t started again.");
            return await OpenNowAsync(row, together) is { } failed ? alone => $"{Phrase.Of(alone ? "It was closed." : "it was closed.")} {failed(alone: true)}" : null;
        }
        finally { row.Busy = false; }
    }

    /// Null when Windows doesn't say.
    private async Task<bool?> IsOpenAsync(AccountRow row)
    {
        try { return (await Task.Run(() => backend.OpenAccounts([row.Account]))).Any(o => o.Account.Provider == row.Provider && o.Account.DataDir == row.Account.DataDir); }
        catch (Exception e) when (e is not OutOfMemoryException) { return null; }
    }

    internal async Task<Reason?> OpenOneAsync(AccountRow row, IReadOnlyList<Account>? together = null, bool asks = true)
    {
        if (row.Busy) return AtWork;
        row.Busy = true;
        try { return await OpenNowAsync(row, together, asks); }
        finally { row.Busy = false; }
    }

    /// Without asks, one that would need an answer stays closed.
    private async Task<Reason?> OpenNowAsync(AccountRow row, IReadOnlyList<Account>? together, bool asks = true)
    {
        if (row.IsInTerminal) return await OpenTerminalAsync(row) is { } why ? _ => why : null;
        try
        {
            RefuseWhileErasing(row.Account);
            if (await Task.Run(() => backend.OpenQuestion(row.Account, together)) is { } question && !(asks && ConfirmOpen(question)))
                return !asks ? alone => Phrase.Of(alone ? "It stays closed, because an open account has some of the same conversations." : "it stays closed, because an open account has some of the same conversations.")
                    : alone => Phrase.Of(alone ? "It stays closed, as you chose." : "it stays closed, as you chose.");
            if (row.IsOpen != true) FollowerOf(row.Provider)?.OpensByHand(row.Account);
            await LaunchAsync(row.Account);
            Log(new(LogEvent.Opened, row.Account));
            return null;
        }
        catch (Exception e) { return alone => Problem.Describe(e, Phrase.Of(alone ? "It couldn’t be opened." : "it couldn’t be opened.")); }
    }

    /// What to know about an account that opens, once for each.
    internal async Task<string?> CautionAsync(AccountRow row)
    {
        try { return await Task.Run(() => backend.Warning(row.Account)) is { } warning && warned.Add(row) ? warning : null; }
        catch (Exception e) when (e is not OutOfMemoryException) { return null; }
    }

    /// When it was read and got figures before the work began. Later ones came with another entry of the same account, so it isn't read again.
    internal async Task<Reason?> ReadOneAsync(AccountRow row, DateTimeOffset? lastRead, DateTimeOffset? lastSuccess)
    {
        if (row.IsRefreshing) return _ => Phrase.Of("it is being refreshed already.");
        if (row.LastSuccess > (lastSuccess ?? DateTimeOffset.MinValue)) return null;
        if (row.UsageFailed && row.LastRead > (lastRead ?? DateTimeOffset.MinValue) && row.OwnNote.Length > 0) return SeveralWork.Same(row.OwnWords);
        if (await RefreshOneAsync(row)) return null;
        if (row.Asked.Length > 0) return SeveralWork.Same(row.AskedWords);
        return row.SignIn is { SignedIn: false } ? _ => Phrase.Of("Not signed in.") : row.OwnNote.Length > 0 ? SeveralWork.Same(row.OwnWords) : _ => Phrase.Of("its usage couldn’t be read.");
    }

    internal async Task<Func<string>?> CheckOneAsync(AccountRow row, bool checks) =>
        await TryDescribeAsync(row, null, row.Account.Note ?? "", !checks, row.Account.ReadFrom);

    /// Tags are read again first, as the list can be from when that failed. Null for the colour leaves it, and "" takes it away.
    internal async Task<Reason?> LabelOneAsync(AccountRow row, IReadOnlyList<string> add, IReadOnlyList<string> remove, string? colour)
    {
        if (add.Count + remove.Count > 0)
        {
            IReadOnlyList<string> saved;
            try { saved = await TagsOfAsync(row); }
            catch (Exception e) { return _ => Problem.Describe(e, Phrase.Of("its tags couldn’t be read, so nothing was changed.")); }
            List<string> wanted = [.. saved.Where(t => !remove.Contains(t, AccountTags.Same)), .. add.Where(t => !saved.Contains(t, AccountTags.Same))];
            if (wanted.Count > ChatNote.MostTags) return _ => Phrase.Count(ChatNote.MostTags, $"an account has at most 1 tag. Nothing was changed.", $"an account has at most {Numbers.Count(ChatNote.MostTags):count} tags. Nothing was changed.");
            if (!wanted.SequenceEqual(saved) && await TryDescribeAsync(row, wanted.FirstOrDefault() ?? "", row.Account.Note ?? "", row.Account.Paused, row.Account.ReadFrom, [.. wanted.Skip(1)],
                shown: row.Account with { Group = saved.FirstOrDefault(), MoreTags = AccountTags.Join(saved.FirstOrDefault(), saved.Skip(1)) }) is { } problem) return SeveralWork.Same(problem);
        }
        return SeveralWork.Same(await TryMarkAsync(row, null, colour));
    }

    /// Its files stay.
    internal Task<Func<string>?> ForgetOneAsync(AccountRow row) => row.Busy ? Task.FromResult<Func<string>?>(() => AtWork()) : TryRemoveAsync(row, deleteFiles: false, says: false);

    /// How many sessions of these accounts work or wait for an answer. 0 also when that can't be told in time, as the question is right without it.
    internal async Task<int> SessionsAsync(IReadOnlyList<AccountRow> rows)
    {
        var all = Counted;
        try
        {
            var found = await Task.Run(() => backend.Agents(all, quitting.Token)).WaitAsync(TimeSpan.FromSeconds(3));
            return found.Count(a => a.State is AgentState.Waiting or AgentState.Working && rows.Any(r => r.Provider == a.Home.Provider && r.Account.DataDir == a.Home.DataDir));
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return 0; }
    }
}
