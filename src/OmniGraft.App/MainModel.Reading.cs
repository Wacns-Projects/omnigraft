using OmniGraft.Core;

namespace OmniGraft.App;

/// When the limits of an account are read, and what comes of it.
internal sealed partial class MainModel
{
    /// In minutes, or one of the two choices that aren't about time.
    public int PaceOf(AccountRow row) => Paces.Chosen(Settings, LinkTo(row)) ?? Settings.RefreshEvery;
    public int? OwnPaceOf(AccountRow row) => Paces.Chosen(Settings, LinkTo(row));
    public void ChoosePace(AccountRow row, int? every) { if (OwnPaceOf(row) != every) Choose(() => Paces.Choose(Settings, LinkTo(row), every)); }

    /// Reads the accounts whose time has come. Called every minute.
    public Task RefreshDueAsync() => RefreshAsync(false, Due);

    /// The window has come up, so its figures should be fresh.
    public Task WindowShownAsync() => RefreshAsync(false, r => PaceOf(r) != Settings.OnlyByHand && (r.LastRead is null || now() - r.LastRead >= StaysFresh && MayAskAgain(r)), shown: true);

    private bool Due(AccountRow row)
    {
        if (row.LastTried is not { } tried) return true;
        var every = PaceOf(row);
        var wait = every > 0 ? TimeSpan.FromMinutes(every) : LooksEvery;
        if (every > 0)
        {
            if (row.Refused is not null) return MayAskAgain(row);
            if (row.IsOpen == true && Settings.OpenOnesMoreOften && OwnPaceOf(row) is null) wait = Shorter(wait, OpenOnesEvery);
            // The network may only just be back, as after sleep.
            if (row.Failures > 0) wait = Shorter(wait, TimeSpan.FromMinutes(Math.Pow(2, Math.Min(row.Failures, 10))));
            // Only asks the files on this PC until the work is done.
            if (row.AtWork && !AppParts.LimitsAreHere(row.Provider) && OwnPaceOf(row) is null) wait = Shorter(wait, ReadAtMostEvery);
        }
        // The timer isn't exact, and a second too early must not cost a whole minute.
        return now() - tried >= wait - TimeSpan.FromSeconds(5);
    }

    /// A service that refused an account does so again until something is changed there, and counts every question.
    private bool MayAskAgain(AccountRow row) => row.Refused is null || row.LastRead is not { } read || now() - read >= RefusedAsksEvery - TimeSpan.FromSeconds(5);

    private static TimeSpan Shorter(TimeSpan a, TimeSpan b) => a < b ? a : b;

    /// Reads one account because the person asked for it. The answer shows with its figures. True when it was read.
    public async Task<bool> RefreshOneAsync(AccountRow row)
    {
        if (row.Asked == Asking) return false;
        (row.Asked, row.AskedAt, row.Opened) = (Asking, now(), "");
        // One under way may only look at the sign-in. If it does read, the next one is refused.
        var before = row.LastSuccess;
        while (row.Reading) await Task.Delay(50);
        // Its sign-in isn't ours to use any more.
        if (!AllRows.Contains(row)) { (row.Asked, row.AskedAt) = ("", null); return false; }
        var read = row.LastSuccess is { } success && success != before ? true : await ReadUsageAsync(row, asked: true);
        var at = now();
        // When figures were written down says how new they are, not when they were looked up.
        row.SayAsked(read == true ? AppParts.LimitsAreHere(row.Provider) && row.LastSuccess is { } noted ? () => Phrase.Of($"As of {Wording.At(noted, at)}") : () => UpdatedAt(at) : read is null && HoldsUsage ? () => UsageWaits : read == false || row.SignIn?.SignedIn == false || AwaitsSignIn(row) || !row.ChecksUsage ? Nothing : Refusal(row));
        row.AskedAt = at;
        SaveFigures();
        return read == true;
    }

    private Func<string> Refusal(AccountRow row)
    {
        var (app, at) = (Providers.Label(row.Account.Provider), now());
        return row.WaitUntil is { } end && end > at && !IsOffline ? () => Phrase.Of($"{app} asked OmniGraft to wait until {Wording.When(end, at)}.")
            : row.AtWork && AppParts.LimitsAreHere(row.Provider) ? () => Phrase.Of($"{app} hasn’t written anything newer.")
            : IsOffline ? () => Phrase.Of("Nothing was read.") + " " + WhyOffline
            : row.AwayWords is { } away ? away
            : row.AtWork ? () => Phrase.Of("Not checked, so that Antigravity isn’t interrupted.") : () => Phrase.Of("Checked less than a minute ago. Try again shortly.");
    }

