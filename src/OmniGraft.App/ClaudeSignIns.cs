using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>What the details of a Claude entry say about its two sign-ins: whether each is there, and whose it is as far as the files on this PC tell.</summary>
internal static class ClaudeSignIns
{
    /// The sign-in whose limits stand below those of the entry, as it belongs to somebody else. Null when there is none, or when nobody can tell.
    public static string? Second(AccountRow row) => row.Account is { Paused: false, LimitsOnly: false } && row.SignIn?.Accounts is { AreDifferent: true }
        ? row.Source switch { LimitSource.App => LimitSource.Command, LimitSource.Command => LimitSource.App, _ => null } : null;

    /// Tells whether that sign-in is still of the same person. It stays the same when the key is renewed.
    public static string? KeyOf(AccountRow row, string source) => row.SignIn?.Accounts is not { } its ? null
        : source == LimitSource.Command ? its.Owner?.Who ?? its.Owner?.OrganisationMark : its.AppWho ?? its.AppOrganisation;

    /// Another entry that is read with that very sign-in or account already, so that Claude isn't asked twice for one answer.
    public static AccountRow? Holder(AccountRow row, string source, IEnumerable<AccountRow> rows)
    {
        var token = row.SignIn?.Claude?.Of(source)?.Token;
        var who = row.SignIn?.Accounts is { } its ? source == LimitSource.Command ? its.Owner?.Who : its.AppWho : null;
        return token is null && who is null ? null : rows.FirstOrDefault(r => r != row && r is { Account.Paused: false, IsCurrent: true, RawLimits.Count: > 0 } && r.ReadAs is { } read && (who is not null && read.Who == who || token is not null && read.Token == token));
    }

    public static string TitleOf(AccountRow row, string source, IEnumerable<AccountRow> rows)
    {
        var who = row.SignIn?.Accounts is not { } its ? "" : source == LimitSource.App ? AppIs(row, its, rows) : Named(row, its.Owner);
        return (source == LimitSource.App, who.Length > 0) switch
        {
            (true, true) => Phrase.Of($"Claude app: {who}"), (true, false) => Phrase.Of("The Claude app"),
            (false, true) => Phrase.Of($"Claude Code: {who}"), (false, false) => Phrase.Of("Claude Code", "a heading"),
        };
    }

    /// Whether the app and the command are each signed in, or "" when nothing is known, as another line says that.
    public static string States(AccountRow row, IReadOnlyList<AccountRow> rows)
    {
        if (row.Provider != Provider.Claude) return OfOthers(row);
        if (row.SignIn is not { SignedIn: { } isIn, Accounts: { } its } || isIn && its is { App: SavedLogin.None, Command: SavedLogin.None }) return "";
        var (app, command) = (AppIs(row, its, rows), Named(row, its.Owner));
        List<string> lines = [
            its.App switch
            {
                SavedLogin.None => Phrase.Of("Claude app: not signed in"),
                SavedLogin.Unreadable => Phrase.Of("Claude app: its saved sign-in can’t be read"),
                _ when app.Length > 0 => Phrase.Of($"Claude app: signed in, {app}"),
                _ => Phrase.Of("Claude app: signed in"),
            },
            its.Command == SavedLogin.None ? Phrase.Of("Claude Code: not signed in") : command.Length > 0 ? Phrase.Of($"Claude Code: signed in, {command}") : Phrase.Of("Claude Code: signed in"),
        ];
        if (its is { Organisations: > 1 } and { App: not SavedLogin.None }) lines.Insert(1, Phrase.Of($"The app has sign-ins for {its.Organisations} organizations. Choose the one it uses in Claude’s own menu."));
        // It is renewed by its own program, so this is nothing to worry about.
        if (its.App == SavedLogin.RanOut && row.IsOpen != true) lines.Add(Phrase.Of("The app’s saved key has run out. Opening Claude renews it."));
        return string.Join("\n", lines);
    }

