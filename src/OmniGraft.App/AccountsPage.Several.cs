using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using OmniGraft.Core;

namespace OmniGraft.App;

/// Several accounts at once. While they are chosen, each row has a box and a click ticks it. Only accounts on screen are chosen, so that nothing
/// is done with one that nobody sees.
internal partial class AccountsPage
{
    public static readonly DependencyProperty IsPickingProperty = DependencyProperty.Register(nameof(IsPicking), typeof(bool), typeof(AccountsPage));

    /// Where a choice with Shift begins, and what the last one added. Another one from there takes its place.
    private AccountRow? anchor;
    private IReadOnlyList<AccountRow> ranged = [];
    /// What can be done with them covers the list, where there is no room beside it. So it only opens when asked for.
    private bool opensSeveral;
    private IReadOnlyList<SeveralAction> severalActions = [];
    private readonly HashSet<AccountRow> watched = [];

    /// Several accounts are being chosen.
    public bool IsPicking { get => (bool)GetValue(IsPickingProperty); private set => SetValue(IsPickingProperty, value); }
    /// In the order of the list.
    internal IReadOnlyList<AccountRow> Picked => [.. Listed.Where(r => r.IsPicked)];
    private IEnumerable<AccountRow> Listed => model.Groups.Where(g => !g.IsHidden).SelectMany(g => g.Listed);
    internal bool CanPick => model.ShowsList && model.Rows.Skip(1).Any();
    /// Something is open that Escape closes.
    internal bool HasMore => chosen is not null || IsPicking;

    private const string Choosing = "choose";

    private void StartSeveral()
    {
        severalActions =
        [
            new(Choosing, "\uE762", Phrase.Of("All in the list"), _ => true, rows => PickAll(rows)) { OnlyChooses = true },
            new(Choosing, "\uE9D5", Phrase.Of("Only the open ones"), r => r.IsOpen == true, rows => PickAll(rows)) { OnlyChooses = true },
            new(SeveralWork.Open, "\uE8A7", Phrase.Of("Open", "an account"), r => r.CanOpen && r.Installed && (r.IsOpen == false || r.IsInTerminal), rows => _ = model.Several.OpenAsync(rows)),
            new(SeveralWork.Open, "\uE777", Phrase.Of("Restart…"), r => r.CanQuit, rows => End(rows, restarts: true)) { IsForAllOpen = true },
            new(SeveralWork.Open, "\uE711", Phrase.Of("Close…"), r => r.CanQuit, rows => End(rows, restarts: false)) { IsForAllOpen = true },
            new(SeveralWork.Limits, "\uE72C", Phrase.Of("Refresh usage"), r => r.ChecksUsage, rows => _ = model.Several.RefreshAsync(rows)),
            new(SeveralWork.Limits, "\uE73E", Phrase.Of("Turn usage checks on"), r => r.Account.Paused && r.HasReadableLimits, rows => _ = model.Several.CheckAsync(rows, checks: true)),
            new(SeveralWork.Limits, "\uE769", Phrase.Of("Turn usage checks off"), r => r.ChecksUsage, rows => _ = model.Several.CheckAsync(rows, checks: false)),
            new(SeveralWork.Account, "\uE8EC", Phrase.Of("Colour and tags…"), _ => true, rows => { if (HiddenNames.MayShowReal(Host)) new SeveralDialog(Host, model, rows).ShowDialog(); }),
            new(SeveralWork.Remove, "\uE74D", Phrase.Of("Remove…"), r => r.IsExtra && r.IsOpen != true, Remove) { IsLast = true },
        ];
        SeveralPane.Leave += Leave;
        SeveralButton.Click += (_, _) => { if (SeveralButton.IsChecked == true) StartPicking(); else StopPicking(); };
        model.PropertyChanged += (_, _) => { Prune(); ShowSeveral(); };
        model.Polled += ShowSeveral;
        model.Several.PropertyChanged += (_, _) => { ShowSeveral(); oldIn?.OldChanged(); };
        model.Several.Ended += TellEnd;
        ShowSeveral();
    }

    /// The one shown now becomes the first of them.
    internal void StartPicking()
    {
        if (IsPicking) return;
        var first = chosen;
        if (first is not null) (first.IsChosen, chosen) = (false, null);
        Pane.Show(null, Actions);
        (IsPicking, SeveralButton.IsChecked, opensSeveral, anchor, ranged) = (true, true, false, first, []);
        model.Several.Forget();
        if (first is not null) first.IsPicked = true;
        ShowSeveral();
        Fit();
        TellCount();
    }

