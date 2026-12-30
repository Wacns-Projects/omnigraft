using System.Diagnostics;
using OmniGraft.Core;

namespace OmniGraft.App;

/// How a newer Claude is looked for and installed, when the person asks for it.
internal partial interface IBackend
{
    /// False for a copy with a folder of its own, such as for a trial, which leaves the person's Claude alone.
    bool CanInstallClaude { get; }
    Task<ClaudeOffer> NewestClaudeAsync(CancellationToken cancel);
    /// Downloads it and hands back what installs it once every Claude is closed. Deletes the download afterwards.
    Task<IClaudePackage> GetClaudeAsync(ClaudeOffer offer, IProgress<int> progress, CancellationToken cancel);
    /// False for the .exe version, which is updated in a terminal that the person sees.
    bool CanUpdateClaudeQuietly { get; }
    /// Whether a session or a task of Claude goes on in any account, or may do so.
    /// Before the first one is closed, a Claude that isn't in the list counts too, as it would stay open. Closed: those that are closed already, or null before.
    bool ClaudeIsAtWork(IReadOnlyList<Account> accounts, IReadOnlyCollection<Account>? closed);
    /// How long nobody has used the keyboard or the mouse.
    TimeSpan UnusedFor { get; }
}

internal interface IClaudePackage : IDisposable
{
    /// Throws what Windows said when it isn't installed. Without mayAsk, nothing is asked on the screen.
    Task InstallAsync(bool mayAsk);
    /// False when something has cleaned it up meanwhile.
    bool IsThere { get; }
}

internal sealed partial class LiveBackend
{
    public bool CanInstallClaude => ClaudePolicy.OfThisPerson() is not null && Apps.FindDesktop(Provider.Claude) is not null;
    public Task<ClaudeOffer> NewestClaudeAsync(CancellationToken cancel) => ClaudeInstall.NewestAsync(cancel);

    public bool CanUpdateClaudeQuietly => ClaudeInstall.Package() is not null;
    public bool ClaudeIsAtWork(IReadOnlyList<Account> accounts, IReadOnlyCollection<Account>? closed) => ClaudeWork.IsGoing(accounts, DateTimeOffset.Now, closed)
        || closed is null && (Apps.FindDesktop(Provider.Claude) is not { } app || Running.HasOther([.. accounts.Where(a => a.Provider == Provider.Claude)], Running.Snapshot(), app));
    public TimeSpan UnusedFor => SessionWindow.UnusedFor();

    public async Task<IClaudePackage> GetClaudeAsync(ClaudeOffer offer, IProgress<int> progress, CancellationToken cancel)
    {
        // The .exe version is known to winget, which downloads and checks it in a terminal that the person sees.
        if (ClaudeInstall.Package() is not { } installed) return new WithWinget();
        await Task.Run(ForgetOldDownloads, cancel);
        var package = new Downloaded(Directory.CreateTempSubdirectory(Named).FullName);
        try
        {
            await ClaudeInstall.DownloadAsync(offer, package.File, progress, cancel);
            await Task.Run(() => ClaudeInstall.Check(package.File, installed, offer.Version), cancel);
            return package;
        }
        catch { package.Dispose(); throw; }
    }

    private const string Named = "OmniGraft Claude ";
    /// What stayed behind when OmniGraft or the PC stopped in the middle.
    private static void ForgetOldDownloads()
    {
        foreach (var folder in new DirectoryInfo(Path.GetTempPath()).EnumerateDirectories(Named + "*"))
            if (!Files.IsLink(folder.FullName) && DateTime.UtcNow - folder.CreationTimeUtc > TimeSpan.FromDays(1)) new Downloaded(folder.FullName).Dispose();
    }

