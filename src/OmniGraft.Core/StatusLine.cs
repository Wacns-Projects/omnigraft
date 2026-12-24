using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>The line at the bottom of Claude Code or agy, made from what they hand to the command they run for it:
/// https://code.claude.com/docs/en/statusline and https://antigravity.google/docs/cli/statusline. It never asks a service.</summary>
public static class StatusLine
{
    private const int Longest = 1 << 20;

    /// Claude Code clears the line when the command fails, and agy gives up on one that keeps failing, so it always ends well.
    public static async Task RunAsync(Stream input, Stream output)
    {
        try
        {
            using var late = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            using var all = new MemoryStream();
            var part = new byte[1 << 14];
            // The console's own stream can't be stopped once it waits, so only the waiting for it ends.
            while (await input.ReadAsync(part, CancellationToken.None).AsTask().WaitAsync(late.Token) is > 0 and var count)
                if (all.Length + count > Longest) return;
                else all.Write(part, 0, count);
            if (JsonFields.Parse(Encoding.UTF8.GetString(all.ToArray()).TrimStart('\uFEFF')) is not { ValueKind: JsonValueKind.Object } said) return;
            TokenChoices? choices = null;
            try { choices = TokenChoices.Load(AccountStore.DefaultRoot); } catch (GraftException) { }
            var columns = int.TryParse(Environment.GetEnvironmentVariable("COLUMNS"), out var set) ? set : said.Field("terminal_width").Number();
            await output.WriteAsync(Encoding.UTF8.GetBytes(Text(said, LastOfClaude, choices ?? new(), columns, DateTimeOffset.UtcNow)));
            await output.FlushAsync();
        }
        catch (Exception e) when (e is not OutOfMemoryException) { }
    }

