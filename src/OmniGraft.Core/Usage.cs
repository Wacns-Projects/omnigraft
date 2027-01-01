using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

[assembly: InternalsVisibleTo("OmniGraft.Tests"), InternalsVisibleTo("OmniGraft.AppTests")]

namespace OmniGraft.Core;

/// <summary>Reads an account's usage limits from the service that sets them.</summary>
public static partial class Usage
{
    public static string NotYet(Provider app) => Phrase.Of($"OmniGraft can't read the limits of {Providers.Label(app)} yet.");

    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(30);
    // A login being renewed is lost if the command is stopped before it saves the new one.
    private static readonly TimeSpan TimeToFinish = TimeSpan.FromSeconds(60);
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Task, bool> Endings = new();

    /// Waits until every command started here has ended. For a program about to exit, which could no longer end them.
    public static Task FinishAsync() => Task.WhenAll(Endings.Keys);

    /// Throws GraftException with a message for the person when it can't be read, and TooSoonException when it mustn't be yet.
    /// Of all the entries, those signed in to the same ChatGPT account share its minute, and any of them can be used to read it.
    public static Task<UsageReport> ReadAsync(Account account, ReadGate gate, IReadOnlyList<Account> all, CancellationToken cancel = default) => EraseWork.IsUnderWay(gate.Root) ? throw new GraftException(Phrase.Of("OmniGraft is erasing its data, so no usage is read now. If it isn’t, quit OmniGraft and open it again.")) : ReadOnlineAsync(account, gate, ClaudeHttp, cancel, all,
        isOff: a => new AccountStore(gate.Root).All().Any(now => now.Paused && now.Provider == a.Provider && (a.IsDefault ? now.IsDefault : !now.IsDefault && Files.Same(now.DataDir!, a.DataDir!))));

    /// Also asked before the command of an app, which connects by itself.
    private static Task<UsageReport> ReadOnlineAsync(Account account, ReadGate gate, HttpClient http, CancellationToken cancel, IReadOnlyList<Account> all, Func<Account, bool> isOff)
    {
        if (!AppParts.LimitsAreHere(account.Provider)) { Internet.Require(); AccountNetwork.Require(account, gate.Root); }
        return ReadAsync(account, gate, http, cancel, all, isOff: isOff);
    }

    internal static async Task<UsageReport> ReadAsync(Account account, ReadGate gate, HttpClient http, CancellationToken cancel = default,
        IReadOnlyList<Account>? all = null, Func<Account, Action, CancellationToken, Task<UsageReport>>? codex = null, Func<Account, bool>? isOff = null)
    {
        if (!AppParts.HasLimits(account.Provider)) throw new GraftException(NotYet(account.Provider));
        if (account.LimitsOnly)
        {
            // The other apps' commands could write in the folder.
            if (account.Provider is not (Provider.Claude or Provider.ChatGpt or Provider.Grok)) throw new GraftException(Phrase.Of("Only sign-ins of Claude, Codex and Grok Bot can be shown from other folders."));
            if (TokenPlaces.IsGone(account)) throw new GraftException(Phrase.Of($"{account.HomeDir} can't be found now."));
        }
        var saved = SignIn.Read(account);
        if (saved.SignedIn == false)
            throw account.LimitsOnly ? new GraftException(Phrase.Of("There is no sign-in in this folder now. Sign in with the tool it belongs to.")) : new GraftException(Phrase.Of("Not signed in yet. Open this account and sign in once."));
        // Asking Codex there could renew the sign-in, and sign out whoever else has a copy of it. Nobody is asked, so no minute has to be kept.
        if (account is { LimitsOnly: true, Provider: Provider.ChatGpt }) return await Task.Run(() => ReadCodexNotes(account.HomeDir!, DateTimeOffset.UtcNow, cancel, gate.SignedInSince(account, saved.Allowance)), cancel);
        // The app has written these down itself.
        if (GrokBot.Is(account)) return await Task.Run(() => GrokBot.Limits(account.HomeDir!, gate.Now), cancel);
        var whose = saved.Allowance;
        List<Account> same = [];
        if (whose is not null && all is not null)
        {
            same = all.Where(a => a.Provider == account.Provider && a is not { LimitsOnly: true, Provider: Provider.ChatGpt } && SignIn.Read(a).Allowance == whose).ToList();
            // One whose checks are off, or that is kept to another network, isn't used for another, but the minute is its own too.
            account = gate.Choose(whose, account, same.Where(a => !a.Paused && AccountNetwork.Allows(a, gate.Root)).ToList());
        }
        // Its checks may have been turned off since the list was read, because its login is on another PC now. After this line nobody can move it.
        using var use = LoginUse.Share(account);
        if (!account.Paused && isOff?.Invoke(account) == true) throw new GraftException(Phrase.Of("Usage checks are off for this account."));
        // Called last, so that a login or a command that can't be used doesn't cost the minute.
        string? signIn = null;
        void Take(string? hash) => gate.Take(account, whose, same, signIn = hash);
        try
        {
            var report = account.Provider switch
            {
                Provider.ChatGpt => await (codex ?? ReadCodexAsync)(account, () => Take(null), cancel),
                Provider.Claude => await ReadClaudeAsync(account, account.DataDir ?? DefaultClaudeData(),
                    account.HomeDir ?? DefaultClaudeHome, http, DateTimeOffset.UtcNow, Take, cancel, RefusedLogins),
                Provider.Grok => ReadGrok(account, () => Take(null), gate.Now),
                _ => await ReadAntigravityAsync(account, () => Take(null), cancel),
            };
            gate.Answered(account, whose, same, signIn);
            if (!gate.IsSecond) LastReading.Save(account, saved, report, signIn, gate);
            return report;
        }
        catch (BusyException e)
        {
            throw new BusyException(e.Message, gate.Refused(account, e.Wait, whose, same, signIn));
        }
        catch (RefusedException)
        {
            // An answer all the same. Otherwise the waits of an account that is always refused would only ever grow.
            gate.Answered(account, whose, same, signIn);
            throw;
        }
    }

