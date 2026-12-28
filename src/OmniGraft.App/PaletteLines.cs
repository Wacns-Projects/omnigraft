using System.Windows;

namespace OmniGraft.App;

/// <summary>All that can be gone to or done by typing it, from the main window or from that of a page. What is done is what the button with the same name does, with the same questions.</summary>
internal sealed class PaletteLines(MainWindow window, MainModel model, Window? from = null)
{
    internal const int Most = 50;
    /// Everything here is opened or shown, so these words need no explanation.
    private static readonly string[] Doing = ["go", "open", "show"];

    /// A line with what else finds it: words that stand nowhere on it, and the tags of its account.
    private sealed record Offer(FoundLine Line, string Words = "", IReadOnlyList<string>? Tags = null);

    /// The first of what fits, the best before the others, and how many fit. A search for the words somewhere else comes last and isn't counted.
    public (IReadOnlyList<FoundLine> Lines, int Count) For(string text)
    {
        var typed = TypedWords.Of(text);
        if (text.Length == 0)
        {
            // The lists of the page get their choices a moment after it is made, which is too late for words that are pasted.
            _ = window.SettingsHere;
            return ([.. Pages().Concat(Accounts()).Concat(Commands()).Select(o => o.Line)], 0);
        }
        var fits = Pages().Concat(Accounts()).Concat(Commands()).Concat(OwnWindows()).Concat(OfAccounts())
            .Select(o => (Line: o.Line with { Why = o.Line.Why.Length > 0 ? o.Line.Why : Why(typed, o) }, Rank: TypedWords.Rank(typed, o.Line.Name, o.Line.Place, o.Words + " " + string.Join(' ', o.Tags ?? []))))
            .Where(l => l.Rank is not null).Select(l => (l.Line, Rank: l.Rank!.Value))
            .Concat(Settings(typed)).OrderBy(l => l.Rank).ThenBy(l => l.Line.IsLast).Select(l => l.Line).ToList();
        var lines = fits.Take(Most).ToList();
        // Only leads to the search there. Reading them takes longer than typing.
        if (window.Reachable.Any(p => p is { Place: Place.Conversations, IsReady: true }))
            lines.Add(new("\uE8BD", $"Search conversations for “{text}”", "Conversations", () => { if (window.GoTo(Place.Conversations) is ChatsPage page) page.SearchBox.Text = text; }) { IsAnywhere = window.IsOut(Place.Conversations) });
        return (lines, fits.Count);
    }

    /// The names were hidden or can be seen again, so the lines have to be made anew.
    public event Action NamesChanged { add => model.NamesChanged += value; remove => model.NamesChanged -= value; }
    public AppKeys Keys => model.Keys;
    public void SwitchNames() => window.SwitchNames(from);

    private static string Why(IReadOnlyList<string> typed, Offer offer)
    {
        foreach (var word in typed.Where(w => TypedWords.With(w, [offer.Line.Name, offer.Line.Place]) is null))
        {
            if (TypedWords.With(word, offer.Tags ?? []) is { } tag) return "#" + tag;
            if (TypedWords.With(word, offer.Words.Split(' ')) is { } other && !Doing.Contains(other)) return SettingFinder.Other(other);
        }
        return "";
    }

    private IEnumerable<Offer> Pages() => window.Reachable.Where(p => p.IsReady)
        .Select(p => new Offer(new(p.Icon, p.Label, "Page", () => window.GoTo(p.Place)) { Keys = p.Keys, IsAnywhere = p.IsOut, Why = p.IsLeftOut ? "Hidden from the menu. Settings › Look shows it there again" : "" }, "go open"));

    /// Only for somebody who types it, as four more lines would push what is wanted more often out of sight.
    private IEnumerable<Offer> OwnWindows() => window.Reachable.Where(p => p.IsReady && MenuPages.CanGoOut(p.Place)).Select(p => p.IsOut
        ? new Offer(new("\uE72B", $"Bring {p.Label} back", "In its own window now", () => { window.BringBack(p.Place); window.GoTo(p.Place); }), "page main close separate return")
        : new Offer(new("\uE8A7", $"Open {p.Label} in its own window", "Page", () => { window.AwaitNothing(); window.OpenOut(p.Place); }) { IsAnywhere = true }, "separate detach pop out new beside second"));

    private IEnumerable<Offer> Accounts() => !model.ShowsList ? [] : model.Rows.Where(CanOpen)
        .Select(r => new Offer(new("\uE8A7", r.ActionSpoken, "Accounts", () => { At(r); _ = model.OpenAsync(r); }) { Look = Again(r, () => CanOpen(r)) }, "open show", r.Tags));

    private bool CanOpen(AccountRow row) => row.CanOpen && !row.Busy && model.Groups.First(g => g.Provider == row.Provider).Installed;

    /// All that the menu of an account has.
    private IEnumerable<Offer> OfAccounts() => !model.ShowsList ? [] : model.Rows.SelectMany(r =>
        window.Accounts.Actions.Where(a => a.Fits(r)).Select(a => new ActionLine(a, r))
            .Select(a => new Offer(new(a.Icon, a.Text, r.FullName, () => { At(r); a.Action.Do(r); }) { Keys = a.Keys ?? "", Look = Again(r, () => a.Action.Fits(r)) }, "", r.Tags))
            .Prepend(new(new("\uE946", "Details", r.FullName, () => { At(r); window.Accounts.Pane.TakeKeyboard(); }) { Look = Again(r, () => true) }, "more limits", r.Tags)));

