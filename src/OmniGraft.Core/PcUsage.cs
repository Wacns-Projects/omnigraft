using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>A limit as another device gets it. Left is in percent.</summary>
public sealed record PcLimit(string Name, double Left, DateTimeOffset? Resets);

/// <summary>An account of a PC. Tokens and cost are those of the last 30 days on that PC, the limits those of the account wherever it is used.</summary>
public sealed record PcAccount(string App, string Name, string? Plan, DateTimeOffset? Read, IReadOnlyList<PcLimit> Limits, long Tokens, double Cost);

/// <summary>What one PC knows about its accounts, for the person's other devices. No email address, folder or conversation is in it.</summary>
public sealed record PcUsage(string Pc, DateTimeOffset At, IReadOnlyList<PcAccount> Accounts)
{
    public const int Days = 30;
    private const int Most = 200, Largest = 1 << 20;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// From what OmniGraft last read and counted. Nothing is asked for it.
    public static PcUsage Of(string root, DateTimeOffset now)
    {
        var (all, gate, shown, log) = (new AccountStore(root).All(), new ReadGate(root, () => now), new LastFigures(root).Load(), new TokenLog(root, () => now));
        TokenChoices? choices = null;
        // Then only the limits are told.
        try { choices = TokenChoices.Load(root); } catch (GraftException) { }
        var from = now.AddDays(-Days);
        var used = choices is null or { Off: true } ? null : TokenCopies.Once(all.SelectMany(a => (log.Look(a)?.Uses ?? []).Where(u => u.At >= from).Select(u => (a, u)))).ToLookup(u => Figures.KeyOf(u.From), u => u.Use);
        var prices = choices is null ? null : new PriceTable(choices);
        var said = new List<PcAccount>();
        foreach (var account in all)
        {
            var signIn = account.Paused || !AppParts.HasLimits(account.Provider) ? null : SignIn.Read(account) with { Organisation = Usage.OrganisationMark(account) };
            var last = signIn is null or { SignedIn: false } ? null : LastReading.Newest(account, signIn, gate, shown).Reading;
            var sum = TokenSum.Of(used?[Figures.KeyOf(account)] ?? [], prices);
            if (last is null && sum.Total == 0) continue;
            said.Add(new(Providers.Key(account.Provider), SentNames.Of(account, all), last?.Plan, last?.Read,
                [.. (last?.Limits ?? []).Where(l => Figures.StillHolds(l, last!.Read, now)).Select(l => new PcLimit(l.Name, l.Remaining, l.Resets))], sum.Total, Math.Round(sum.Cost, 2)));
        }
        return new(Environment.MachineName, now, said);
    }

    private static Provider? AppOf(string word)
    {
        try { return Providers.Parse(word); }
        catch (GraftException) { return null; }
    }

    public string Written() => JsonSerializer.Serialize(this, Json);

    /// What another PC wrote, or null. Whoever can write there could write anything, so only plain words and sensible numbers are taken.
    public static PcUsage? Read(string text)
    {
        if (text.Length > Largest) return null;
        PcUsage? its;
        try { its = JsonSerializer.Deserialize<PcUsage>(text, Json); }
        catch (JsonException) { return null; }
        if (its is not { Pc: not null, Accounts: { Count: <= Most } accounts } || McpAnswers.Plain(its.Pc, "") is not { Length: > 0 } pc) return null;
        var read = new List<PcAccount>();
        foreach (var a in accounts)
        {
            if (a is not { App: not null, Name: not null, Limits: { Count: <= Most } limits, Tokens: >= 0 and <= 100_000_000_000_000, Cost: >= 0 and <= 1e12 } || AppOf(a.App) is not { } app || !double.IsFinite(a.Cost)) return null;
            if (limits.Any(l => l is not { Name: not null, Left: >= 0 and <= 100 })) return null;
            read.Add(a with
            {
                App = Providers.Key(app), Name = McpAnswers.Plain(a.Name, "account"), Plan = a.Plan is null ? null : McpAnswers.Plain(a.Plan, ""),
                Limits = [.. limits.Select(l => l with { Name = McpAnswers.Plain(l.Name, "Limit") })],
            });
        }
        return its with { Pc = pc, Accounts = read };
    }
}