    /// Reads each account once, and gives the answer to every entry signed in to it.
    /// <param name="allows">Whether an entry may be used on the network of now. One that may not gets its own answer, and no other gets that.</param>
    public static async Task<IReadOnlyList<(Account Account, T Answer)>> OnceEachAsync<T>(IReadOnlyList<Account> accounts, Func<Account, Task<T>> read, Func<Account, bool>? allows = null)
    {
        var shared = new Dictionary<string, Task<T>>();
        var answers = await Task.WhenAll(accounts.Select(a =>
            SignIn.Read(a).Allowance is not { } whose || allows?.Invoke(a) == false ? read(a) : shared.TryGetValue(whose, out var same) ? same : shared[whose] = read(a)).ToList());
        return accounts.Zip(answers).ToList();
    }

    private static ProcessStartInfo CommandStart(Account account, string exe, string[] args)
    {
        var plan = Launcher.CliPlan(account, exe, args);
        // A CODEX_HOME or API key set for one account would make "default" answer for that one.
        if (account.IsDefault)
        {
            var clean = new Dictionary<string, string?>(Launcher.DesktopPlan(account, new(exe, null)).Environment, StringComparer.OrdinalIgnoreCase);
            // A folder the person moved Codex to is still the default account's.
            if (account.Provider == Provider.ChatGpt && Launcher.ChosenHome("CODEX_HOME") is { } home) clean["CODEX_HOME"] = home;
            plan = plan with { Environment = clean };
        }
        return Launcher.StartInfo(plan);
    }

    /// What a command was to do is known to the code by these words.
    private static string TooLong(string app, string aim) => aim switch
    {
        "sign in" => Phrase.Of($"{app} took too long to sign in. Try again in a moment."),
        "answer" => Phrase.Of($"{app} took too long to answer. Try again in a moment."),
        "take the message" => Phrase.Of($"{app} took too long to take the message. Try again in a moment."),
        _ => Phrase.Of($"{app} took too long to report usage. Try again in a moment."),
    };