    private sealed class Downloaded(string folder) : IClaudePackage
    {
        public string File { get; } = Path.Combine(folder, "Claude.msix");
        public Task InstallAsync(bool mayAsk) => ClaudeInstall.InstallAsync(File, mayAsk);
        public bool IsThere => System.IO.File.Exists(File);
        public void Dispose()
        {
            try { Directory.Delete(folder, recursive: true); }
            // Windows empties the folder for temporary files.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private sealed class WithWinget : IClaudePackage
    {
        public async Task InstallAsync(bool mayAsk)
        {
            using var terminal = Process.Start(Commands.UpdatingClaude(CommandPath)) ?? throw new GraftException(Phrase.Of("The terminal didn’t open."));
            await terminal.WaitForExitAsync();
        }
        public bool IsThere => true;
        public void Dispose() { }
    }
}

internal partial class DemoBackend
{
    public bool CanInstallClaude => !HasNoApps;
    public bool CanUpdateClaudeQuietly => !HasNoApps;
    public bool ClaudeIsAtWork(IReadOnlyList<Account> accounts, IReadOnlyCollection<Account>? closed) => true;
    public TimeSpan UnusedFor => TimeSpan.Zero;
    public Task<ClaudeOffer> NewestClaudeAsync(CancellationToken cancel) => throw new GraftException(Phrase.Of("The demo installs nothing."));
    public Task<IClaudePackage> GetClaudeAsync(ClaudeOffer offer, IProgress<int> progress, CancellationToken cancel) => throw new GraftException(Phrase.Of("The demo installs nothing."));
}

/// <summary>Installs a newer Claude with one button: looks which one is the newest, asks, downloads it, closes the open accounts, installs it and opens them again.
/// No Claude is ever stopped by force. Used from the UI thread only.</summary>
internal sealed partial class ClaudeInstaller(IBackend backend, MainModel model, CancellationToken quitting) : Observable
{
    private Func<string> says = () => "";
    private CancellationTokenSource? stop;
    private Task running = Task.CompletedTask;
    private bool isQuitting;
    /// Nobody waits longer than this for a download to stop, such as while a question is still open.
    private static readonly TimeSpan StopsWithin = TimeSpan.FromSeconds(5);

    /// What it does or what came of it. Asked for anew when names are hidden, as it can have one in it.
    public string Text => says();
    public bool IsBusy { get; private set { field = value; Changed(nameof(IsBusy)); Changed(nameof(CanBegin)); } }
    /// Only until the first account is closed.
    public bool CanStop => stop is not null;
    public bool CanBegin => !IsBusy && IsOffered;
    public bool IsOffered { get; private set { if (field == value) return; field = value; Changed(nameof(IsOffered)); Changed(nameof(CanBegin)); } }

    public async Task LookAsync() => IsOffered = await Task.Run(() => backend.CanInstallClaude);
    public void NamesChanged() => Changed(nameof(Text));
    public void Stop() => stop?.Cancel();
    /// From the first account that is closed until the last is open again, OmniGraft has to stay.
    public bool HoldsQuit => IsBusy && !CanStop;

    /// Stops a download, or finishes what can't be stopped any more, so that no account stays closed. Nothing begins after it.
    public async Task QuitAsync()
    {
        isQuitting = true;
        if (HoldsQuit) { await running; return; }
        Stop();
        await Task.WhenAny(running, Task.Delay(StopsWithin));
        Forget();
    }

    private void Say(Func<string> what) { says = what; Changed(nameof(Text)); }
    private void MayStop(CancellationTokenSource? with) { stop = with; Changed(nameof(CanStop)); }
    private IReadOnlyList<AccountRow> Open => [.. model.AllRows.Where(r => r is { Provider: Provider.Claude, IsOpen: true, Account.LimitsOnly: false })];

    public Task RunAsync(Func<string, bool> confirms) => IsBusy || isQuitting ? Task.CompletedTask : running = InstallNewestAsync(confirms);

    private async Task InstallNewestAsync(Func<string, bool> confirms)
    {
        IsBusy = true;
        using var ends = CancellationTokenSource.CreateLinkedTokenSource(quitting);
        try
        {
            MayStop(ends);
            Say(() => Phrase.Of("Looking for a newer Claude…"));
            var installed = (await Task.Run(backend.ClaudeVersions))?.Installed ?? throw new GraftException(Phrase.Of("The version of Claude on this PC can’t be read, so nothing was changed."));
            var offer = await backend.NewestClaudeAsync(ends.Token);
            if (offer.Version <= installed) { Say(() => Phrase.Of("This is the newest version.")); return; }
            var version = ClaudeVersions.Short(offer.Version);
            var agreed = Open;
            var sessions = await model.SessionsAsync(agreed);
            if (!confirms(Question(version, agreed, sessions))) { Say(() => ""); return; }
            ends.Token.ThrowIfCancellationRequested();
            Say(() => Phrase.Of($"Downloading Claude {version}…"));
            using var package = Take(offer.Version) ?? await backend.GetClaudeAsync(offer, new Progress<int>(p => { if (CanStop) Say(() => Phrase.Of($"Downloading Claude {version}: {p}%")); }), ends.Token);
            // The download takes minutes. What was opened or began meanwhile isn't closed without a word.
            while (true)
            {
                ends.Token.ThrowIfCancellationRequested();
                var open = Open;
                var atWork = await model.SessionsAsync(open);
                if (open.All(agreed.Contains) && atWork <= sessions) { agreed = open; break; }
                if (!confirms(Question(version, open, atWork, isHere: true))) throw new OperationCanceledException();
                (agreed, sessions) = (open, atWork);
            }
            ends.Token.ThrowIfCancellationRequested();
            MayStop(null);
            await InstallAsync(package, agreed, offer.Version, version);
        }
        catch (OperationCanceledException) { Say(() => Phrase.Of("Stopped. Nothing was changed.")); }
        catch (Exception e) when (e is not OutOfMemoryException) { var problem = Problem.Describe(e, Phrase.Of("Claude couldn’t be updated.")); Say(() => problem); }
        finally { MayStop(null); IsBusy = false; }
    }

