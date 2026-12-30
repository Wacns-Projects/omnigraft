using OmniGraft.Core;

namespace OmniGraft.App;

/// Updates Claude without being asked, for somebody who chose that. All accounts share one program, and an update closes every one of them,
/// so it waits until nothing of Claude is at work in any account. Here nobody answers, so whatever would need an answer means that it waits.
internal sealed partial class ClaudeInstaller
{
    internal static readonly TimeSpan LooksEvery = TimeSpan.FromHours(6), AwayFor = TimeSpan.FromMinutes(10), TellsAfter = TimeSpan.FromDays(7);
    /// How often in a row, once a minute, nothing has to be at work.
    internal const int CalmLooks = 3;

    private ClaudeOffer? newest;
    private (ClaudeOffer Offer, IClaudePackage Package)? kept;
    private DateTimeOffset? looked, notBefore;
    private int calm;
    private bool looking;

    /// Called every minute.
    public async Task LookQuietlyAsync()
    {
        if (looking || IsBusy || isQuitting || quitting.IsCancellationRequested) return;
        looking = true;
        try { await StepAsync(); }
        catch (OperationCanceledException) { }
        // No connection, for example. Nothing was closed by then, and there is a next time.
        catch (Exception e) when (e is not OutOfMemoryException) { calm = 0; }
        finally { looking = false; }
    }

    private async Task StepAsync()
    {
        if (!model.UpdateClaudeQuietly || !IsOffered) { Forget(); calm = 0; return; }
        if (model.IsOffline || model.Now < notBefore) { calm = 0; return; }
        // While Claude updates itself, it wouldn't wait for anybody.
        if (!await Task.Run(() => backend.ClaudeStop() == ClaudeStopState.Stopped && backend.CanUpdateClaudeQuietly)) { calm = 0; return; }
        // Also after one without an answer, so that nobody is asked more often than that.
        if (!(looked is { } at && model.Now - at < LooksEvery && at <= model.Now))
        {
            (looked, newest) = (model.Now, null);
            newest = await backend.NewestClaudeAsync(quitting);
        }
        if (newest is not { } offer || (await Task.Run(backend.ClaudeVersions))?.Installed is not { } installed) return;
        var version = ClaudeVersions.Short(offer.Version);
        if (offer.Version <= installed) { Forget(); model.ClaudeIsNew(); return; }
        model.ClaudeWaits(version, TellsAfter);
        if (model.Settings.ClaudeTried == version || IsBusy || isQuitting) return;
        if (kept?.Offer.Version != offer.Version || !kept.Value.Package.IsThere) { if (!await Task.Run(() => backend.Metered) && !IsBusy && !isQuitting) await (running = FetchAsync(offer, version)); return; }
        if (!await IsCalmAsync()) { calm = 0; return; }
        if (++calm < CalmLooks) return;
        calm = 0;
        // The person can have pressed the button meanwhile.
        if (IsBusy || isQuitting || kept is null) return;
        await (running = InstallQuietlyAsync(offer, version));
    }

    private async Task FetchAsync(ClaudeOffer offer, string version)
    {
        Forget();
        IsBusy = true;
        using var ends = CancellationTokenSource.CreateLinkedTokenSource(quitting);
        try
        {
            MayStop(ends);
            Say(() => Phrase.Of($"Downloading Claude {version}…"));
            kept = (offer, await backend.GetClaudeAsync(offer, new Progress<int>(p => { if (CanStop) Say(() => Phrase.Of($"Downloading Claude {version}: {p}%")); }), ends.Token));
            Say(() => Phrase.Of($"Claude {version} is downloaded. It is installed once no account is at work."));
        }
        catch (OperationCanceledException) { Later(); Say(() => Phrase.Of("Stopped. Nothing was changed.")); }
        catch (Exception e) when (e is not OutOfMemoryException) { Later(); var problem = Problem.Describe(e, Phrase.Of("Claude couldn’t be updated.")); Say(() => problem); }
        finally { MayStop(null); IsBusy = false; }
    }

    private void Later() => notBefore = model.Now + LooksEvery;

    /// Nobody uses the PC, and nothing of Claude is at work. False also when that can't be told.
    /// Closed: those that OmniGraft has closed for it so far, or null before. What it does with them is no reason to wait.
    private async Task<bool> IsCalmAsync(IReadOnlyCollection<Account>? closed = null)
    {
        if (closed is null && !model.LeavesClaudeAlone) return false;
        var accounts = model.AllRows.Select(r => r.Account).ToList();
        try { return await Task.Run(() => backend.UnusedFor >= AwayFor && !backend.ClaudeIsAtWork(accounts, closed), quitting); }
        catch (Exception e) when (e is not OutOfMemoryException && (closed is not null || e is not OperationCanceledException)) { return false; }
    }

    private async Task InstallQuietlyAsync(ClaudeOffer offer, string version)
    {
        IsBusy = true;
        try
        {
            await model.PollAsync();
            if (!await IsCalmAsync() || isQuitting || !model.UpdateClaudeQuietly) return;
            // Before the first window closes, so that one that fails isn't tried again and again.
            if (!model.TriesClaude(version)) return;
            var package = kept!.Value.Package;
            var (end, left) = await InstallAsync(package, Open, offer.Version, version, IsCalmAsync);
            if (end is End.Waits) { model.TriesClaude(""); Later(); }
            else Forget(says: false);
            if (end is End.Installed) model.ClaudeIsNew();
            if (end is not End.Waits || left > 0) model.TellOfClaude(end is End.Installed, version, left);
        }
        finally { IsBusy = false; }
    }

    /// What is downloaded goes, as it is large.
    private void Forget(bool says = true)
    {
        if (kept is not { } old) return;
        kept = null;
        old.Package.Dispose();
        if (says) Say(() => "");
    }

    /// The one that waits already, so that it isn't downloaded twice. It is the caller's then.
    private IClaudePackage? Take(Version version)
    {
        if (kept is not { } its || its.Offer.Version != version) return null;
        kept = null;
        return its.Package;
    }
}
