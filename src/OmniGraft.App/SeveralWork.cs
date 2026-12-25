using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Does something with several accounts, one after another. The accounts are those from when it began, whatever is chosen meanwhile, and only one
/// thing goes on at a time. What came of it stands in the group of the button that began it.</summary>
internal sealed class SeveralWork(MainModel model) : Observable
{
    public const string Open = "Open", Limits = "Limits", Account = "Account", Remove = "Remove";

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
        return RunAsync(Limits, rows, "Refreshing", "Refreshed", r => model.ReadOneAsync(r, before[r].LastRead, before[r].LastSuccess));
    }
    public Task CheckAsync(IReadOnlyList<AccountRow> rows, bool checks) =>
        RunAsync(Limits, rows, checks ? "Turning checks on for" : "Turning checks off for", checks ? "Usage checks are on for" : "Usage checks are off for", r => model.CheckOneAsync(r, checks));
    public Task LabelAsync(IReadOnlyList<AccountRow> rows, IReadOnlyList<string> add, IReadOnlyList<string> remove, string? colour) =>
        RunAsync(Account, rows, "Changing", "Changed", r => model.LabelOneAsync(r, add, remove, colour));
    public Task RemoveAsync(IReadOnlyList<AccountRow> rows) => RunAsync(Remove, rows, "Removing", "Removed", model.ForgetOneAsync, " Their files are where they were.");

    public Task OpenAsync(IReadOnlyList<AccountRow> rows)
    {
        var cautions = new List<string>();
        return RunAsync(Open, rows, "Opening", "Opened", async r =>
        {
            if (await model.CautionAsync(r) is { } caution && !cautions.Contains(caution)) cautions.Add(caution);
            return await model.OpenOneAsync(r);
        }, also: () => string.Concat(cautions.Select(c => "\n" + c)));
    }

    /// Closes them, or restarts them, after one question about all. Stays are open accounts that the app can't close, which the question tells.
    public async Task EndAsync(IReadOnlyList<AccountRow> rows, bool restarts, Func<string, bool> confirms, IReadOnlyList<AccountRow>? stays = null)
    {
        const string looks = "Looking for agents at work…";
        if (!Begin(Open, rows, () => looks)) return;
        One = rows is [var only] ? only : null;
        SayOwn(() => looks);
        var agreed = false;
        try { agreed = confirms(Question(rows, restarts, await model.SessionsAsync(rows), stays ?? [])); }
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
        SayOwn(() => restarts ? "Restarting…" : "Closing…");
        // As they were before the first one closes.
        var together = model.AllRows.Where(r => r.IsOpen == true).Select(r => r.Account).ToList();
        await GoOnAsync(Open, rows, restarts ? "Restarting" : "Closing", restarts ? "Restarted" : "Closed", restarts ? r => model.RestartOneAsync(r, together, Wait) : model.CloseOneAsync);
    }

    internal static string Question(IReadOnlyList<AccountRow> rows, bool restarts, int sessions, IReadOnlyList<AccountRow> stays)
    {
        var (what, one) = (restarts ? "Restart" : "Close", rows.Count == 1);
        var text = one ? $"{what} {rows[0].FullName}?" : $"{what} {rows.Count} accounts?\n\n{ByApp(rows, r => r.Name)}";
        text += $"\n\n{(one ? "It stops" : "They stop")} completely, along with anything {(one ? "it is" : "they are")} still working on, even without a window. A message that you haven’t sent yet can be lost. You stay signed in.";
        if (sessions > 0)
            text += $"\n\n{(sessions == 1 ? "1 agent is at work or waits" : $"{sessions} agents are at work or wait")} for an answer in {(one ? "this account" : "these accounts")}. What runs in the app stops. What runs in a terminal goes on.";
        // A ChatGPT is stopped then, as one that is signed out doesn't answer at all.
        var isAsked = rows.Where(r => r.Provider != Provider.ChatGpt).Select(r => Providers.Label(r.Provider)).Distinct().ToList();
        List<string> stubborn = [];
        if (rows.Any(r => r.Provider == Provider.ChatGpt)) stubborn.Add($"{(one ? "If it" : "A ChatGPT that")} doesn’t answer within 10 seconds{(one ? ", it" : "")} is stopped by force.");
        if (restarts && isAsked.Count > 0)
            stubborn.Add(one ? "If it doesn’t close, it isn’t started again." : $"{(stubborn.Count == 0 ? "One" : (isAsked[0] == Providers.Label(Provider.Antigravity) ? "An " : "A ") + string.Join(" or ", isAsked))} that doesn’t close isn’t started again.");
        if (stubborn.Count > 0) text += "\n\n" + string.Join(' ', stubborn);
        if (stays.Count > 0) text += $"\n\n{MainList(stays)} {(stays.Count == 1 ? "stays" : "stay")} open. Close an app’s own account in its own window.";
        return text;
    }

    /// The accounts of each app on a line. While names are hidden, only how many they are.
    internal static string ByApp(IEnumerable<AccountRow> rows, Func<AccountRow, string> name, bool counts = true) => string.Join('\n', rows.GroupBy(r => r.Provider)
        .Select(g => $"{Providers.Label(g.Key)}: {(counts && HiddenNames.Hides ? $"{g.Count()}" : string.Join(", ", g.Select(name)))}"));

    private static string MainList(IReadOnlyList<AccountRow> rows)
    {
        var names = rows.Select(r => $"the {r.FullName}").ToList();
        var text = names.Count == 1 ? names[0] : $"{string.Join(", ", names.SkipLast(1))} and {names[^1]}";
        return char.ToUpperInvariant(text[0]) + text[1..];
    }

    private async Task RunAsync(string group, IReadOnlyList<AccountRow> rows, string goes, string done, Func<AccountRow, Task<Func<string>?>> act, string after = "", Func<string>? also = null)
    {
        if (Begin(group, rows, () => goes + "…")) await GoOnAsync(group, rows, goes, done, act, after, also);
    }

    private bool Begin(string group, IReadOnlyList<AccountRow> rows, Func<string> words)
    {
        if (!IsIdle || isQuitting || rows.Count == 0) return false;
        answers.Clear();
        (IsIdle, Group, doing, One, under, ended) = (false, group, words, null, rows, new(TaskCreationOptions.RunContinuationsAsynchronously));
        Changed("");
        return true;
    }

    /// Ours are English, whatever the PC speaks: Turkish has another capital i.
    internal static string Capital(string text) => char.ToUpperInvariant(text[0]) + text[1..];

    /// For pictures.
    internal void Hold(IReadOnlyList<AccountRow> rows) => Begin(Limits, rows, () => $"Refreshing 2 of {rows.Count} accounts…");

    private void Stop()
    {
        (IsIdle, isActing) = (true, false);
        Changed("");
        ended.TrySetResult();
    }

    private async Task GoOnAsync(string group, IReadOnlyList<AccountRow> rows, string goes, string done, Func<AccountRow, Task<Func<string>?>> act, string after = "", Func<string>? also = null)
    {
        // The reasons are asked for when they are shown. What came from outside is searched for names then, and never a sentence of ours.
        var failed = new List<(AccountRow Row, Func<string> Why)>();
        var count = 0;
        isActing = true;
        try
        {
            foreach (var (row, i) in rows.Select((r, i) => (r, i)))
            {
                if (isQuitting) { failed.Add((row, () => "left as it is, because OmniGraft quits.")); continue; }
                doing = () => rows.Count == 1 ? $"{goes} 1 account…" : $"{goes} {i + 1} of {rows.Count} accounts…";
                Changed("");
                Func<string>? why;
                // Taken from the list since it began, by hand or by a command.
                try { why = model.AllRows.Contains(row) ? await act(row) : () => "it isn’t in the list any more."; }
                catch (Exception e) when (e is not OutOfMemoryException) { why = () => Problem.Describe(e, "it didn’t work."); }
                if (why is null) count++; else failed.Add((row, why));
            }
            if (group == Open) await model.PollAsync();
        }
        finally
        {
            HasFailed = failed.Count > 0;
            var total = rows.Count;
            // Those with the same reason share a line.
            Func<string> answer = answers[group] = () => string.Join('\n', failed.GroupBy(f => f.Why()).Select(g => $"{string.Join(", ", g.Select(f => f.Row.FullName))}: {g.Key}")
                .Prepend($"{done} {(count == total ? total == 1 ? "1 account" : $"{total} accounts" : $"{count} of {total} {(total == 1 ? "account" : "accounts")}")}.{(count > 0 ? after : "")}")) + also?.Invoke();
            var at = model.Now;
            SayOwn(() => failed.Count == 0 ? $"{done} at {ClockTime.Text(at)}." : Capital(failed[0].Why()));
            Stop();
            Ended?.Invoke(answer);
        }
    }
}
