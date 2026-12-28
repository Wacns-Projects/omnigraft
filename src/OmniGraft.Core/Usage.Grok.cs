using System.Text;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>Grok hasn't written its limits down for whoever is signed in now, or not in a way that can be shown. Nothing went wrong.</summary>
public sealed class NotNotedException(string message) : AtWorkException(message);

/// Grok's own command writes the answer about its limits into its log after every message. Reading that asks nobody and can't renew the sign-in,
/// whose key for that works only once. The shape is from its maker's source, github.com/xai-org/grok-build of 29 September 2026: extensions/billing.rs, unified_log.rs, limits.rs and xai-grok-login.
public static partial class Usage
{
    public static string GrokUnused => Phrase.Of("There are no figures of this sign-in yet. Grok writes its limit down while it is used. Use Grok once in this account, then look again.");
    private static string GrokUnclear => Phrase.Of("It isn't certain that the figures in Grok's log are of this sign-in, so none are shown. Close every Grok that is open in this account, open it again and use Grok once, then look again. If that doesn't help, update Grok.");
    private const string GrokSays = "billing: fetched credits config", GrokStarts = "AuthManager::new", GrokLoaded = "AuthManager::new auth.json load result", GrokIsReady = "process resource limits",
        GrokSwapped = "auth hot-swapped from disk", GrokWrote = "auth update disk written", GrokAsks = "oidc refresh attempting idp", GrokRenewed = "auth.refresh.success";
    /// The lines that count, by a part of each. All others are neither parsed nor kept.
    private static readonly byte[][] GrokMarks = [.. new[] { GrokSays, GrokStarts, GrokIsReady, "key_prefix", "auth hot-swapped", "auth update", "oidc refresh" }.Select(Encoding.UTF8.GetBytes)];

    /// What a Grok of this process number wrote. About can hold ends of keys, so it is never shown, logged or saved.
    private sealed record GrokLine(long? Process, string Says, DateTimeOffset? At, JsonElement? About)
    {
        /// Every key it names, by its last characters. Those of a helper's model can be of another service.
        public IEnumerable<string> Keys => About is not { ValueKind: JsonValueKind.Object } its ? []
            : its.EnumerateObject().Where(p => p.Name.EndsWith("key_prefix", StringComparison.Ordinal) && p.Name is not ("child_key_prefix" or "parent_key_prefix")).Select(p => ((JsonElement?)p.Value).Text()).OfType<string>().Where(k => k.Length > 0);
    }

    private static UsageReport ReadGrok(Account account, Action take, DateTimeOffset now)
    {
        var home = TokenRecords.Home(account);
        var file = Path.Combine(home, "auth.json");
        if (KimiGrok.GrokKey(file) is null)
            throw new NotNotedException(Phrase.Of("OmniGraft doesn't know the kind of sign-in Grok has here. So it can't tell whose the figures in Grok's log are, and shows none."));
        // An API key, for one. Figures already shown couldn't be taken away when somebody else signs in, as nothing would tell.
        if (SignIn.Read(account).Email is null)
            throw new NotNotedException(Phrase.Of("Grok's sign-in here doesn't say whose it is. OmniGraft couldn't tell when somebody else signs in, so it shows no figures."));
        take();
        var lines = LinesOfGrok(Path.Combine(home, "logs", "unified.jsonl"));
        var answers = Enumerable.Range(0, lines.Count).Reverse().Where(i => lines[i].Says == GrokSays && lines[i].At <= now).ToList();
        if (answers.Count == 0) throw new NotNotedException(GrokUnused);
        // The key after the log: if somebody signs in meanwhile, the log doesn't know the new key yet, and nothing is shown.
        var own = KimiGrok.GrokKey(file) is { } key ? OwnKeys(lines, key) : [];
        var last = answers.FindIndex(i => IsOwn(lines, i, own));
        if (last < 0) throw new NotNotedException(GrokUnclear);
        return ParseGrok(lines[answers[last]].About, lines[answers[last]].At!.Value, now);
    }

    /// The key in use and those it was renewed from, by their last 12 characters, as Grok names them. A renewal is asked for with the old key, so both are of one person.
    /// Grok writes the same line when it only took over a key that it found, which can be somebody else's. Then it didn't ask, or found that key after asking.
    private static HashSet<string> OwnKeys(IReadOnlyList<GrokLine> lines, string key)
    {
        var (own, renewals, asking) = (new HashSet<string> { key.Length > 12 ? key[^12..] : key }, new List<(string Old, string New)>(), new HashSet<long>());
        foreach (var line in lines)
        {
            if (line.Process is not { } process) continue;
            if (line.Says == GrokAsks) asking.Add(process);
            // The second begins another process, which can have the number of one that ended while it asked.
            else if (line.Says.StartsWith("oidc refresh", StringComparison.Ordinal) || line.Says == GrokIsReady) asking.Remove(process);
            else if (line.Says == GrokRenewed && asking.Remove(process) && line.About.Field("old_key_prefix").Text() is { Length: > 0 } old && line.About.Field("new_key_prefix").Text() is { Length: > 0 } made) renewals.Add((old, made));
        }
        foreach (var (old, made) in Enumerable.Reverse(renewals)) if (own.Contains(made)) own.Add(old);
        return own;
    }

