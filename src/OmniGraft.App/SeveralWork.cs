using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Why something didn't work with one account. It stands behind the name of the account, or alone, as a sentence that begins by itself.</summary>
internal delegate string Reason(bool alone = false);

/// <summary>Does something with several accounts, one after another. The accounts are those from when it began, whatever is chosen meanwhile, and only one
/// thing goes on at a time. What came of it stands in the group of the button that began it.</summary>
internal sealed class SeveralWork(MainModel model) : Observable
{
    public const string Open = "open", Limits = "limits", Account = "account", Remove = "remove";
    /// For what comes from elsewhere, and reads the same in both places.
    internal static Reason? Same(Func<string>? why) => why is null ? null : _ => why();

    private readonly Dictionary<string, Func<string>> answers = [];
    private Func<string> doing = () => "";
    private IReadOnlyList<AccountRow> under = [];
    private TaskCompletionSource ended = new();
    private bool isActing, isQuitting;

    /// Between two looks whether an app has ended. Tests don't wait.
    internal Func<Task> Wait { get; set; } = () => Task.Delay(1000);

    public bool IsIdle { get; private set; } = true;
    /// The group whose button was pressed last.
    public string Group { get; private set; } = "";
    /// How far it is, while it goes on.
    public string Doing => IsIdle ? "" : doing();
    /// Names are asked for when it is read, as they can be hidden by then.
    public string AnswerIn(string group) => !IsIdle && group == Group ? Doing : answers.TryGetValue(group, out var answer) ? answer() : "";
    /// The last thing to say, wherever there is room for one only.
    public string Newest => AnswerIn(Group);
    public bool HasFailed { get; private set; }
    /// The only account that was closed or restarted. What came of it also stands with it, in the list and in its details.
    public AccountRow? One { get; private set; }
    private Func<string> own = () => "";

    /// It is at work with this account, or will be.
    public bool IsAbout(AccountRow row) => !IsIdle && under.Contains(row);

    /// Until nothing goes on.
    public async Task IdleAsync() { while (!IsIdle) await ended.Task; }

    /// Something is being done that must not be cut off, as an account could stay closed that was to be restarted. Before the yes there is nothing.
    public bool HoldsQuit => isActing && Group != Limits;

    public bool IsQuitting => isQuitting;
    /// Finishes with the account in hand and leaves the others as they are. Nothing begins after it.
    public async Task QuitAsync()
    {
        isQuitting = true;
        if (HoldsQuit) await IdleAsync();
    }

    /// The answers are asked for anew, as they can have a name in them.
    public void NamesChanged() => Changed("");

    /// What stands with the only account.
    private void SayOwn(Func<string> text)
    {
        if (One is not { } one) return;
        one.SayOpened(own = text);
        one.OpenedAt = model.Now;
    }

    /// Something was done. It gets the answer, which stays the same when another thing begins.
    public event Action<Func<string>>? Ended;

    /// The answers are about accounts that were chosen before.
    public void Forget()
    {
        if (!IsIdle || answers.Count == 0) return;
        answers.Clear();
        Changed("");
    }

    public Task RefreshAsync(IReadOnlyList<AccountRow> rows)
    {
        var before = rows.ToDictionary(r => r, r => (r.LastRead, r.LastSuccess));
        return RunAsync(Limits, rows, Work.Refresh, r => model.ReadOneAsync(r, before[r].LastRead, before[r].LastSuccess));
    }
    public Task CheckAsync(IReadOnlyList<AccountRow> rows, bool checks) =>
        RunAsync(Limits, rows, checks ? Work.CheckOn : Work.CheckOff, async r => Same(await model.CheckOneAsync(r, checks)));
    public Task LabelAsync(IReadOnlyList<AccountRow> rows, IReadOnlyList<string> add, IReadOnlyList<string> remove, string? colour) =>
        RunAsync(Account, rows, Work.Change, r => model.LabelOneAsync(r, add, remove, colour));
    public Task RemoveAsync(IReadOnlyList<AccountRow> rows) => RunAsync(Remove, rows, Work.Remove, async r => Same(await model.ForgetOneAsync(r)));

    public Task OpenAsync(IReadOnlyList<AccountRow> rows)
    {
        var cautions = new List<string>();
        return RunAsync(Open, rows, Work.Open, async r =>
        {
            if (await model.CautionAsync(r) is { } caution && !cautions.Contains(caution)) cautions.Add(caution);
            return await model.OpenOneAsync(r);
        }, also: () => string.Concat(cautions.Select(c => "\n" + c)));
    }