    /// The palette can be open for long, while the account is removed, renamed or closed elsewhere.
    private Func<Task<string>> Again(AccountRow row, Func<bool> fits)
    {
        var was = row.Account;
        return async () => await model.LookAgainAsync(row, was) is { Length: > 0 } problem ? problem
            : fits() ? "" : $"{HiddenNames.FullName(was)} has changed, and this can’t be done with it now.";
    }

    /// Shows the account with its details, where the answer to most actions stands.
    private void At(AccountRow row)
    {
        window.ShowAccount(row);
    }

    private IEnumerable<Offer> Commands()
    {
        const string app = "OmniGraft";
        if (model.ShowsList)
        {
            yield return new(new("\uE72C", "Refresh usage", "Accounts", () => { window.GoTo(Place.Accounts); _ = model.RefreshAsync(asked: true); }) { Keys = model.Keys.Text(KeyAction.Refresh) }, "reload update limits all");
            yield return new(new("\uE710", "Add account", "Accounts", () => window.AddAccount(window, new())) { Keys = model.Keys.Text(KeyAction.AddAccount) }, "new create");
            if (window.Accounts.CanPick) yield return new(new("\uE762", "Choose several accounts", "Accounts", () => { window.GoTo(Place.Accounts); window.Accounts.StartPicking(); }), "select multiple many bulk tick");
            if (model.AllRows.Any(r => r.CanQuit) && model.Several.IsIdle)
            {
                yield return new(new("\uE777", "Restart all open accounts…", "Accounts", () => { window.GoTo(Place.Accounts); window.Accounts.EndAll(restarts: true); }) { IsLast = true }, "reopen every");
                yield return new(new("\uE711", "Close all open accounts…", "Accounts", () => { window.GoTo(Place.Accounts); window.Accounts.EndAll(restarts: false); }) { IsLast = true }, "quit end stop every");
            }
        }
        if (model.ShowsList) yield return new(new("\uE787", "When limits reset", "Usage and cost", () => (window.GoTo(Place.Usage) as TokensPage)?.ShowResets()), "calendar ics renew renewal reset time line dates subscription plan when");
        yield return new(new("\uE737", "Mini window", model.ShowMini ? "On screen now. This takes it away" : "Keeps a few limits on screen", () => model.ShowMini = !model.ShowMini) { IsAnywhere = true }, "small show hide");
        if (model.GoToRings is { } go) yield return new(new("\uE765", "Go to the rings", "At the edge of the screen. Escape goes back", () => { window.AwaitNothing(); go(); }) { IsAnywhere = true }, "mini window edge panel keyboard");
        if (model.Dictation.CanCancel) yield return new(new("\uE711", "Cancel dictation", "Dictation", model.Dictation.Cancel), "stop microphone");
        if (model.Dictation.HasWords) yield return new(new("\uE8C8", "Copy dictated words", "Dictation", model.Dictation.CopyWords), "clipboard speech");
        yield return new(new("\uEA8F", "Past notifications", "What OmniGraft told you, and what was held back", window.ShowNotices), "history earlier missed alerts messages list");
        if (model.OffersUpdate && model.CanUpdate) yield return new(new("\uE896", model.UpdateAction, "The new version of OmniGraft", () => _ = model.UpdateAsync()), "update version");
        else if (model.CanCheck) yield return new(new("\uE896", "Check for updates", app, () => _ = model.CheckForUpdateAsync(asked: true)), "new version");
        yield return new(new("\uED1A", model.HideNames ? "Show names again" : "Hide names and emails", app, SwitchNames) { Keys = model.Keys.Text(KeyAction.Names), IsAnywhere = true }, "privacy private screenshot anonymous sharing");
        yield return new(new("\uE789", "What’s new", app, () => window.ShowNews(window, new())), "changes version release notes");
        yield return new(new("\uE897", "How to use OmniGraft", app, () => window.ShowHelp(null)) { Keys = model.Keys.Text(KeyAction.Help) }, "help guide manual instructions learn questions");
        yield return new(new("\uE765", "Keyboard shortcuts", app, () => new KeysDialog(model) { Owner = window }.ShowDialog()), "keys hotkeys help change");
        if (window.Reachable.Any(p => p is { Place: Place.Conversations, IsReady: true }))
            yield return new(new("\uE72E", "Look for keys and passwords in conversations", "On this PC alone", () => (window.GoTo(Place.Conversations) as ChatsPage)?.LookForSecrets()), "secrets tokens leaked find scan credentials safety");
        if (window.Quit is { } quit) yield return new(new("\uE7E8", "Quit OmniGraft…", app, () => { if (model.AsksToEndPages || window.Confirm(QuitQuestion)) quit(); }) { IsLast = true }, "exit close end stop");
    }

    internal const string QuitQuestion = "Quit OmniGraft?\n\nAccounts that are open stay open. You get no notifications until you open OmniGraft again.";

    private IEnumerable<(FoundLine Line, int Rank)> Settings(IReadOnlyList<string> typed)
    {
        // Each of these lines begins with “Settings”, so typing that as well must not lose them. Alone, it is the page.
        var words = typed.Where(w => w.Length < 3 || !"settings".StartsWith(w, StringComparison.Ordinal)).ToList();
        var page = window.SettingsHere;
        return page.Find(string.Join(' ', words.Count > 0 ? words : typed)).Select(f => (page.Line(f, "Settings › ") with { Go = () => { window.Go(Place.Settings); page.Go(f.Setting); } }, f.Rank));
    }
}