    /// The app and the command of ChatGPT have one sign-in between them, and Kimi and Grok only one program.
    private static string OfOthers(AccountRow row)
    {
        if (row.Account.LimitsOnly || row.SignIn is not { SignedIn: { } isIn } its) return "";
        var email = row.HidesEmail || HiddenNames.Hides ? "" : its.Email ?? "";
        var state = !isIn ? Phrase.Of("not signed in", "after the name of a program") : email.Length > 0 ? Phrase.Of($"signed in, {email}", "after the name of a program") : Phrase.Of("signed in", "after the name of a program");
        return row.Provider switch
        {
            Provider.ChatGpt => Phrase.Of($"ChatGPT app and Codex: {state}") + (isIn && its.Workspace is { } space ? "\n" + Phrase.Of($"Workspace: {space.Plan} plan, ID ends in {space.End}") : ""),
            Provider.Antigravity => $"{Phrase.Of($"Antigravity: {state}")}\n{Phrase.Of("The app and the agy command can each have a sign-in. OmniGraft can’t tell which of them this one is.")}",
            _ => Phrase.Of($"{Apps.ProgramName(row.Provider)}: {state}"),
        };
    }

    /// The app's own files name nobody. But Claude Code's do, for whoever has the same marks, at this entry or another.
    private static string AppIs(AccountRow row, ClaudeAccounts its, IEnumerable<AccountRow> rows)
    {
        var others = rows.Where(r => r != row && r.SignIn?.Accounts is not null).ToList();
        var owners = others.Select(r => r.SignIn!.Accounts!.Owner).Prepend(its.Owner).OfType<ClaudeOwner>().ToList();
        if (its.AppWho is { } who && owners.FirstOrDefault(o => o.Who == who) is { } known) return Named(row, known);
        if (its.AppOrganisation is not { } mark) return "";
        if (owners.FirstOrDefault(o => o.OrganisationMark == mark && NameOf(row, o).Length > 0) is { } place) return NameOf(row, place);
        return others.FirstOrDefault(r => r.SignIn!.Accounts!.AppOrganisation == mark) is { } same ? Phrase.Of($"same organization as “{same.Name}”", "inside a sentence") : "";
    }

    private static string Named(AccountRow row, ClaudeOwner? owner)
    {
        if (owner is null) return "";
        var (email, place) = (row.HidesEmail || HiddenNames.Hides ? "" : owner.Email ?? "", NameOf(row, owner));
        return string.Join(Phrase.Comma, new[] { email, place }.Where(t => t.Length > 0));
    }

    /// The organisation of somebody who is alone in it is called after their email address, which says nothing new.
    private static string NameOf(AccountRow row, ClaudeOwner owner) => owner.Organisation is not { } name || HiddenNames.Hides || owner.Email is { } email && name.Contains(email, StringComparison.OrdinalIgnoreCase) || row.HidesEmail && name.Contains('@') ? "" : Phrase.Of($"organization “{name}”", "inside a sentence");
}

/// <summary>The limits of the sign-in that an entry's own figures leave out.</summary>
internal sealed record SecondReading(string Source, string? Key, IReadOnlyList<Limit> Limits, DateTimeOffset? Read)
{
    /// Why the last try brought nothing.
    public string Problem { get; init; } = "";
}

internal sealed partial class AccountRow
{
    public SecondReading? Second { get; set; }
    public IReadOnlyList<LimitRow> SecondLimits { get => secondLimits; set { if (!secondLimits.SequenceEqual(value)) { secondLimits = value; Changed(""); } } }
    private IReadOnlyList<LimitRow> secondLimits = [];
    /// Above each of the two groups of limits in the details. Empty while there is only one.
    public string FirstTitle { get => firstTitle; set { if (firstTitle != value) { firstTitle = value; Changed(""); } } }
    private string firstTitle = "";
    public string SecondTitle { get => secondTitle; set { if (secondTitle != value) { secondTitle = value; Changed(""); } } }
    private string secondTitle = "";
    public string SecondNote { get => secondNote; set { if (secondNote != value) { secondNote = value; Changed(""); } } }
    private string secondNote = "";
    /// Whether both sign-ins of a Claude entry are there and whose they are.
    public string SignInStates { get => signInStates; set { if (signInStates != value) { signInStates = value; Changed(""); } } }
    private string signInStates = "";
    /// The lines about both say it too.
    public string IdentityAlone => signInStates.Length > 0 ? "" : Identity;
    /// The titles say it too.
    public string ReadWithAlone => firstTitle.Length > 0 ? "" : ReadWith;
}

