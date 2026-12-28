using System.Net.Http;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Shows under the heading of an app what its maker reports on its status page. A page that can't be read is not worth a word.</summary>
internal sealed class Faults(IBackend backend, IReadOnlyList<AppGroup> groups, Func<bool> isOn, Func<DateTimeOffset> now, CancellationToken stop)
{
    public static readonly TimeSpan AsksEvery = TimeSpan.FromMinutes(10);
    /// An answer older than this no longer tells how things are.
    private static readonly TimeSpan Holds = TimeSpan.FromMinutes(30);

    private readonly Dictionary<Provider, DateTimeOffset> asked = [];
    private readonly Dictionary<Provider, (IReadOnlyList<ServiceFault> Found, DateTimeOffset At)> answers = [];

    /// Called every minute while the window is on screen, and when it comes up. Asks only when it is time to.
    public async Task LookAsync()
    {
        Show();
        if (!isOn()) return;
        await Task.WhenAll(groups.Where(g => g.HasRows && ServiceStatus.AddressOf(g.Provider) is not null).Select(g => g.Provider).ToList().Select(AskAsync));
    }

    private async Task AskAsync(Provider app)
    {
        // The timer isn't exact, and a second too early must not cost a whole minute.
        if (asked.TryGetValue(app, out var last) && (now() - last).Duration() < AsksEvery - TimeSpan.FromSeconds(5)) return;
        asked[app] = now();
        try
        {
            if (await Task.Run(() => backend.ReadFaults(app, stop), stop) is { } found) answers[app] = (found, now());
        }
        // No server was reached, such as right after sleep, so the next look tries again.
        catch (HttpRequestException) { asked.Remove(app); }
        catch (Exception e) when (e is not OutOfMemoryException) { }
        Show();
    }

    /// Also right after the choice in Settings.
    public void Show()
    {
        foreach (var group in groups)
            group.Fault = isOn() && answers.TryGetValue(group.Provider, out var answer) && (now() - answer.At).Duration() < Holds ? Say(group.Provider, answer.Found, now()) : "";
    }

    internal static string Say(Provider app, IReadOnlyList<ServiceFault> faults, DateTimeOffset now)
    {
        if (faults.Count == 0) return "";
        var first = faults[0];
        var (maker, more) = (ServiceStatus.MakerOf(app), faults.Count - 1);
        var said = first.Since is { } since ? first.MayBeFixed ? Phrase.Of($"{maker} reports a fault since {Wording.At(since, now)} that may be fixed by now") : Phrase.Of($"{maker} reports a fault since {Wording.At(since, now)}")
            : first.MayBeFixed ? Phrase.Of($"{maker} reports a fault that may be fixed by now") : Phrase.Of($"{maker} reports a fault");
        if (first.Title.Length > 0) said = $"{said}: {Phrase.Apart(first.Title)}";
        return more > 0 ? Phrase.Count(more, $"{said} (and 1 more)", $"{said} (and {Numbers.Count(more):count} more)") : said;
    }

    private static string PageFor(Provider app) => Phrase.Of($"{new Uri(ServiceStatus.AddressOf(app)!).Host} for {Providers.Label(app)}");
    /// For Settings, from the same addresses that are asked. The docs have them in full.
    public static string Note => Phrase.Of($"Every 10 minutes while the list of accounts is on screen, OmniGraft reads the makers’ public pages {string.Join(Phrase.Comma, ServiceStatus.Apps.SkipLast(1).Select(PageFor))} and {PageFor(ServiceStatus.Apps[^1])}, each only while the list has an account of that app. Nothing about you or your accounts is sent. Antigravity is left out, because Google’s public status pages cover only its edition for enterprises.");
}
