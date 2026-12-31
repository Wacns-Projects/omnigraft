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
/// Each account has a small file in the checks folder that says since when and for how long it is left alone.
/// Entries signed in to one ChatGPT account have a file together too, found by SignIn.Allowance, which is "whose" here.
/// So has each sign-in OmniGraft itself reads with, because another tool can copy one from one account's folder to another's.</summary>
public sealed class ReadGate(string root, Func<DateTimeOffset>? now = null)
{
    internal string Root => root;
    /// The same for the other sign-in of the entries of Claude, which can be another person's.
    internal ReadGate Second => new(root, now) { IsSecond = true };
    internal bool IsSecond { get; private init; }
    internal DateTimeOffset Now => now();
    private static readonly TimeSpan AtMostEvery = TimeSpan.FromMinutes(1), LongestWait = TimeSpan.FromDays(1);
    private readonly Func<DateTimeOffset> now = now ?? (() => DateTimeOffset.UtcNow);

    /// Refusals counts how often in a row the service asked to wait.
    private sealed record Mark(DateTimeOffset Since, TimeSpan For, bool ServiceAsked, int Refusals)
    {
        [JsonIgnore] public DateTimeOffset Until => Since + For;
        /// The entry whose sign-in was used last, and whether the service answered it.
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? By { get; init; }
        public bool Answered { get; init; }
    }

    private static string Code(Account account) => $"{TokenRecords.Hash(account.DataDir is { } folder ? Files.Full(folder).ToLowerInvariant() : Account.DefaultName):x16}";
    internal string PathOf(Account account) => PathOf(account, Code(account));
    private string PathOf(Account account, string code) => Path.Combine(root, "checks", $"{Providers.Key(account.Provider)}-{code}{(IsSecond ? "-second" : "")}.txt");
    private string SharedPath(Account account, string whose) => PathOf(account, CodeOf(whose));
    /// Stands for SignIn.Allowance wherever something is saved about it.
    public static string CodeOf(string whose) => $"{TokenRecords.Hash(whose):x16}";
    /// The own file of every entry counts as well, as a sign-in can't always be read.
    private List<string> Paths(Account account, string? whose, IReadOnlyList<Account>? same, string? signIn) =>
        [.. whose is null ? [] : new[] { SharedPath(account, whose) }, .. (same ?? []).Prepend(account).Select(PathOf).Distinct(),
            .. signIn is null ? [] : new[] { PathOf(signIn) }];
    internal string PathOf(string signIn) => Path.Combine(root, "checks", $"sign-in-{signIn[..16].ToLowerInvariant()}.txt");

    /// Where LastReading is kept.
    internal string AnswerOf(Account account, string? whose) => Path.ChangeExtension(whose is null ? PathOf(account) : SharedPath(account, whose), ".last.json");