    public async Task RefreshAsync(bool asked = false) => await RefreshAsync(asked, _ => true);

    private bool askedAgain, shownAgain;

    private async Task RefreshAsync(bool asked, Func<AccountRow, bool> which, bool shown = false, bool follows = false)
    {
        if (Refreshing)
        {
            // The one under way may cover only some accounts, or not ask the services at all.
            (askedAgain, shownAgain) = (askedAgain || asked, shownAgain || shown);
            return;
        }
        // Without any accounts, it still looks whether one of the apps has been installed.
        if (!asked && loaded && Rows.Any() && !Rows.Any(which)) return;
        Refreshing = true;
        (askedAgain, shownAgain) = (false, false);
        bool?[] read = [];
        try
        {
            // The omnigraft command, or Setup of one of the apps, may have changed the list.
            await LoadAsync();
            if (!ShowsList) return;
            memory.Trim();
            read = await Task.WhenAll(Rows.Where(which).ToList().Select(r => ReadUsageAsync(r, asked, asked || shown || PaceOf(r) > 0)));
            SaveFigures();
            // Before the answer, which is shown and read out at once.
            Refreshing = false;
            if (read.Any(r => r == true))
            {
                SayRefresh(Nothing);
                updatedAt = now();
                Changed(nameof(RefreshState));
            }
            else if (asked && !follows && HoldsUsage) SayRefresh(() => UsageWaits);
            else if (asked && !follows && IsOffline) SayRefresh(() => Phrase.Of("Nothing was read.") + " " + WhyOffline);
            else if (asked && !follows && read.All(r => r is null) && Rows.Any(r => r.LastRead is not null || r.HeldBack))
                SayRefresh((Rows.FirstOrDefault(r => r.WaitUntil > now()) ?? Rows.FirstOrDefault(r => r.AtWork && (!AppParts.LimitsAreHere(r.Provider) || Rows.All(a => a.AtWork || !a.ChecksUsage)))) is { } busy ? Refusal(busy) : () => Phrase.Of("Checked less than a minute ago. Try again shortly."));
            if (asked && read.Any(r => r == false))
            {
                var at = now();
                SayRefresh(read.Any(r => r == true) ? () => Phrase.Of($"{UpdatedAt(at)}, but not every account") : () => Phrase.Of("Usage couldn’t be read"));
            }
        }
        finally { Refreshing = false; }
        var (again, window) = (askedAgain, shownAgain);
        (askedAgain, shownAgain) = (false, false);
        // If this one read something, leaving that out the second time is no news.
        if (again) await RefreshAsync(asked: true, _ => true, follows: read.Any(r => r == true));
        else if (window) await WindowShownAsync();
    }

    /// An extra Antigravity account that may never have been signed in. Asking agy about one
    /// could start a sign-in nobody expects, so that is left until the person asks.
    private static bool AwaitsSignIn(AccountRow row) =>
        row.Account is { Provider: Provider.Antigravity, IsDefault: false } && row.SignIn is { SignedIn: null } && row.LastSuccess is null;

