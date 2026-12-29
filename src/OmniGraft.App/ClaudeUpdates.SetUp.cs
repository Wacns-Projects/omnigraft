using OmniGraft.Core;

namespace OmniGraft.App;

/// The .exe version of Claude. An update there ends only the account in which the person chose it, and opens the main Claude instead. The others go on in the old version.
internal sealed partial class ClaudeUpdates
{
    /// Before are the accounts that were open together with it.
    private sealed record SetUpExit(ClaudeExit Exit, ClaudeMain Main, IReadOnlyList<Account> Before);
    private readonly List<SetUpExit> setUps = [];

    private async Task SettleSetUpAsync()
    {
        var (exit, main, before) = setUps[0];
        try
        {
            mainByHand = false;
            Version? to = null;
            while (wanted() && (to = await Task.Run(() => backend.ClaudeUpdatedTo(main, exit.At), stop.Token)) is null && now() - exit.At <= SquirrelRestart.LooksFor) await Wait(LooksEvery, stop.Token);
            if (to is null) return;
            while (now() < exit.At + ClaudeUpdate.OpensAfter || working) await Wait(LooksEvery, stop.Token);
            // Without knowing what is open, nothing may be opened.
            while (!await LookAsync(again: true)) { if (now() - exit.At > OpensWithin) return; await Wait(LooksEvery, stop.Token); }
            // The person can have opened it, turned this off or removed the account.
            if (IsOpen(exit.Account) || !wanted() || rowOf(exit.Account) is null) return;
            // Those that still wait were open with them before.
            together = waiting.Count == 0 ? before : [.. together, .. before];
            problem = "";
            await OpenAsync([exit.Account], byHand: false);
            var its = mainByHand || before.Any(a => a.IsDefault) ? null : open.FirstOrDefault(r => r.Account.IsDefault && r.Main.Started > exit.At);
            var left = closed.Append(exit.Account).DistinctBy(a => a.DataDir).Where(a => !IsOpen(a) && rowOf(a) is not null).ToList();
            Show(to, IsOpen(exit.Account) ? [exit.Account] : [], left, its);
            if (Text.Length > 0 && !closed.Any(IsWaiting)) Told?.Invoke();
        }
        finally { if (setUps.Count > 0) setUps.RemoveAt(0); }
    }
}