    /// Closes them, or restarts them, after one question about all. Stays are open accounts that the app can't close, which the question tells.
    /// Gently leaves one open that doesn't close by itself, whatever app it is.
    public async Task EndAsync(IReadOnlyList<AccountRow> rows, bool restarts, Func<string, bool> confirms, IReadOnlyList<AccountRow>? stays = null, bool gently = false)
    {
        static string Looks() => Phrase.Of("Looking for agents at work…");
        if (!Begin(Open, rows, Looks)) return;
        One = rows is [var only] ? only : null;
        SayOwn(Looks);
        var agreed = false;
        try { agreed = confirms(Question(rows, restarts, await model.SessionsAsync(rows), stays ?? [], gently)); }
        finally
        {
            if (!agreed)
            {
                if (One is { } one && one.Says(own)) one.Opened = "";
                One = null;
                Stop();
            }
        }
        if (!agreed) return;
        var work = restarts ? Work.Restart : Work.Close;
        SayOwn(() => Goes(work, 0, 1));
        // As they were before the first one closes.
        var together = model.AllRows.Where(r => r.IsOpen == true).Select(r => r.Account).ToList();
        await GoOnAsync(Open, rows, work, restarts ? r => model.RestartOneAsync(r, together, Wait, gently) : model.CloseOneAsync);
    }

    internal static string Question(IReadOnlyList<AccountRow> rows, bool restarts, int sessions, IReadOnlyList<AccountRow> stays, bool gently = false)
    {
        var one = rows.Count == 1;
        var text = one ? restarts ? Phrase.Of($"Restart {rows[0].FullName}?") : Phrase.Of($"Close {rows[0].FullName}?")
            : (restarts ? Phrase.Count(rows.Count, $"Restart 1 account?", $"Restart {Numbers.Count(rows.Count):count} accounts?") : Phrase.Count(rows.Count, $"Close 1 account?", $"Close {Numbers.Count(rows.Count):count} accounts?")) + $"\n\n{ByApp(rows, r => r.Name)}";
        text += "\n\n" + Phrase.Of(one ? "It stops completely, along with anything it is still working on, even without a window. A message that you haven’t sent yet can be lost. You stay signed in."
            : "They stop completely, along with anything they are still working on, even without a window. A message that you haven’t sent yet can be lost. You stay signed in.");
        if (sessions > 0)
            text += "\n\n" + (one ? Phrase.Count(sessions, $"1 agent is at work or waits for an answer in this account. What runs in the app stops. What runs in a terminal goes on.",
                    $"{Numbers.Count(sessions):count} agents are at work or wait for an answer in this account. What runs in the app stops. What runs in a terminal goes on.")
                : Phrase.Count(sessions, $"1 agent is at work or waits for an answer in these accounts. What runs in the app stops. What runs in a terminal goes on.",
                    $"{Numbers.Count(sessions):count} agents are at work or wait for an answer in these accounts. What runs in the app stops. What runs in a terminal goes on."));
        // A ChatGPT is stopped then, as one that is signed out doesn't answer at all.
        var isAsked = rows.Where(r => r.Provider != Provider.ChatGpt).Select(r => Providers.Label(r.Provider)).Distinct().ToList();
        List<string> stubborn = [];
        if (gently) text += "\n\n" + Phrase.Of(one ? "If it doesn’t close, it stays open as it is. It is never stopped by force." : "One that doesn’t close stays open as it is. None is stopped by force.");
        else if (rows.Any(r => r.Provider == Provider.ChatGpt)) stubborn.Add(Phrase.Of(one ? "If it doesn’t answer within 10 seconds, it is stopped by force." : "A ChatGPT that doesn’t answer within 10 seconds is stopped by force."));
        if (restarts && !gently && isAsked.Count > 0)
        {
            var apps = isAsked.Aggregate((some, app) => Phrase.Of($"{some} or {app}"));
            stubborn.Add(one ? Phrase.Of("If it doesn’t close, it isn’t started again.") : stubborn.Count == 0 ? Phrase.Of("One that doesn’t close isn’t started again.")
                : isAsked[0] == Providers.Label(Provider.Antigravity) ? Phrase.Of($"An {apps} that doesn’t close isn’t started again.") : Phrase.Of($"A {apps} that doesn’t close isn’t started again."));
        }
        if (stubborn.Count > 0) text += "\n\n" + string.Join(' ', stubborn);
        if (stays.Count > 0)
        {
            var its = And([stays[0].FullName, .. stays.Skip(1).Select(r => Phrase.Of($"the {r.FullName}", "in a list of accounts"))]);
            text += "\n\n" + Phrase.Count(stays.Count, $"The {its} stays open. Close an app’s own account in its own window.", $"The {its} stay open. Close an app’s own account in its own window.");
        }
        return text;
    }