    /// Waits: something was in the way, so nothing was installed, and it may work at another time.
    private enum End { Installed, Waits, Failed }

    /// IsCalm is asked before each account is closed, and once more before the installation, when nobody is there to answer. It is given those that are closed. Then nothing may ask anything either. Hands back also how many accounts stayed closed.
    private async Task<(End End, int Left)> InstallAsync(IClaudePackage package, IReadOnlyList<AccountRow> rows, Version wanted, string version, Func<IReadOnlyCollection<Account>, Task<bool>>? isCalm = null)
    {
        var together = rows.Select(r => r.Account).ToList();
        List<AccountRow> closed = [];
        AccountRow? stays = null;
        var isDisturbed = false;
        string problem = "";
        async Task<bool> IsDisturbed() => isCalm is not null && !await isCalm([.. closed.Select(r => r.Account)]);
        try
        {
            Say(() => Phrase.Of("Closing Claude…"));
            foreach (var row in rows)
            {
                if (await IsDisturbed()) { isDisturbed = true; break; }
                if (await model.EndGentlyAsync(row)) closed.Add(row);
                else { stays = row; break; }
            }
            // Closing the last one can have taken a while.
            if (stays is null && !isDisturbed) isDisturbed = await IsDisturbed();
            if (stays is null && !isDisturbed)
            {
                Say(() => Phrase.Of($"Installing Claude {version}…"));
                await package.InstallAsync(mayAsk: isCalm is null);
                if ((await Task.Run(backend.ClaudeVersions))?.Installed is not { } its || its < wanted) problem = Phrase.Of("The newer version wasn’t installed.");
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException) { problem = Problem.Describe(e, Phrase.Of("Claude couldn’t be updated.")); }
        // Whatever happened, what was open comes back.
        List<AccountRow> left = [];
        if (closed.Count > 0) Say(() => Phrase.Of("Opening your accounts again…"));
        foreach (var row in closed) if (!model.AllRows.Contains(row) || await model.OpenOneAsync(row, together, asks: isCalm is null) is not null) left.Add(row);
        Say(() => string.Join(" ", new[]
        {
            isDisturbed ? Phrase.Of($"Claude {version} waits, as something began to work.") : stays is not null ? Phrase.Of($"{stays.FullName} is still open and may be asking you something, so nothing was installed. Check its window, then try again.") : problem.Length > 0 ? problem : Phrase.Of($"Claude {version} is installed."),
            left.Count > 0 ? Phrase.Count(left.Count, $"{MainModel.Listed([.. left.Select(r => r.Name)])} is still closed.", $"{MainModel.Listed([.. left.Select(r => r.Name)])} are still closed.") : "",
        }.Where(t => t.Length > 0)));
        await model.PollAsync();
        return (isDisturbed || stays is not null ? End.Waits : problem.Length > 0 ? End.Failed : End.Installed, left.Count);
    }

    private static string Question(string version, IReadOnlyList<AccountRow> open, int sessions, bool isHere = false) => string.Join("\n\n", new[]
    {
        Phrase.Of($"Install Claude {version}?"),
        Phrase.Of(isHere ? "It is downloaded now. Something was opened or began since you were asked." : "It is downloaded from Anthropic first. That can take a few minutes, and you can go on working."),
        open.Count == 0 ? "" : Phrase.Count(open.Count, $"Then {MainModel.Listed([.. open.Select(r => r.Name)])} is closed, and opened again afterwards. A message that you haven’t sent yet can be lost.",
            $"Then {MainModel.Listed([.. open.Select(r => r.Name)])} are closed, and opened again afterwards. A message that you haven’t sent yet can be lost."),
        sessions == 0 ? "" : Phrase.Count(sessions, $"1 agent is at work or waits for an answer there. What runs in the app stops.", $"{Numbers.Count(sessions):count} agents are at work or wait for an answer there. What runs in the app stops."),
        Phrase.Of("Windows can ask for an administrator."),
    }.Where(t => t.Length > 0));
}