    internal void StopPicking()
    {
        if (!IsPicking) return;
        var hadKeyboard = Has(SeveralPane) || Has(PickBar) || Held is CheckBox { DataContext: AccountRow };
        foreach (var row in model.AllRows) row.IsPicked = false;
        (IsPicking, SeveralButton.IsChecked, opensSeveral, anchor, ranged) = (false, false, false, null, []);
        ShowSeveral();
        Fit();
        if (hadKeyboard) GiveKeyboard(SeveralButton.IsVisible ? SeveralButton : AddButton);
    }

    /// Closes what was opened last: what can be done, where it covers the list, then the choice.
    internal void Leave()
    {
        if (!IsPicking) { Choose(null); return; }
        if (!IsCovered) { StopPicking(); return; }
        opensSeveral = false;
        Fit();
        GiveKeyboard(ActionsButton);
    }

    private void OpenSeveral(object sender, RoutedEventArgs e)
    {
        opensSeveral = true;
        Fit();
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, SeveralPane.TakeKeyboard);
    }

    private void EndPicking(object sender, RoutedEventArgs e) => StopPicking();

    /// Ticks an account, or takes the tick away.
    internal void Pick(AccountRow row)
    {
        StartPicking();
        row.IsPicked = !row.IsPicked;
        (anchor, ranged) = (row, []);
        PickChanged();
    }

    /// Ticks all from the last one to this one. What was ticked before stays.
    internal void PickTo(AccountRow row)
    {
        StartPicking();
        var all = Listed.ToList();
        anchor = anchor is not null && all.Contains(anchor) ? anchor : row;
        var (from, to) = (all.IndexOf(anchor), all.IndexOf(row));
        if (to < 0) return;
        foreach (var old in ranged) old.IsPicked = false;
        ranged = [.. all.Skip(Math.Min(from, to)).Take(Math.Abs(to - from) + 1).Where(r => !r.IsPicked)];
        foreach (var its in ranged) its.IsPicked = true;
        PickChanged();
    }

    /// Exactly these.
    private void PickAll(IReadOnlyList<AccountRow> rows)
    {
        StartPicking();
        foreach (var row in Listed) row.IsPicked = rows.Contains(row);
        (anchor, ranged) = (null, []);
        PickChanged();
    }

    private void PickChanged()
    {
        model.Several.Forget();
        ShowSeveral();
        TellCount();
    }

    private void TellCount() => MainWindow.Tell(this, Count(Picked.Count));

    /// What the list leaves out by now, or what is gone, isn't chosen any more.
    private void Prune()
    {
        if (!IsPicking) return;
        var listed = Listed.ToHashSet();
        foreach (var row in model.AllRows.Where(r => r.IsPicked && !listed.Contains(r))) row.IsPicked = false;
        ranged = [.. ranged.Where(listed.Contains)];
        if (!CanPick) StopPicking();
    }

    private static string Count(int count) => count == 0 ? Phrase.Of("No account chosen") : Phrase.Count(count, $"1 account chosen", $"{Numbers.Count(count):count} accounts chosen");

    private void PickedChanged(object? sender, PropertyChangedEventArgs e) => ShowSeveral();

    private void ShowSeveral()
    {
        SeveralButton.Visibility = CanPick ? Visibility.Visible : Visibility.Collapsed;
        var rows = IsPicking ? Picked : [];
        // What fits them changes with them.
        foreach (var old in watched.Except(rows).ToList()) { old.PropertyChanged -= PickedChanged; watched.Remove(old); }
        foreach (var its in rows) if (watched.Add(its)) its.PropertyChanged += PickedChanged;
        if (!IsPicking) return;
        var work = model.Several;
        List<AccountRow> listed = [.. Listed];
        var groups = new List<SeveralGroup>();
        void Add(string name, string key, IEnumerable<(SeveralAction Action, IReadOnlyList<AccountRow> From)> actions, int of)
        {
            var lines = actions.Select(a => new SeveralLine(a.Action, [.. a.From.Where(a.Action.Fits)], of, work.IsIdle || a.Action.OnlyChooses)).Where(l => l.Rows.Count > 0).ToList();
            var answer = work.AnswerIn(key);
            if (lines.Count > 0 || answer.Length > 0) groups.Add(new(name, lines, answer));
        }
        // Only what would change the choice.
        Add(Phrase.Of("Choose", "a heading"), Choosing, severalActions.Where(a => a.OnlyChooses && !listed.Where(a.Fits).SequenceEqual(rows)).Select(a => (a, (IReadOnlyList<AccountRow>)listed)), rows.Count);
        if (rows.Count == 0) Add(Phrase.Of("All open accounts"), SeveralWork.Open, severalActions.Where(a => a.IsForAllOpen).Select(a => (a, (IReadOnlyList<AccountRow>)[.. model.AllRows])), model.AllRows.Count(r => r.IsOpen == true));
        foreach (var key in new[] { SeveralWork.Open, SeveralWork.Limits, SeveralWork.Account, SeveralWork.Remove }.Skip(rows.Count == 0 ? 1 : 0))
            Add(ActionGroup.NameOf(key), key, severalActions.Where(a => a.Key == key && rows.Count > 0).Select(a => (a, rows)), rows.Count);
        var names = rows.Count == 0 ? Phrase.Of("Tick accounts in the list. Ctrl or Shift with a click does the same.")
            : string.Join(Phrase.Comma, rows.Take(rows.Count > 5 ? 4 : 5).Select(r => HiddenNames.WithApp(r.Account, usual: Phrase.Of("default", "an account"))));
        if (rows.Count - 4 is > 1 and var more) names = Phrase.Count(more, $"{names} and 1 more", $"{names} and {Numbers.Count(more):count} more");
        var (before, age) = (PickAnswer.Text, AnswerAge);
        SeveralPane.Show(Count(rows.Count), names, groups);
        PickCount.Text = Count(rows.Count);
        // The reasons would take the room of the list.
        PickAnswer.Text = work.Newest.Split('\n') is { Length: > 1 } lines ? $"{lines[0]} {Phrase.Of("See Actions.")}" : work.Newest;
        Messages.SetCopies(PickAnswer, work.Newest);
        PickAnswer.Visibility = work.Newest.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (Messages.IsRewriting || PickAnswer.Text == before) KeepAge(age);
    }

    /// The answer stands in the bar and with its button, of which one is on screen or both. It is as new in each, also when it is written anew, so that the key for messages finds it.
    private long AnswerAge => Math.Max(Messages.NewsAt(PickAnswer), SeveralPane.Answer is { } text ? Messages.NewsAt(text) : 0);
    private void KeepAge(long age)
    {
        if (age == 0) return;
        Messages.GiveAge(PickAnswer, age);
        if (!SeveralPane.IsVisible) return;
        SeveralPane.UpdateLayout();
        if (SeveralPane.Answer is { } text) Messages.GiveAge(text, age);
    }

    /// Read out beside the button. When that isn't on screen any more, the message above the pages says it.
    private void TellEnd(Func<string> answer)
    {
        ShowSeveral();
        if (oldIn is { } group)
        {
            oldIn = null;
            group.RestartSays = answer;
            _ = ForgetOldAsync(group, answer);
            if (IsVisible) { MainWindow.Tell(this, answer()); return; }
            model.Say(answer, model.Several.HasFailed);
            return;
        }
        if (IsVisible && IsPicking)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { if ((SeveralPane.IsVisible ? SeveralPane.Saying(model.Several.Newest) : PickAnswer) is { } text) MainWindow.Announce(text); KeepAge(AnswerAge); });
            return;
        }
        // One account has its answer in the list and in its details. It can have left the list, such as one that is closed now and only open ones are shown.
        // When that is all that was wanted, nothing needs to be said.
        if (!IsVisible || model.Several.One is not { } one || model.Several.HasFailed && !Listed.Contains(one)) model.Say(answer, model.Several.HasFailed);
    }

    /// The question is about these, whatever is chosen when it is answered.
    private void End(IReadOnlyList<AccountRow> rows, bool restarts, IReadOnlyList<AccountRow>? stays = null, bool gently = false)
    {
        // From the details of one account, whose buttons stay on.
        if (!model.Several.IsIdle && rows is [var one])
        {
            // It says how that goes already.
            if (one == model.Several.One) return;
            var isToo = model.Several.IsAbout(one);
            one.SayOpened(() => Phrase.Of(isToo ? "OmniGraft is still at work on this and other accounts. Try again when it is done." : "OmniGraft is still at work on other accounts. Try again when it is done."));
            one.OpenedAt = model.Now;
            return;
        }
        _ = model.Several.EndAsync(rows, restarts, question => QuestionBox.Asks(Host, question, image: MessageBoxImage.Question),
            stays ?? [.. (Picked.Count > 0 ? Picked : model.AllRows).Where(r => r.IsOpen == true && r.Account.IsDefault)], gently);
    }

    /// The group whose line has the button that was pressed. What comes of it stands there, unless it is about one account only, which has it itself.
    private AppGroup? oldIn;

    /// Restarts just those that an update of the app left open in the version before it. None is stopped by force.
    private async void RestartOld(object sender, RoutedEventArgs e)
    {
        var group = (AppGroup)((FrameworkElement)sender).DataContext;
        if (group.OldToRestart is not { Count: > 0 } rows) return;
        if (!model.Several.IsIdle)
        {
            _ = ForgetOldAsync(group, group.RestartSays = () => Phrase.Of("OmniGraft is still at work on other accounts. Try again when it is done."));
            return;
        }
        oldIn = rows.Count > 1 ? group : null;
        if (oldIn is not null) group.RestartSays = () => model.Several.Doing;
        group.IsRestarting = true;
        try { await model.Several.EndAsync(rows, restarts: true, question => QuestionBox.Asks(Host, question, image: MessageBoxImage.Question), group.OldToLeave, gently: true); }
        finally
        {
            // A No leaves no answer.
            if (oldIn == group || rows.Count == 1) group.RestartSays = () => "";
            oldIn = null;
            group.IsRestarting = false;
        }
    }

    /// The answer goes after five minutes, as that about an update of Claude does.
    private static async Task ForgetOldAsync(AppGroup group, Func<string> answer)
    {
        await Task.Delay(TimeSpan.FromMinutes(5));
        if (group.RestartSays == answer) group.RestartSays = () => "";
    }

    /// Every account that is open, also those that a search or filter leaves out and those of hidden apps, as the question names them.
    internal void EndAll(bool restarts)
    {
        PickAll([]);
        opensSeveral = true;
        Fit();
        UpdateLayout();
        SeveralPane.TakeKeyboard();
        if (model.AllRows.Where(r => r.CanQuit).ToList() is { Count: > 0 } open) End(open, restarts);
    }

    /// With the real names, so that nobody removes another account than they mean.
    private void Remove(IReadOnlyList<AccountRow> rows)
    {
        if (!HiddenNames.MayShowReal(Host)) return;
        var open = Picked.Where(r => r.IsExtra && r.IsOpen == true).ToList();
        if (QuestionBox.Asks(Host, RemoveQuestion(rows, open))) _ = model.Several.RemoveAsync(rows);
    }

    internal static string RemoveQuestion(IReadOnlyList<AccountRow> rows, IReadOnlyList<AccountRow> open) =>
        Phrase.Count(rows.Count, $"Remove 1 account from OmniGraft?", $"Remove {Numbers.Count(rows.Count):count} accounts from OmniGraft?") + $"\n\n{SeveralWork.ByApp(rows, r => r.RealNameShown, counts: false)}\n\n"
        + Phrase.Of("Their files stay where they are, with the sign-ins in them. To delete the files too, remove accounts one by one.")
        + (open.Count == 0 ? "" : $"\n\n{Phrase.Of("Still open, so not removed:")}\n{SeveralWork.ByApp(open, r => r.RealNameShown, counts: false)}");

    private void TickRow(object sender, RoutedEventArgs e)
    {
        var box = (CheckBox)sender;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) PickTo(Row(box)); else Pick(Row(box));
        // It has changed itself already, which may not be what came of it.
        box.GetBindingExpression(ToggleButton.IsCheckedProperty)?.UpdateTarget();
    }

    /// Ctrl and Shift with the keyboard at a row, as in the lists of Windows.
    private bool PickByKey(KeyEventArgs e)
    {
        if (!CanPick || !Has(Body) || Held is not FrameworkElement { DataContext: AccountRow row } || !Listed.Contains(row)) return false;
        switch (KeyList.Of(e), Keyboard.Modifiers)
        {
            case (Key.Space, ModifierKeys.Control): if (!e.IsRepeat) Pick(row); break;
            case (Key.Space, ModifierKeys.Shift): if (!e.IsRepeat) PickTo(row); break;
            case (Key.Up or Key.Down, ModifierKeys.Shift): PickNext(row, KeyList.Of(e) == Key.Up); break;
            default: return false;
        }
        e.Handled = true;
        return true;
    }

    private void PickNext(AccountRow row, bool up)
    {
        var all = Listed.ToList();
        if (all.ElementAtOrDefault(all.IndexOf(row) + (up ? -1 : 1)) is not { } next) return;
        if (!IsPicking || anchor is null) { StartPicking(); anchor = row; }
        PickTo(next);
        UpdateLayout();
        if (Parts(Scroller).OfType<CheckBox>().FirstOrDefault(b => b.DataContext == next) is { } box) { GiveKeyboard(box); box.BringIntoView(); }
    }

    private void CanPickAll(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = CanPick;
    private void PickAll(object sender, ExecutedRoutedEventArgs e) => PickAll([.. Listed]);

    public override void NamesChanged() { model.Several.NamesChanged(); ShowSeveral(); Fit(); }

    /// For pictures.
    internal void ShowSeveral(IReadOnlyList<AccountRow> rows, bool opens)
    {
        PickAll(rows);
        opensSeveral = opens;
        Fit();
    }
}