    /// The accounts of each app on a line. While names are hidden, only how many they are.
    internal static string ByApp(IEnumerable<AccountRow> rows, Func<AccountRow, string> name, bool counts = true) => string.Join('\n', rows.GroupBy(r => r.Provider)
        .Select(g => $"{Providers.Label(g.Key)}: {(counts && HiddenNames.Hides ? $"{g.Count()}" : string.Join(Phrase.Comma, g.Select(name)))}"));

    /// “A, B and C”.
    internal static string And(IReadOnlyList<string> names) => names.Count < 2 ? string.Concat(names) : Phrase.Of($"{string.Join(Phrase.Comma, names.SkipLast(1))} and {names[^1]}");

    private enum Work { Refresh, CheckOn, CheckOff, Change, Remove, Open, Restart, Close }

    /// How far it is, or only what it does while it is at none yet.
    private static string Goes(Work work, int i, int all) => work switch
    {
        Work.Refresh => i == 0 ? Phrase.Of("Refreshing…") : Phrase.Count(all, $"Refreshing 1 account…", $"Refreshing {i} of {Numbers.Count(all):count} accounts…"),
        Work.CheckOn => i == 0 ? Phrase.Of("Turning checks on for…") : Phrase.Count(all, $"Turning checks on for 1 account…", $"Turning checks on for {i} of {Numbers.Count(all):count} accounts…"),
        Work.CheckOff => i == 0 ? Phrase.Of("Turning checks off for…") : Phrase.Count(all, $"Turning checks off for 1 account…", $"Turning checks off for {i} of {Numbers.Count(all):count} accounts…"),
        Work.Change => i == 0 ? Phrase.Of("Changing…") : Phrase.Count(all, $"Changing 1 account…", $"Changing {i} of {Numbers.Count(all):count} accounts…"),
        Work.Remove => i == 0 ? Phrase.Of("Removing…") : Phrase.Count(all, $"Removing 1 account…", $"Removing {i} of {Numbers.Count(all):count} accounts…"),
        Work.Open => i == 0 ? Phrase.Of("Opening…") : Phrase.Count(all, $"Opening 1 account…", $"Opening {i} of {Numbers.Count(all):count} accounts…"),
        Work.Restart => i == 0 ? Phrase.Of("Restarting…") : Phrase.Count(all, $"Restarting 1 account…", $"Restarting {i} of {Numbers.Count(all):count} accounts…"),
        _ => i == 0 ? Phrase.Of("Closing…") : Phrase.Count(all, $"Closing 1 account…", $"Closing {i} of {Numbers.Count(all):count} accounts…"),
    };
    private static string Done(Work work, int count, int all) => work switch
    {
        Work.Refresh => count == all ? Phrase.Count(all, $"Refreshed 1 account.", $"Refreshed {Numbers.Count(all):count} accounts.") : Phrase.Count(all, $"Refreshed {count} of 1 account.", $"Refreshed {count} of {Numbers.Count(all):count} accounts."),
        Work.CheckOn => count == all ? Phrase.Count(all, $"Usage checks are on for 1 account.", $"Usage checks are on for {Numbers.Count(all):count} accounts.") : Phrase.Count(all, $"Usage checks are on for {count} of 1 account.", $"Usage checks are on for {count} of {Numbers.Count(all):count} accounts."),
        Work.CheckOff => count == all ? Phrase.Count(all, $"Usage checks are off for 1 account.", $"Usage checks are off for {Numbers.Count(all):count} accounts.") : Phrase.Count(all, $"Usage checks are off for {count} of 1 account.", $"Usage checks are off for {count} of {Numbers.Count(all):count} accounts."),
        Work.Change => count == all ? Phrase.Count(all, $"Changed 1 account.", $"Changed {Numbers.Count(all):count} accounts.") : Phrase.Count(all, $"Changed {count} of 1 account.", $"Changed {count} of {Numbers.Count(all):count} accounts."),
        Work.Remove => count == all ? Phrase.Count(all, $"Removed 1 account.", $"Removed {Numbers.Count(all):count} accounts.") : Phrase.Count(all, $"Removed {count} of 1 account.", $"Removed {count} of {Numbers.Count(all):count} accounts."),
        Work.Open => count == all ? Phrase.Count(all, $"Opened 1 account.", $"Opened {Numbers.Count(all):count} accounts.") : Phrase.Count(all, $"Opened {count} of 1 account.", $"Opened {count} of {Numbers.Count(all):count} accounts."),
        Work.Restart => count == all ? Phrase.Count(all, $"Restarted 1 account.", $"Restarted {Numbers.Count(all):count} accounts.") : Phrase.Count(all, $"Restarted {count} of 1 account.", $"Restarted {count} of {Numbers.Count(all):count} accounts."),
        _ => count == all ? Phrase.Count(all, $"Closed 1 account.", $"Closed {Numbers.Count(all):count} accounts.") : Phrase.Count(all, $"Closed {count} of 1 account.", $"Closed {count} of {Numbers.Count(all):count} accounts."),
    };

