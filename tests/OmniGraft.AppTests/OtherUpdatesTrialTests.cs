using System.Diagnostics;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// <summary>With a real Antigravity whose version was lowered, only on a PC of GitHub that is thrown away afterwards.</summary>
public sealed class OtherUpdatesTrialTests
{
    [Fact]
    public async Task Two_real_Antigravities_are_closed_by_an_update_and_opened_again()
    {
        if (Environment.GetEnvironmentVariable("OMNIGRAFT_TRIAL") != "others" || Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;
        SynchronizationContext.SetSynchronizationContext(new OneThread());
        var backend = new LiveBackend();
        new AccountStore(AccountStore.DefaultRoot).Add(Provider.Antigravity, "work");
        var model = new MainModel(backend);
        await model.LoadAsync();
        var rows = model.AllRows.Where(r => r.Provider == Provider.Antigravity).ToList();
        foreach (var row in rows) { Console.WriteLine($"TRIAL opens {row.Name}: {(await model.OpenOneAsync(row))?.Invoke(true) ?? "fine"}"); await Task.Delay(12000); }
        await model.PollAsync();
        string Open() => string.Join(", ", backend.OpenAccounts([.. rows.Select(r => r.Account)]).Select(o => $"{o.Account.Name} {o.Main?.Id} version {o.Main?.Version}"));
        Console.WriteLine($"TRIAL open: {Open()}");
        Console.WriteLine($"TRIAL installed {backend.InstalledVersion(Provider.Antigravity)}, waiting {backend.WaitingVersion(Provider.Antigravity)}, processes {backend.AppProcesses(Provider.Antigravity).Count}, at work: {string.Join(", ", rows.Select(r => backend.HasWork(r.Account, default)))}");
        await model.LookForWaitingAsync();
        Console.WriteLine($"TRIAL warning: '{model.Groups.Single(g => g.Provider == Provider.Antigravity).Caution}'");
        var its = model.FollowerOf(Provider.Antigravity)!;
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "antigravity-updater", "pending");
        using var installer = Process.Start(new ProcessStartInfo(Path.Combine(folder, "Antigravity-x64.exe"), "--updated --force-run") { UseShellExecute = false })!;
        var since = Stopwatch.StartNew();
        for (var was = ""; since.Elapsed < TimeSpan.FromSeconds(120) && !(its.Text.Length > 0 && its.Settled.IsCompleted); await Task.Delay(1000))
            if ($"{Open()} | installed {backend.InstalledVersion(Provider.Antigravity)} | says '{its.Text}'" is var now && now != was) Console.WriteLine($"TRIAL {since.Elapsed.TotalSeconds:0} s: {was = now}");
        Console.WriteLine($"TRIAL afterwards: {Open()} | says '{its.Text}', still waiting: {backend.WaitingVersion(Provider.Antigravity)}");
    }
}