    /// Starts a command with no window, hands it to the caller, and always ends it, if need be after returning.
    private static async Task<T> WithCommandAsync<T>(ProcessStartInfo start, TimeSpan timeout, string app,
        Func<Process, CancellationToken, Task<T>> use, CancellationToken cancel, TimeSpan? timeToFinish = null, string aim = "report usage", Action<Task<string>>? errors = null, Account? user = null, bool untilItEnds = false, Func<StreamReader, Task>? listen = null, bool alone = false)
    {
        start.CreateNoWindow = true;
        start.Environment[RunningCommands.Mark] = "1";
        start.RedirectStandardInput = start.RedirectStandardOutput = start.RedirectStandardError = true;
        // Encoding.UTF8 would put a byte order mark before the first message.
        start.StandardInputEncoding = start.StandardOutputEncoding = new UTF8Encoding(false);

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(timeout);
        Process? process = null;
        var answered = false;
        var loginUse = user is null ? null : LoginUse.Share(user);
        try
        {
            process = Process.Start(start) ?? throw new GraftException(Phrase.Of($"The {app} command didn't start."));
            if (alone) OneProgram.Keep(process);
            // Left unread, a full error pipe would stop the command. What it says may name the account, so it is dropped.
            if (listen is not null) _ = listen(process.StandardError);
            else if (errors is null) _ = process.StandardError.BaseStream.CopyToAsync(Stream.Null, CancellationToken.None);
            else errors(process.StandardError.ReadToEndAsync(CancellationToken.None));
            var answer = await use(process, limit.Token);
            answered = true;
            return answer;
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new GraftException(TooLong(app, aim));
        }
        catch (Exception e) when (e is Win32Exception or IOException)
        {
            throw new GraftException(Phrase.Of($"The {app} command couldn't be run or stopped early. Check that it works in a terminal."));
        }
        finally
        {
            if (process is not null)
            {
                // After an answer it has nothing left to save.
                var ending = EndAsync(process, answered ? TimeSpan.FromSeconds(2) : timeToFinish ?? TimeToFinish, loginUse);
                Endings[ending] = true;
                _ = ending.ContinueWith(e => Endings.TryRemove(e, out _), TaskScheduler.Default);
                if (!answered && untilItEnds) await ending;
            }
            else loginUse?.Dispose();
        }
    }

    // Closing its input lets the command finish saving a login it has just renewed.
    private static async Task EndAsync(Process process, TimeSpan timeToFinish, IDisposable? loginUse)
    {
        using var held = loginUse;
        using var ending = process;
        try { process.StandardInput.Close(); } catch (Exception e) when (e is IOException or InvalidOperationException) { }
        // Nobody reads its output any more, and a full pipe would stop it.
        _ = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null, CancellationToken.None);
        using var grace = new CancellationTokenSource(timeToFinish);
        try { await process.WaitForExitAsync(grace.Token); } catch (OperationCanceledException) { }
        // Even when it has exited by itself, something it started may not have.
        try
        {
            process.Kill(entireProcessTree: true);
            using var gone = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await process.WaitForExitAsync(gone.Token);
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or AggregateException or OperationCanceledException) { }
    }

    private static Limit LimitFromUsed(string name, double used, DateTimeOffset? resets, TimeSpan? window) =>
        new(name, Math.Clamp(100 - used, 0, 100), resets, window);
}

/// <summary>Reads fields that may be missing, null or of another type; each of those gives null.</summary>
internal static class JsonFields
{
    public static JsonElement? Field(this JsonElement? parent, string name)
    {
        try
        {
            return parent is { ValueKind: JsonValueKind.Object } p && p.TryGetProperty(name, out var value)
                && value.ValueKind != JsonValueKind.Null ? value : null;
        }
        catch (InvalidOperationException) { return null; } // another name in it has half of a surrogate pair
    }

    public static JsonElement? Field(this JsonElement parent, string name) => Field((JsonElement?)parent, name);

    public static string? Text(this JsonElement? value)
    {
        try { return value is { ValueKind: JsonValueKind.String } v && v.GetString() is { Length: > 0 } text ? text : null; }
        catch (InvalidOperationException) { return null; } // half of a surrogate pair
    }

    public static double? Number(this JsonElement? value) =>
        value is { ValueKind: JsonValueKind.Number } v && v.TryGetDouble(out var number) && double.IsFinite(number) ? number : null;

    public static IEnumerable<JsonElement> Items(this JsonElement? value) =>
        value is { ValueKind: JsonValueKind.Array } v ? v.EnumerateArray() : [];

    /// A date as text or as seconds since 1970. The services send 1970 itself for "none".
    public static DateTimeOffset? Date(this JsonElement? value)
    {
        DateTimeOffset? date = null;
        if (value.Number() is > 0 and <= 253402300799 and var seconds) date = DateTimeOffset.FromUnixTimeSeconds((long)seconds);
        else if (value.Text() is { } text && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed)) date = parsed;
        return date?.Year > 1970 ? date : null;
    }

    public static JsonElement? Parse(string text)
    {
        try { return JsonSerializer.Deserialize<JsonElement>(text); }
        catch (JsonException) { return null; }
    }

    /// Null when the file is missing or can't be read.
    public static JsonElement? ReadFile(string path)
    {
        try
        {
            // The app that owns the file must still be able to replace it meanwhile.
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return JsonSerializer.Deserialize<JsonElement>(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }
}
