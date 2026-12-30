using System.Reflection;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// <summary>With two real Claudes, only on a PC of GitHub that is thrown away afterwards.</summary>
public sealed class ClaudeQuietTrialTests
{
    /// The real PC, on which the installed version looks older until the installation has begun.
    public class Older : DispatchProxy
    {
        internal LiveBackend Its = null!;
        internal Func<bool> HasBegun = () => false;
        protected override object? Invoke(MethodInfo? method, object?[]? given)
        {
            if (method!.Name == "get_UnusedFor") return TimeSpan.FromHours(1);
            var answer = method.Invoke(Its, BindingFlags.DoNotWrapExceptions, null, given, null);
            return method.Name == "ClaudeVersions" && answer is ClaudeVersions its && !HasBegun() ? its with { Installed = new(1, 0, 0, 0) } : answer;
        }
    }

    [Fact]
    public async Task Two_real_Claudes_are_closed_updated_and_opened_again()
    {
        if (Environment.GetEnvironmentVariable("OMNIGRAFT_TRIAL") != "quiet" || Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;
        SynchronizationContext.SetSynchronizationContext(new OneThread());
        var backend = DispatchProxy.Create<IBackend, Older>();
        ((Older)(object)backend).Its = new();
        Console.WriteLine($"TRIAL stopped by the button: {await backend.StopClaudeUpdatesAsync()}");
        var ahead = TimeSpan.Zero;
        new AccountStore(AccountStore.DefaultRoot).Add(Provider.Claude, "work");
        var model = new MainModel(backend, () => DateTimeOffset.Now + ahead);
        ((Older)(object)backend).HasBegun = () => model.ClaudeInstaller.Text.StartsWith("Installing", StringComparison.Ordinal);
        await model.LoadAsync();
        foreach (var row in model.AllRows.Where(r => r.Provider == Provider.Claude).ToList()) { Console.WriteLine($"TRIAL opens {row.Name}: {(await model.OpenOneAsync(row))?.Invoke(true) ?? "fine"}"); await Task.Delay(12000); }
        await model.PollAsync();
        string Open() => string.Join(", ", model.AllRows.Where(r => r.IsOpen == true).Select(r => r.Name));
        List<int> Mains() => [.. backend.OpenAccounts([.. model.AllRows.Select(r => r.Account)]).Select(o => o.Main?.Id ?? 0).Order()];
        var before = Mains();
        Console.WriteLine($"TRIAL open: {Open()} as {string.Join(", ", before)}, stop: {backend.ClaudeStop()}, can: {backend.CanUpdateClaudeQuietly}, at work: {backend.ClaudeIsAtWork([.. model.AllRows.Select(r => r.Account)], false)}");
        model.UpdateClaudeQuietly = true;
        for (var i = 0; i < 12 && model.Settings.ClaudeTried.Length == 0; i++) { await model.ClaudeInstaller.LookQuietlyAsync(); ahead += TimeSpan.FromMinutes(1); Console.WriteLine($"TRIAL look {i}: {model.ClaudeInstaller.Text}"); await Task.Delay(2000); }
        await Task.Delay(8000);
        await model.PollAsync();
        Console.WriteLine($"TRIAL afterwards: {Open()} as {string.Join(", ", Mains())}, all new: {!Mains().Intersect(before).Any()}, tried: {model.Settings.ClaudeTried}, version {backend.ClaudeVersions()}");
    }
}