    /// Whether an answer is certainly of this sign-in. It doesn't say whose it is, and its time proves nothing: a Grok that was open before somebody else signed in goes on with the key it has.
    /// But Grok names each key that it reads, writes or takes over. So every key that any Grok named here, from the start of the one that answered up to its answer, must be an own one.
    private static bool IsOwn(IReadOnlyList<GrokLine> lines, int answer, HashSet<string> own)
    {
        if (lines[answer].Process is not { } process) return false;
        bool Is(int i, params ReadOnlySpan<string> says) => lines[i].Process == process && says.Contains(lines[i].Says);
        // Written once by each process, after it has read its sign-in. Without it the start was cut off the log. What came before can be of an earlier process with this number.
        var ready = answer - 1;
        while (ready >= 0 && !Is(ready, GrokIsReady)) ready--;
        var start = ready;
        while (start > 0 && !Is(start - 1, GrokIsReady, GrokSays)) start--;
        while (start < ready && !Is(start, GrokStarts)) start++;
        if (ready < 0 || !Enumerable.Range(start, ready - start).Any(i => Is(i, GrokLoaded))) return false;
        var (isNamed, isWritten) = (false, false);
        foreach (var line in lines.Skip(start).Take(answer - start))
        {
            foreach (var key in line.Keys)
            {
                if (!own.Contains(key)) return false;
                isNamed = true;
            }
            isWritten |= line.Says.StartsWith(GrokWrote, StringComparison.Ordinal);
            if (line.Process != process) continue;
            // A key that is named nowhere: from a variable, or one that couldn't be saved.
            if (line.Says == GrokStarts && line.About.Field("GROK_AUTH").Text() == "(set)" || line.Says.StartsWith("auth update skipped disk write", StringComparison.Ordinal) || line.Says.StartsWith("auth update disk write failed", StringComparison.Ordinal)) return false;
            if (line.Says != GrokSwapped) continue;
            // The key it found isn't named here, only where a Grok wrote it. Without that, something else has changed the file.
            if (!isWritten) return false;
            isWritten = false;
        }
        return isNamed;
    }

    internal static UsageReport ParseGrok(JsonElement? said, DateTimeOffset at, DateTimeOffset now)
    {
        var config = said.Field("config");
        var period = config.Field("currentPeriod");
        // Grok shows a missing share as none used. That isn't said anywhere, so here it is not known.
        if (config.Field("creditUsagePercent").Number() is not (>= 0 and <= 100 and var used) || period.Field("end").Date() is not { } end)
            throw new NotNotedException(Phrase.Of("What Grok last wrote down doesn't say how much of its limit is used, so nothing is shown."));
        if (end <= now) throw new NotNotedException(Phrase.Of("The limit has reset since Grok was last used in this account. Its new figures show after you use Grok again."));
        var name = period.Field("type").Text() switch { "USAGE_PERIOD_TYPE_WEEKLY" => "Weekly", "USAGE_PERIOD_TYPE_MONTHLY" => "Monthly", _ => "Usage" };
        var plan = said.Field("subscriptionTier").Text()?.Trim();
        // Without a name for people, the maker's settings hold one for programs.
        if (plan is not { Length: > 0 and <= 40 } || !plan.All(c => char.IsLetterOrDigit(c) || c is ' ' or '+' or '-' or '.')) plan = null;
        return new([LimitFromUsed(name, used, end, period.Field("start").Date() is { } start && start < end ? end - start : null)], plan) { AsOf = at };
    }

    private static List<GrokLine> LinesOfGrok(string file)
    {
        byte[] all;
        try
        {
            all = Files.Retry(() =>
            {
                // Grok must still be able to write, and to cut off the older half.
                using var log = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                // Grok keeps it below 5 MB.
                if (log.Length > 64 << 20) throw new GraftException(Phrase.Of("Grok's log is too large to be read."));
                using var copy = new MemoryStream();
                log.CopyTo(copy);
                return copy.ToArray();
            });
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of("Grok's log couldn't be read now.")); }

        var lines = new List<GrokLine>();
        foreach (var part in ((ReadOnlySpan<byte>)all).Split((byte)'\n'))
        {
            var line = all.AsSpan(part);
            var counts = false;
            foreach (var mark in GrokMarks) if (counts = line.IndexOf(mark) >= 0) break;
            // Only what Grok's own part says. The other parts name themselves.
            if (counts && JsonFields.Parse(Encoding.UTF8.GetString(line)) is { } said && said.Field("src").Text() == "shell" && said.Field("msg").Text() is { } says)
                lines.Add(new((long?)said.Field("pid").Number(), says, said.Field("ts").Date(), said.Field("ctx")));
        }
        return lines;
    }
}