    internal static string Text(JsonElement said, Func<LastReading?> lastOfClaude, TokenChoices choices, double? columns, DateTimeOffset now)
    {
        var isAgy = said.Field("product").Text() == "antigravity";
        var spent = said.Field("cost").Field(isAgy ? "total_usd" : "total_cost_usd").Number() ?? 0;
        var limits = (isAgy ? OfAgy(said.Field("quota")) : OfClaude(said.Field("rate_limits"))).Where(l => !(l.Resets <= now)).ToList();
        var parts = limits.Select(l => About(l, now, now)).ToList();
        // Claude Code knows them only after its first answer. With an answer and still none, it isn't used with a subscription.
        if (!isAgy && limits.Count == 0 && spent == 0 && lastOfClaude() is { } last
            && last.Limits.Where(l => !l.Extra && Figures.StillHolds(l, last.Read, now)).ToList() is { Count: > 0 } known)
            parts.AddRange([.. known.Select(l => About(l, last.Read, now)), $"read {LimitText.When(last.Read, now)}{(last.Source == LimitSource.App ? " with the Claude app's sign-in" : "")}"]);
        if (choices.Convert(spent) is >= 0.005 and var cost)
            parts.Add((choices.IsInDollars ? "$" : "") + cost.ToString("#,0.00", CultureInfo.InvariantCulture) + (choices.IsInDollars ? "" : " " + choices.Currency) + " at API prices");
        return Wrap(parts, columns);
    }

    private static string About(Limit limit, DateTimeOffset read, DateTimeOffset now)
    {
        var resets = limit.Resets is { } at ? LimitText.When(at, now) : null;
        return LimitText.Pace(limit, read, now) switch
        {
            "used up" => $"{limit.Name} used up" + (resets is null ? "" : $", resets {resets}"),
            "lasts" => $"{limit.Name} {LimitText.Left(limit)} left, lasts until {resets}",
            var pace => $"{limit.Name} {LimitText.Left(limit)} left" + (pace is null ? "" : $", {pace}") + (resets is null ? "" : $", resets {resets}"),
        };
    }

    /// A limit that doesn't fit goes on the next line. Claude Code needs four columns for itself.
    private static string Wrap(List<string> parts, double? columns)
    {
        var text = new StringBuilder();
        var used = 0;
        foreach (var part in parts)
        {
            var fits = used > 0 && !(used + 3 + part.Length > columns - 4);
            text.Append(used == 0 ? "" : fits ? " | " : "\n").Append(part);
            used = fits ? used + 3 + part.Length : part.Length;
        }
        return text.ToString();
    }

    private static IEnumerable<Limit> OfClaude(JsonElement? limits)
    {
        foreach (var (field, name, window) in new (string, string, TimeSpan?)[] { ("five_hour", "5-hour", TimeSpan.FromHours(5)), ("seven_day", "Weekly", TimeSpan.FromDays(7)), ("spend_limit", "Spend limit", null) })
            if (limits.Field(field) is { } its && its.Field("used_percentage").Number() is { } used)
                yield return new(name, Math.Clamp(100 - used, 0, 100), its.Field("resets_at").Date(), window ?? its.Field("period").Text() switch { "daily" => TimeSpan.FromDays(1), "weekly" => TimeSpan.FromDays(7), _ => null });
    }

    /// By ids such as "gemini-weekly".
    private static IEnumerable<Limit> OfAgy(JsonElement? quota)
    {
        if (quota is not { ValueKind: JsonValueKind.Object } all) yield break;
        foreach (var bucket in all.EnumerateObject().Take(8))
        {
            if (((JsonElement?)bucket.Value).Field("disabled") is { ValueKind: JsonValueKind.True } || ((JsonElement?)bucket.Value).Field("remaining_fraction").Number() is not { } left) continue;
            var window = bucket.Name.EndsWith("-weekly", StringComparison.Ordinal) ? TimeSpan.FromDays(7) : bucket.Name.EndsWith("-5h", StringComparison.Ordinal) ? TimeSpan.FromHours(5) : (TimeSpan?)null;
            var name = Regex.Replace(Regex.Replace(bucket.Name, "-5h$", "-5\u0001hour"), "[^A-Za-z0-9.\u0001]+", " ").Replace('\u0001', '-').Trim();
            name = name.Length == 0 ? "Limit" : char.ToUpperInvariant(name[0]) + name[1..Math.Min(name.Length, 40)];
            yield return new(name, Math.Clamp(left * 100, 0, 100), ((JsonElement?)bucket.Value).Field("reset_time").Date(), window);
        }
    }

    /// Of the account whose folder this Claude Code uses.
    private static LastReading? LastOfClaude()
    {
        var home = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR") is { Length: > 0 } chosen ? chosen : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
        var store = new AccountStore(AccountStore.DefaultRoot);
        // The usual account counts any folder outside OmniGraft's as its own, so one that was added to show its limits is looked for first.
        return store.Saved().Concat(store.All()).FirstOrDefault(a => a.Provider == Provider.Claude && Files.Same(TokenRecords.Home(a), home)) is { } account ? LastReading.Of(account, new(store.Root)) : null;
    }

    /// The line with made-up figures, made like the real one and in the person's currency.
    internal static string Example(Provider app, TokenChoices choices, DateTimeOffset now)
    {
        static string At(DateTimeOffset at) => at.ToString("O", CultureInfo.InvariantCulture);
        var said = app == Provider.Antigravity
            ? $$$"""{"product":"antigravity","cost":{"total_usd":0.42},"quota":{"gemini-5h":{"remaining_fraction":0.64,"reset_time":"{{{At(now.AddHours(2))}}}"},"gemini-weekly":{"remaining_fraction":0.71,"reset_time":"{{{At(now.AddDays(4))}}}"} } }"""
            : $$$"""{"cost":{"total_cost_usd":1.84},"rate_limits":{"five_hour":{"used_percentage":36,"resets_at":"{{{At(now.AddHours(2))}}}"},"seven_day":{"used_percentage":29,"resets_at":"{{{At(now.AddDays(4))}}}"} } }""";
        return Text(JsonFields.Parse(said)!.Value, () => null, choices, null, now);
    }

    /// What to add to the settings by hand. OmniGraft never does it.
    /// <param name="program">The full path of omnigraft.exe.</param>
    public static string Setup(string program, IReadOnlyList<Account> accounts)
    {
        var text = new StringBuilder("""
            Claude Code and agy, the command of Antigravity, can show your limits, their pace and the cost of the session at the bottom of the terminal.
            OmniGraft doesn't change their settings for it. Add the lines yourself, inside the outermost braces of the file, with a comma
            between them and what is before or after. If the file has a "statusLine" already, replace that one.
            """.ReplaceLineEndings("\n")).Append('\n');
        Part("Claude Code", Provider.Claude);
        Part("agy", Provider.Antigravity);
        return text.Append("\nTake the lines out again before you remove OmniGraft.").ToString().ReplaceLineEndings();

        void Part(string name, Provider app)
        {
            var its = accounts.Where(a => a.Provider == app && !a.LimitsOnly).ToList();
            var width = its.Select(a => a.Name.Length).DefaultIfEmpty().Max();
            text.Append($"\n{name}").Append(string.Concat(its.Select(a => $"\n  {a.Name.PadRight(width)}  {StatusLineSetup.FileOf(a)}"))).Append('\n');
            var commands = StatusLineSetup.Commands(app, program, hasGitBash: true);
            foreach (var (when, command) in commands)
                text.Append(when.Length > 0 ? $"\n  {when}:" : "").Append("\n  ").Append(StatusLineSetup.Lines(command, StatusLineState.Unreadable).ReplaceLineEndings("\n  ")).Append('\n');
            if (commands.Count == 0) text.Append("\n  Not possible here: OmniGraft is in a folder of the network with a space or another unusual sign in its path, where the shell of agy can't go.\n");
        }
    }
}