    private async Task RunAsync(string group, IReadOnlyList<AccountRow> rows, Work work, Func<AccountRow, Task<Reason?>> act, Func<string>? also = null)
    {
        if (Begin(group, rows, () => Goes(work, 0, rows.Count))) await GoOnAsync(group, rows, work, act, also);
    }

    private bool Begin(string group, IReadOnlyList<AccountRow> rows, Func<string> words)
    {
        if (!IsIdle || isQuitting || rows.Count == 0) return false;
        answers.Clear();
        (IsIdle, Group, doing, One, under, ended) = (false, group, words, null, rows, new(TaskCreationOptions.RunContinuationsAsynchronously));
        Changed("");
        return true;
    }


    /// For pictures.
    internal void Hold(IReadOnlyList<AccountRow> rows) => Begin(Limits, rows, () => Goes(Work.Refresh, 2, rows.Count));

    private void Stop()
    {
        (IsIdle, isActing) = (true, false);
        Changed("");
        ended.TrySetResult();
    }

    private async Task GoOnAsync(string group, IReadOnlyList<AccountRow> rows, Work work, Func<AccountRow, Task<Reason?>> act, Func<string>? also = null)
    {
        // The reasons are asked for when they are shown. What came from outside is searched for names then, and never a sentence of ours.
        var failed = new List<(AccountRow Row, Reason Why)>();
        var count = 0;
        isActing = true;
        try
        {
            foreach (var (row, i) in rows.Select((r, i) => (r, i)))
            {
                if (isQuitting) { failed.Add((row, alone => Phrase.Of(alone ? "Left as it is, because OmniGraft quits." : "left as it is, because OmniGraft quits."))); continue; }
                doing = () => Goes(work, i + 1, rows.Count);
                Changed("");
                Reason? why;
                // Taken from the list since it began, by hand or by a command.
                try { why = model.AllRows.Contains(row) ? await act(row) : alone => Phrase.Of(alone ? "It isn’t in the list any more." : "it isn’t in the list any more."); }
                catch (Exception e) when (e is not OutOfMemoryException) { why = alone => Problem.Describe(e, Phrase.Of(alone ? "It didn’t work." : "it didn’t work.")); }
                if (why is null) count++; else failed.Add((row, why));
            }
            if (group == Open) await model.PollAsync();
        }
        finally
        {
            HasFailed = failed.Count > 0;
            var total = rows.Count;
            // Those with the same reason share a line.
            Func<string> answer = answers[group] = () => string.Join('\n', failed.GroupBy(f => f.Why()).Select(g => $"{string.Join(Phrase.Comma, g.Select(f => f.Row.FullName))}: {g.Key}")
                .Prepend(Done(work, count, total) + (work == Work.Remove && count > 0 ? " " + Phrase.Of("Their files are where they were.") : ""))) + also?.Invoke();
            var at = model.Now;
            // Only one that is closed or restarted has it.
            SayOwn(() => failed.Count > 0 ? failed[0].Why(alone: true) : work == Work.Restart ? Phrase.Of($"Restarted at {ClockTime.Text(at)}.") : Phrase.Of($"Closed at {ClockTime.Text(at)}."));
            Stop();
            Ended?.Invoke(answer);
        }
    }
}