    /// Reads one account's usage. True when it was read, false when that failed, null when it was left out.
    /// Without service, only looks on this PC whether the account is signed in. One that is no try leaves the next refresh when it is due.
    private async Task<bool?> ReadUsageAsync(AccountRow row, bool asked = false, bool service = true, bool isTry = true)
    {
        // While somebody signs in, nothing else may use that login, whichever entry it is asked for.
        if (row.Reading || row.SigningIn || Same(row).Any(r => r.SigningIn) || HoldsUsage) return null;
        // Whether it is signed in is still looked at, as that is on this PC.
        service &= !IsOffline || AppParts.LimitsAreHere(row.Provider);
        row.Reading = true;
        var (tried, lastRead, note, before, wasAtWork) = (row.LastTried, row.LastRead, Nothing, row.LastSuccess, row.AtWork);
        TaskCompletionSource<bool?>? asking = null;
        bool? outcome = null;
        if (isTry) row.LastTried = now();
        var cancel = quitting.Token;
        var held = false;
        var account = row.Account;
        // The answer on its way is for the sign-in chosen before, which may be another person's.
        bool ChoseAnother() => LimitSource.Known(row.Account.ReadFrom) != LimitSource.Known(account.ReadFrom);
        try
        {
            await readers.WaitAsync(cancel);
            held = true;
            account = row.Account;
            var wasOut = row.SignIn is { SignedIn: false };
            var (signIn, usesKey) = await Task.Run(() => (backend.ReadSignIn(account), HasKey(account)), cancel);
            row.UsesKey = usesKey;
            var isNew = signIn != row.SignIn;
            row.SignIn = signIn;
            row.SignInEndText = SignInEndText(row);
            TellSignInEnds(row);
            if (!row.HasReadableLimits)
            {
                row.UsageNote = signIn.SignedIn == false ? row.SignsIn ? Phrase.Of("Choose “Sign in” in the menu of this account to use it.") : Phrase.Of($"Open {Providers.Label(account.Provider)} here to sign in.")
                    : Phrase.Of($"OmniGraft can’t read the limits of {Providers.Label(account.Provider)} yet.");
                return null;
            }
            ShowPaid(row);
            // Whoever signs in next may be somebody else, and not every sign-in says who that is. Each time, as it may have failed before.
            if (row.SignIn.SignedIn == false) memory.ForgetUnknown(account, null);
            if (row.SignIn.OutOfApp) memory.ForgetUnknown(account, LimitSource.App);
            if (row.SignIn.OutOfCommand) memory.ForgetUnknown(account, LimitSource.Command);
            if (row.Account.Paused)
            {
                Pause(row);
                return null;
            }
            if (row.SignIn.SignedIn == false)
            {
                Forget(row);
                row.UsageNote = usesKey ? Phrase.Of("A terminal uses the key that you gave this account. There are no limits to show for it.") : account.LimitsOnly ? Phrase.Of("There is no sign-in in this folder now. Usage shows here once you sign in with the tool it belongs to.")
                    : $"{(row.CanSignInHere ? Phrase.Of("Usage shows here once you sign in: open this account, or choose “Sign in” in its menu.") : Phrase.Of("Usage shows here once you open this account and sign in."))} {(account.IsDefault ? null : SignIn.Caution(account.Provider))}".TrimEnd();
                return null;
            }
            // "Sign in first" is no longer true.
            if (wasOut) row.UsageNote = "";
            // One that was asked for, but had to wait for Antigravity's work, is still wanted.
            if (!asked && !row.AtWork && AwaitsSignIn(row))
            {
                // Keeps the reason from the last time the person asked.
                if (!row.UsageFailed) row.UsageNote = Phrase.Of("Once you have signed in to this account, choose Refresh to see its usage.");
                return null;
            }
            // Before the service answers, so that nobody sees figures of an account that is no longer theirs.
            if (ForgetAnothers(row) || isNew) Arrange();
            Follow(row);
            if (!service)
            {
                if (isTry && row.Chosen.Count == 0 && !row.UsageFailed && row.UsageNote.Length == 0) row.UsageNote = IsOffline && !AppParts.LimitsAreHere(row.Provider) ? RowIsOffline : Phrase.Of("Choose Refresh to see this account’s usage.");
                return null;
            }
            // One answer is enough for every entry signed in to the account.
            while (Same(row).Select(r => r.Asking).FirstOrDefault(a => a is not null) is { } underWay)
            {
                var answer = await underWay;
                // Its checks were turned off meanwhile.
                if (row.Account.Paused) { Pause(row); return null; }
                if (answer is not null) return answer;
            }
            Follow(row);
            if (now() - row.LastRead < ReadAtMostEvery || row.WaitUntil > now())
            {
                // Another entry brought the figures just now.
                if (row.LastSuccess is { } given && given != before && row.ReadingIsCurrent) return true;
                LeaveOut(row);
                return null;
            }
            asking = new(TaskCreationOptions.RunContinuationsAsynchronously);
            row.Asking = asking.Task;
            (row.LastRead, row.HeldBack, row.AtWork, row.AwayWords, note) = (now(), false, false, null, row.NoteWords);
            // Now, so that a restart doesn't ask again too soon.
            SaveFigures();
            if (row.Chosen.Count == 0) row.UsageNote = Phrase.Of("Reading usage…");
            using var giveUp = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            giveUp.CancelAfter(ReadGivesUpAfter);
            var report = await Task.Run(() => backend.ReadUsage(account, giveUp.Token), giveUp.Token);
            // Turned off while the answer was on its way.
            if (row.Account.Paused) { Pause(row); return null; }
            if (ChoseAnother()) { LeaveOut(row); return null; }
            (row.RawLimits, row.SavedResets, row.SavedCount, row.Plan, row.Over) = (report.Limits, report.SavedResets, report.SavedCount, report.Plan ?? "", null);
            (row.Spending, row.Stopped, row.Source) = (report.Spending, report.Stopped, report.Source);
            row.Allowance = SignIn.AllowanceOf(report.Allowance, row.SignIn.Email);
            row.NoShortLimit = report.Limits.Count > 0 && !report.Limits.Any(l => l.Window is null || l.Window <= TimeSpan.FromDays(1));
            // Claude Code's sign-in doesn't say whose it is, and the app's may be for another organisation than a moment ago.
            row.Who = report.Source is null ? WhoIs(row) : report.Who;
            row.ReadAs = report.ReadAs;
            // One email address can have a plan of its own and a place in some workspaces.
            row.WhosePast = Figures.Mark(account, row.Allowance) ?? row.Who;
            row.FreeFor = row.Plan == "Free" ? row.Who ?? "" : null;
            ShowPaid(row);
            row.LastSuccess = report.AsOf ?? now();
            row.LastOf = null;
            (row.UsageFailed, row.Restored, row.IsOutdated, row.Failures, row.FailureLogged, row.WaitUntil) = (false, false, false, 0, null, null);
            row.IsOutdated = report.AsOf is { } noted && DailyShare.IsOld(now() - noted, PaceOf(row));
            row.UsageNote = row.RawLimits.Count == 0 ? Phrase.Of($"{Providers.Label(account.Provider)} reports no usage limits for this account.") : "";
            ShowLimits(row);
            // What was written down before is in the history already.
            if (report.AsOf is null || row.LastSuccess != before) Record(row);
            await ShareAsync(row);
            // Or while the other entries were looked at.
            if (row.Account.Paused) { Pause(row); SaveFigures(); return null; }
            Warn(row);
            TellOfEarlyResets(row);
            Log(new(LogEvent.UsageRead, row.Account));
            SaveFigures();
            outcome = true;
            await ReadSecondAsync(row, account, cancel);
            return outcome;
        }
        catch (Exception) when (cancel.IsCancellationRequested) { return null; }
        catch (Exception) when (row.Account.Paused) { Pause(row); return null; }
        catch (TooSoonException e)
        {
            // The omnigraft command came first. Nothing failed, so everything stays as it was and the next look tries again.
            (row.LastTried, row.LastRead, row.HeldBack) = (tried, lastRead, true);
            row.SayNote(ChoseAnother() ? Nothing : note);
            if (e.ServiceAsked) row.WaitUntil = e.Until;
            LeaveOut(row);
            SaveFigures();
            return null;
        }
        // Turned on just now. Nothing failed.
        catch (OfflineException)
        {
            (row.LastTried, row.LastRead) = (tried, lastRead);
            row.SayNote(ChoseAnother() ? Nothing : note);
            LeaveOut(row);
            return null;
        }
        // Nobody was asked, and the next look finds out whether its network is back.
        catch (WrongNetworkException e) when (!ChoseAnother())
        {
            (row.LastTried, row.LastRead, row.HeldBack, row.AwayWords) = (tried, lastRead, true, () => e.Message);
            row.ProblemWords = row.AwayWords;
            ShowOlder(row, row.ProblemWords);
            SaveFigures();
            return null;
        }
        catch (AtWorkException e) when (!ChoseAnother())
        {
            // Whoever signs in gets a new key, so old figures stay only when the sign-in names the same person.
            if (e is NotNotedException && row.Who is null && row.LastSuccess is not null)
            {
                Forget(row);
                row.LastSuccess = null;
                Arrange();
            }
            // Nothing failed, and nothing is known about what failed before. The next look in a minute tries again. Looking into Grok's log was a reading.
            (row.LastRead, row.HeldBack, row.AtWork) = (e is NotNotedException ? row.LastRead : lastRead, true, true);
            row.IsOutdated = row.LastSuccess is { } last && DailyShare.IsOld(now() - last, PaceOf(row));
            row.ProblemWords = () => e.Message;
            ShowOlder(row, row.ProblemWords);
            if (!wasAtWork) Log(new(LogEvent.UsageWaits, row.Account));
            await ShareAsync(row);
            if (row.Account.Paused) Pause(row);
            SaveFigures();
            return null;
        }
        // A wait still counts, as it is for the whole account.
        catch (Exception e) when (e is not BusyException && ChoseAnother()) { LeaveOut(row); return null; }
        catch (Exception e)
        {
            // Without a connection every account fails every few minutes. The first time tells enough, until it fails in another way or unless every check is wanted.
            var forLog = new LogEntry(LogEvent.UsageFailed, row.Account, e);
            if (Problem.IsNew(e) && Settings.LogNow != LogDetail.Off)
            {
                // Asked before it is logged, so that a line that couldn't be written counts as gone.
                var logged = (forLog.Text, backend.LogRound);
                if (row.FailureLogged != logged || LogDetail == LogDetail.Everything) Log(forLog);
                row.FailureLogged = logged;
            }
            var why = e is OperationCanceledException
                ? Phrase.Of($"{Providers.Label(row.Account.Provider)} took too long to answer.")
                : Problem.Describe(e, Phrase.Of("Usage couldn’t be read."));
            var problem = () => why;
            if (e is not BusyException) (row.IsUnpaid, row.Refused, row.Block) = (e is UnpaidException, e is RefusedException ? why : null, e as BlockedException);
            var refused = row.Refused;
            row.UsageFailed = true;
            row.Failures++;
            if (e is BusyException { Wait: { } wait })
            {
                var (app, at) = (Providers.Label(row.Account.Provider), now());
                row.WaitUntil = at + wait;
                problem = () => refused is null ? Phrase.Of($"{app} is getting too many usage checks and asked to wait. OmniGraft can read it again from {Wording.When(at + wait, at)}.")
                    : Phrase.Of($"{refused} OmniGraft can ask again from {Wording.When(at + wait, at)}.");
            }
            row.ProblemWords = problem;
            ShowOlder(row, problem);
            await ShareAsync(row);
            var paused = row.Account.Paused;
            if (paused) Pause(row);
            SaveFigures();
            return paused ? null : outcome = false;
        }
        finally
        {
            // The note may have changed too.
            (row.Reading, row.Asking, row.Written) = (false, null, null);
            asking?.SetResult(outcome);
            if (held) readers.Release();
            // It may only now be known whose account it is.
            Arrange();
            UsageShown?.Invoke();
        }
    }