/// The second sign-in of a Claude entry. It shows in the details only: warnings, the history, sums and the icon go by the entry's own figures.
internal sealed partial class MainModel
{
    private void ShowSignIns(IReadOnlyList<AccountRow> rows)
    {
        foreach (var row in rows)
        {
            row.SignInStates = ClaudeSignIns.States(row, rows);
            if (ClaudeSignIns.Second(row) is not { } source)
            {
                (row.Second, row.FirstTitle, row.SecondTitle, row.SecondNote, row.SecondLimits) = (null, "", "", "", []);
                continue;
            }
            if (row.Second is { } old && (old.Source != source || old.Key != ClaudeSignIns.KeyOf(row, source))) row.Second = null;
            var holder = ClaudeSignIns.Holder(row, source, rows);
            var (limits, read) = holder is not null ? (holder.RawLimits, holder.LastSuccess) : (row.Second?.Limits ?? [], row.Second?.Read);
            var shown = read is { } at ? Listing.Choose(limits.Where(l => Figures.StillHolds(l, at, now())).ToList(), Provider.Claude, Settings) : [];
            row.SecondLimits = shown.Select(l => LimitRow.From(l.Limit, Settings, now(), read, l.Label) with { IsPinned = l.Pinned }).ToList();
            row.FirstTitle = ClaudeSignIns.TitleOf(row, row.Source!, rows);
            row.SecondTitle = ClaudeSignIns.TitleOf(row, source, rows);
            row.SecondNote = holder is not null ? Phrase.Of($"Same account as “{holder.Name}”.")
                : row.Second is { Problem: { Length: > 0 } why } ? why
                : shown.Count == 0 ? Phrase.Of("Its limits are read with the next refresh.")
                : IsOld(now() - read!.Value) ? Phrase.Of($"As of {Wording.At(read.Value, now())}") : "";
        }
    }

    /// Reads the limits of the other sign-in when it is somebody else's. After the first reading worked, and with one more question to Claude, which the gate allows once a minute.
    private async Task ReadSecondAsync(AccountRow row, Account account, CancellationToken cancel)
    {
        if (ClaudeSignIns.Second(row) is not { } source || ClaudeSignIns.Holder(row, source, AllRows) is not null) return;
        var (key, before) = (ClaudeSignIns.KeyOf(row, source), row.Second);
        SecondReading next;
        try
        {
            using var giveUp = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            giveUp.CancelAfter(ReadGivesUpAfter);
            var report = await Task.Run(() => backend.ReadOtherUsage(account, source, giveUp.Token), giveUp.Token);
            next = new(source, key, report.Limits, now());
        }
        catch (Exception) when (cancel.IsCancellationRequested) { return; }
        // Nothing failed. What was known stays.
        catch (Exception e) when (e is TooSoonException or OfflineException) { return; }
        catch (Exception e)
        {
            var why = e is OperationCanceledException ? Phrase.Of("Claude took too long to answer.") : HiddenNames.Said(Problem.Describe(e, Phrase.Of("Usage couldn’t be read.")), Phrase.Of("Usage couldn’t be read."));
            if (e is BusyException { Wait: { } wait }) row.WaitUntil = now() + wait;
            // Once for each reason, as this can fail every few minutes.
            if (before?.Problem != why && Problem.IsNew(e)) Log(new(LogEvent.UsageFailed, row.Account, e));
            var isTheirs = before?.Source == source && before.Key == key;
            next = new(source, key, isTheirs ? before!.Limits : [], isTheirs ? before!.Read : null) { Problem = why };
        }
        // Somebody else signed in meanwhile, the checks were turned off, or the other one was chosen.
        if (!row.Account.Paused && ClaudeSignIns.Second(row) == source && ClaudeSignIns.KeyOf(row, source) == key) row.Second = next;
    }
}