    /// Takes this minute's reading, or throws TooSoonException. "Same" are the entries signed in to the same account.
    /// The sign-in is one OmniGraft itself reads with, given as a hash, never itself.
    public void Take(Account account, string? whose = null, IReadOnlyList<Account>? same = null, string? signIn = null)
    {
        var files = new List<FileStream>();
        try
        {
            foreach (var path in Paths(account, whose, same, signIn)) files.Add(Open(path));
            var saved = files.Select(Saved).ToList();
            if (saved.Where(s => s?.Until > now()).MaxBy(s => s!.Until) is { } held)
            {
                // The same as before, or asking often would mean never being allowed. Only a clock that was set back changes it.
                foreach (var (file, mark) in files.Zip(saved)) if (mark is not null) Save(file, mark);
                throw TooSoon(account, held);
            }
            foreach (var (file, mark) in files.Zip(saved)) Save(file, new(now(), AtMostEvery, false, mark?.Refusals ?? 0) { By = Code(account) });
            if (signIn is not null) DropOld();
        }
        // Somebody else is taking it at this very moment.
        catch (IOException e) when (Files.IsInUse(e)) { throw TooSoon(account, new(now(), AtMostEvery, false, 0)); }
        // Without a record of it, the next reading could come too soon.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new GraftException(Phrase.Of($"Usage wasn't read, because the time of the check couldn't be saved in {Path.Combine(root, "checks")}."));
        }
        finally { foreach (var file in files) file.Dispose(); }
    }

    /// Throws while the service has asked to be left alone, and takes nothing.
    internal void RequireNoWait(Account account)
    {
        try
        {
            if (!File.Exists(PathOf(account))) return;
            using var file = Files.Retry(() => Open(PathOf(account)));
            if (Saved(file) is { ServiceAsked: true } held && held.Until > now()) throw TooSoon(account, held);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw TooSoon(account, new(now(), AtMostEvery, false, 0)); }
    }

    /// Which of the entries signed in to one account to read it with: the one that worked last, or the next one if that didn't.
    /// Otherwise a sign-in that has stopped working would keep the others from being used.
    public Account Choose(string whose, Account account, IReadOnlyList<Account> same)
    {
        Mark? last = null;
        try { using var file = Files.Retry(() => Open(SharedPath(account, whose))); last = Saved(file); }
        // Taking the minute says what is wrong.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        var at = last?.By is { } by ? same.ToList().FindIndex(a => Code(a) == by) : -1;
        return at < 0 ? account : same[last!.Answered ? at : (at + 1) % same.Count];
    }

    /// The service asked to be left alone. Returns for how long: 5, 10, 20, 40 and then 60 minutes when it doesn't say.
    public TimeSpan Refused(Account account, TimeSpan? asked, string? whose = null, IReadOnlyList<Account>? same = null, string? signIn = null)
    {
        var wait = asked ?? Longer(1);
        foreach (var path in Paths(account, whose, same, signIn))
            try
            {
                using var file = Files.Retry(() => Open(path));
                var saved = Saved(file);
                var refusals = Math.Min(saved?.Refusals ?? 0, 9) + 1;
                var longer = asked ?? Longer(refusals);
                if (longer > wait) wait = longer;
                // It is the account that has to wait, so nothing is wrong with the sign-in.
                var mark = new Mark(now(), wait, true, refusals) { By = Code(account), Answered = true };
                Save(file, saved?.Until > mark.Until ? saved with { Refusals = refusals } : mark);
            }
            // The minute already taken still holds.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return wait;

        static TimeSpan Longer(int refusals) => TimeSpan.FromMinutes(Math.Min(60, 5 * Math.Pow(2, refusals - 1)));
    }

    /// The service answered, so its next refusal is a first one again.
    public void Answered(Account account, string? whose = null, IReadOnlyList<Account>? same = null, string? signIn = null)
    {
        foreach (var path in Paths(account, whose, same, signIn))
            try
            {
                using var file = Files.Retry(() => Open(path));
                if (Saved(file) is { } saved) Save(file, saved with { Refusals = 0, Answered = true });
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private sealed record SignedIn(string Who, DateTimeOffset? Since);
    private string WhoOf(Account account) => Path.ChangeExtension(PathOf(account), ".since.json");

    /// When the person of now was first seen in a folder that somebody else was signed in to before, or null. Only a hash of who it is is kept.
    internal DateTimeOffset? SignedInSince(Account account, string? whose)
    {
        if (whose is null) return null;
        var (file, who) = (WhoOf(account), CodeOf(whose));
        SignedIn? was = null;
        try { was = Files.ReadIfThere(file) is { } text ? System.Text.Json.JsonSerializer.Deserialize<SignedIn>(text) : null; }
        catch (Exception e) when (e is System.Text.Json.JsonException or IOException or UnauthorizedAccessException) { }
        if (was?.Who == who) return was.Since;
        var its = new SignedIn(who, was is null ? null : now());
        try { Directory.CreateDirectory(Path.GetDirectoryName(file)!); Files.WriteAtomic(file, System.Text.Json.JsonSerializer.Serialize(its)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return its.Since;
    }

    /// For a new account in a folder that a removed one had.
    internal void Forget(Account account)
    {
        try { Files.Retry(() => { File.Delete(PathOf(account)); File.Delete(Second.PathOf(account)); File.Delete(WhoOf(account)); return true; }); }
        catch (DirectoryNotFoundException) { }
        ForgetAnswer(account, null);
    }

    /// The limits last read, but not when that was. Entries that share an allowance only have to be read again.
    internal void ForgetAnswer(Account account, string? whose)
    {
        try { Files.Retry(() => { File.Delete(AnswerOf(account, null)); if (whose is not null) File.Delete(AnswerOf(account, whose)); return true; }); }
        catch (DirectoryNotFoundException) { }
    }

    /// Claude renews a sign-in every few hours, and no wait is longer than a day.
    private void DropOld()
    {
        foreach (var path in Directory.GetFiles(Path.Combine(root, "checks"), "sign-in-*.txt").Where(f => File.GetLastWriteTimeUtc(f) < DateTime.UtcNow - LongestWait - AtMostEvery))
            try { File.Delete(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static FileStream Open(string path)
    {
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
        var seconds = (long)Math.Max(1, Math.Ceiling(left.TotalSeconds));
        return new((mark.ServiceAsked ? Phrase.Of($"{Providers.Label(account.Provider)} asked OmniGraft to wait.") : Phrase.Of("An account's usage is read at most once a minute.")) + " "
            + (left > AtMostEvery ? Phrase.Of($"Try again after {mark.Until.ToLocalTime().ToString("ddd d MMM HH:mm", CultureInfo.InvariantCulture)}.")
                : Phrase.Count(seconds, $"Try again in 1 seconds.", $"Try again in {$"{seconds}":count} seconds.")), mark.Until, mark.ServiceAsked);
    }
}