    /// Forgets figures of somebody who was signed in before, or of another organisation. Only when that is certain.
    private static bool ForgetAnothers(AccountRow row)
    {
        if (row.SignIn is not { } signIn) return false;
        // The mark of an allowance only matters for a sign-in that names nobody.
        var namesNobody = row.Account.Provider == Provider.ChatGpt && signIn is { SignedIn: true, Email: null };
        // Who names the organisation only, and two people can be in one.
        if (!Figures.AreAnothers(row.Account, signIn, namesNobody ? row.Who ?? row.Allowance : row.Who, row.ReadAs, row.Source)) return false;
        Forget(row);
        (row.LastSuccess, row.UsageNote) = (null, "");
        return true;
    }

    private bool HasKey(Account account)
    {
        if (StartVariables.KeysOf(account).Count == 0) return false;
        try { return backend.StartOf(account).Variables.Any(v => StartVariables.IsKey(v.Name, account)); }
        // Opening it says so.
        catch (Exception e) when (e is not OutOfMemoryException) { return false; }
    }

    /// Keeps what was read before, with why there is nothing newer.
    private void ShowOlder(AccountRow row, Func<string> why)
    {
        // A limit that has reset since says nothing about now.
        var holding = row.RawLimits.Where(l => Figures.StillHolds(l, row.LastSuccess ?? now(), now())).ToList();
        if (holding.Count < row.RawLimits.Count) { row.OverOf = row.LastSuccess; KeepOver(row, holding); }
        row.RawLimits = holding;
        ShowLimits(row);
        row.SayNote(AsRead(row, why));
    }

