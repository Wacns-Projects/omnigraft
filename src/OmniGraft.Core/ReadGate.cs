using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OmniGraft.Core;

/// <summary>Another reading came first, or the service asked for time. Nothing went wrong, so nothing should look as if it did.</summary>
public sealed class TooSoonException(string message, DateTimeOffset until, bool serviceAsked = false) : GraftException(message)
{
    /// When the account can be read again.
    public DateTimeOffset Until => until;
    /// The service wants to be left alone. Otherwise it is only the minute between two readings.
    public bool ServiceAsked => serviceAsked;
}

/// <summary>Lets an account's usage be read at most once a minute, whether the app or the omnigraft command asks.
/// Each account has a small file in the checks folder that says since when and for how long it is left alone.</summary>
public sealed class ReadGate(string root, Func<DateTimeOffset>? now = null)
{
    private static readonly TimeSpan AtMostEvery = TimeSpan.FromMinutes(1), LongestWait = TimeSpan.FromDays(1);
    private readonly Func<DateTimeOffset> now = now ?? (() => DateTimeOffset.UtcNow);

    /// Refusals counts how often in a row the service asked to wait.
    private sealed record Mark(DateTimeOffset Since, TimeSpan For, bool ServiceAsked, int Refusals)
    {
        [JsonIgnore] public DateTimeOffset Until => Since + For;
    }

    internal string PathOf(Account account) => Path.Combine(root, "checks",
        $"{Providers.Key(account.Provider)}-{TokenRecords.Hash(account.DataDir is { } folder ? Files.Full(folder).ToLowerInvariant() : Account.DefaultName):x16}.txt");

    /// Takes this minute's reading, or throws TooSoonException.
    public void Take(Account account)
    {
        try
        {
            using var file = Open(account);
            var saved = Saved(file);
            if (saved?.Until > now())
            {
                // The same as before, or asking often would mean never being allowed. Only a clock that was set back changes it.
                Save(file, saved);
                throw TooSoon(account, saved);
            }
            Save(file, new(now(), AtMostEvery, false, saved?.Refusals ?? 0));
        }
        // Somebody else is taking it at this very moment.
        catch (IOException e) when (Files.IsInUse(e)) { throw TooSoon(account, new(now(), AtMostEvery, false, 0)); }
        // Without a record of it, the next reading could come too soon.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new GraftException($"Usage wasn't read, because the time of the check couldn't be saved in {Path.Combine(root, "checks")}.");
        }
    }

    /// The service asked to be left alone. Returns for how long: 5, 10, 20, 40 and then 60 minutes when it doesn't say.
    public TimeSpan Refused(Account account, TimeSpan? asked)
    {
        var wait = asked ?? Longer(1);
        try
        {
            using var file = Files.Retry(() => Open(account));
            var saved = Saved(file);
            var refusals = Math.Min(saved?.Refusals ?? 0, 9) + 1;
            wait = asked ?? Longer(refusals);
            var mark = new Mark(now(), wait, true, refusals);
            Save(file, saved?.Until > mark.Until ? saved with { Refusals = refusals } : mark);
        }
        // The minute already taken still holds.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return wait;

        static TimeSpan Longer(int refusals) => TimeSpan.FromMinutes(Math.Min(60, 5 * Math.Pow(2, refusals - 1)));
    }

    /// The service answered, so its next refusal is a first one again.
    public void Answered(Account account)
    {
        try
        {
            using var file = Files.Retry(() => Open(account));
            if (Saved(file) is { Refusals: > 0 } saved) Save(file, saved with { Refusals = 0 });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// For a new account in a folder that a removed one had.
    internal void Forget(Account account)
    {
        try { Files.Retry(() => { File.Delete(PathOf(account)); return true; }); }
        catch (DirectoryNotFoundException) { }
    }

    private FileStream Open(Account account)
    {
        var path = PathOf(account);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return new(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    /// Null when it is new or damaged, which must not stop the checks for good.
    private Mark? Saved(FileStream file)
    {
        try
        {
            if (JsonSerializer.Deserialize<Mark>(file) is not { Refusals: >= 0 } saved || saved.For <= TimeSpan.Zero || saved.For > LongestWait) return null;
            // The clock was set back. How long ago it was can't be told any more, so all of it counts from now.
            return saved.Since > now() ? saved with { Since = now() } : saved;
        }
        catch (JsonException) { return null; }
    }

    private static void Save(FileStream file, Mark mark)
    {
        file.Position = 0;
        JsonSerializer.Serialize(file, mark);
        file.SetLength(file.Position);
    }

    private TooSoonException TooSoon(Account account, Mark mark)
    {
        var left = mark.Until - now();
        return new((mark.ServiceAsked ? $"{Providers.Label(account.Provider)} asked OmniGraft to wait." : "An account's usage is read at most once a minute.")
            + (left > AtMostEvery ? $" Try again after {mark.Until.ToLocalTime().ToString("ddd d MMM HH:mm", CultureInfo.InvariantCulture)}."
                : $" Try again in {Math.Max(1, Math.Ceiling(left.TotalSeconds)):0} seconds."), mark.Until, mark.ServiceAsked);
    }
}