    /// Why there is nothing newer, with the time of the figures unless they are current all the same.
    private Func<string> AsRead(AccountRow row, Func<string> why)
    {
        var at = now();
        return row.Chosen.Count > 0 && !(row.UsageFailed && row.IsCurrent) && row.ReadAt is { } last ? () => Phrase.Of($"Shown as of {Wording.At(last, at)}. {why()}") : why;
    }

    /// The other entries signed in to the same account.
    private IEnumerable<AccountRow> Same(AccountRow row) => row.Shares is { } whose ? AllRows.Where(r => r != row && r.Shares == whose) : [];

    /// Takes over what another entry for the same account has learned since, and the minute or the wait it started.
    private void Follow(AccountRow row)
    {
        var same = Same(row).ToList();
        // Not figures from before somebody else signed in there.
        if (same.Where(r => r.Who == WhoIs(r) && r.LastSuccess > (row.LastSuccess ?? DateTimeOffset.MinValue)).MaxBy(r => r.LastSuccess) is { } newer) Give(newer, row);
        foreach (var other in same)
        {
            if (other.LastRead > (row.LastRead ?? DateTimeOffset.MinValue)) row.LastRead = other.LastRead;
            if (other.WaitUntil > (row.WaitUntil ?? DateTimeOffset.MinValue)) row.WaitUntil = other.WaitUntil;
        }
    }

    /// Gives what came of a reading to the other entries signed in to the same account.
    private async Task ShareAsync(AccountRow row)
    {
        foreach (var other in Same(row).ToList())
        {
            var account = other.Account;
            var signIn = await Task.Run(() => backend.ReadSignIn(account));
            // Somebody else may have signed in there. Its own look, at the next chance, finds that out.
            if ((signIn.SignedIn, signIn.Allowance, signIn.Email) != (other.SignIn?.SignedIn, other.SignIn?.Allowance, other.SignIn?.Email)) { other.LastTried = null; continue; }
            // Removed, or its checks turned off meanwhile.
            if (!Same(row).Contains(other)) continue;
            other.SignIn = signIn;
            Give(row, other);
        }
        // Entries of Claude keep their own readings. But whoever has signed in there since must not get this one.
        foreach (var other in row.Joined.Where(r => r != row && r.Shares is null).ToList())
        {
            var account = other.Account;
            var signIn = await Task.Run(() => backend.ReadSignIn(account));
            // A reading under way has looked by itself.
            if (other.Reading || other.SigningIn || other.Account != account || signIn == other.SignIn) continue;
            other.SignIn = signIn;
            ForgetAnothers(other);
            Arrange();
            if (!other.Joined.Contains(row)) other.LastTried = null;
        }
    }

    private void Give(AccountRow from, AccountRow to)
    {
        var isNew = !from.Restored && from.LastSuccess > (to.LastSuccess ?? DateTimeOffset.MinValue);
        (to.RawLimits, to.SavedResets, to.SavedCount, to.Plan, to.Spending, to.Stopped) = (from.RawLimits, from.SavedResets, from.SavedCount, from.Plan, from.Spending, from.Stopped);
        (to.Source, to.Allowance, to.NoShortLimit, to.OverOf, to.Over) = (from.Source, from.Allowance, from.NoShortLimit, from.OverOf, from.Over);
        (to.LastTried, to.LastRead, to.LastSuccess, to.WaitUntil) = (from.LastTried, from.LastRead, from.LastSuccess, from.WaitUntil);
        (to.UsageFailed, to.Failures, to.Restored, to.HeldBack, to.AtWork, to.IsOutdated) = (from.UsageFailed, from.Failures, from.Restored, false, from.AtWork, from.IsOutdated);
        to.SayNote(from.NoteWords);
        to.ProblemWords = from.ProblemWords;
        if (to.Failures == 0) to.FailureLogged = null;
        // Each entry has marks of its own.
        to.Who = WhoIs(to);
        to.WhosePast = Figures.Mark(to.Account, to.Allowance) ?? to.Who;
        to.FreeFor = to.Plan == "Free" ? to.Who ?? "" : null;
        ShowPaid(to);
        ShowLimits(to);
        if (isNew) Record(to);
    }

    /// Adds the figures just read to the account's history.
    private void Record(AccountRow row)
    {
        if (!Settings.KeepHistory || row.LastSuccess is not { } read) return;
        memory.Add(row.Account, ReadingsOf(row, read));
    }

    private static List<LimitReading> ReadingsOf(AccountRow row, DateTimeOffset read) =>
        row.RawLimits.Select(l => new LimitReading(read, l.Name, l.Remaining, l.Resets, row.Source, row.WhosePast, PersonOf(row), row.Plan.Length > 0 ? row.Plan : null, l.Extra, row.SavedCount)).ToList();

    /// It is too soon to read this account again.
    private void LeaveOut(AccountRow row)
    {
        if (row.Chosen.Count > 0) return;
        // A wait outlasts what was said before it, except why the last reading failed.
        if (row.UsageNote.Length == 0 || row.WaitUntil > now() && !row.UsageFailed) row.SayNote(Refusal(row));
        // Nothing to show yet, so the next look in a minute reads it.
        if (!(row.WaitUntil > now()) && row.Refused is null) row.LastTried = null;
    }
}
