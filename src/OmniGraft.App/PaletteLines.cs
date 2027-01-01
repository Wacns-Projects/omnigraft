using System.Windows;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>All that can be gone to or done by typing it, from the main window or from that of a page. What is done is what the button with the same name does, with the same questions.</summary>
internal sealed class PaletteLines(MainWindow window, MainModel model, Window? from = null)
{
    internal const int Most = 50;
    /// Everything here is opened or shown, so these words need no explanation.
    private static string[] Doing => Phrase.Of("go open show", "words to search for").Split(' ');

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
            lines.Add(new("\uE8BD", Phrase.Of($"Search conversations for “{text}”"), Phrase.Of("Conversations"), () => { if (window.GoTo(Place.Conversations) is ChatsPage page) page.SearchBox.Text = text; }) { IsAnywhere = window.IsOut(Place.Conversations) });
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
        .Select(p => new Offer(new(p.Icon, p.Label, Phrase.Of("Page", "a page of the app"), () => window.GoTo(p.Place)) { Keys = p.Keys, IsAnywhere = p.IsOut, Why = p.IsLeftOut ? Phrase.Of("Hidden from the menu. Settings › Look shows it there again") : "" }, Phrase.Of("go open", "words to search for")));

    /// Only for somebody who types it, as four more lines would push what is wanted more often out of sight.
    private IEnumerable<Offer> OwnWindows() => window.Reachable.Where(p => p.IsReady && MenuPages.CanGoOut(p.Place)).Select(p => p.IsOut
        ? new Offer(new("\uE72B", Phrase.Of($"Bring {p.Label} back"), Phrase.Of("In its own window now"), () => { window.BringBack(p.Place); window.GoTo(p.Place); }), Phrase.Of("page main close separate return", "words to search for"))
        : new Offer(new("\uE8A7", Phrase.Of($"Open {p.Label} in its own window"), Phrase.Of("Page", "a page of the app"), () => { window.AwaitNothing(); window.OpenOut(p.Place); }) { IsAnywhere = true }, Phrase.Of("separate detach pop out new beside second", "words to search for")));

    private IEnumerable<Offer> Accounts() => !model.ShowsList ? [] : model.Rows.Where(CanOpen)
        .Select(r => new Offer(new("\uE8A7", r.ActionSpoken, Phrase.Of("Accounts"), () => { At(r); _ = model.OpenAsync(r); }) { Look = Again(r, () => CanOpen(r)) }, Phrase.Of("open show", "words to search for"), r.Tags));

    private bool CanOpen(AccountRow row) => row.CanOpen && !row.Busy && model.Groups.First(g => g.Provider == row.Provider).Installed;

    /// All that the menu of an account has.
    private IEnumerable<Offer> OfAccounts() => !model.ShowsList ? [] : model.Rows.SelectMany(r =>
        window.Accounts.Actions.Where(a => a.Fits(r)).Select(a => new ActionLine(a, r))
            .Select(a => new Offer(new(a.Icon, a.Text, r.FullName, () => { At(r); a.Action.Do(r); }) { Keys = a.Keys ?? "", Look = Again(r, () => a.Action.Fits(r)) }, "", r.Tags))
            .Prepend(new(new("\uE946", Phrase.Of("Details", "of an account"), r.FullName, () => { At(r); window.Accounts.Pane.TakeKeyboard(); }) { Look = Again(r, () => true) }, Phrase.Of("more limits", "words to search for"), r.Tags)));

    /// The palette can be open for long, while the account is removed, renamed or closed elsewhere.
    private Func<Task<string>> Again(AccountRow row, Func<bool> fits)
    {
        var was = row.Account;
        return async () => await model.LookAgainAsync(row, was) is { Length: > 0 } problem ? problem
            : fits() ? "" : Phrase.Of($"{HiddenNames.FullName(was)} has changed, and this can’t be done with it now.");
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
            yield return new(new("\uE72C", Phrase.Of("Refresh usage"), Phrase.Of("Accounts"), () => { window.GoTo(Place.Accounts); _ = model.RefreshAsync(asked: true); }) { Keys = model.Keys.Text(KeyAction.Refresh) }, Phrase.Of("reload update limits all", "words to search for"));
            yield return new(new("\uE710", Phrase.Of("Add account"), Phrase.Of("Accounts"), () => window.AddAccount(window, new())) { Keys = model.Keys.Text(KeyAction.AddAccount) }, Phrase.Of("new create", "words to search for"));
            if (window.Accounts.CanPick) yield return new(new("\uE762", Phrase.Of("Choose several accounts"), Phrase.Of("Accounts"), () => { window.GoTo(Place.Accounts); window.Accounts.StartPicking(); }), Phrase.Of("select multiple many bulk tick", "words to search for"));
            if (model.AllRows.Any(r => r.CanQuit) && model.Several.IsIdle)
            {
                yield return new(new("\uE777", Phrase.Of("Restart all open accounts…"), Phrase.Of("Accounts"), () => { window.GoTo(Place.Accounts); window.Accounts.EndAll(restarts: true); }) { IsLast = true }, Phrase.Of("reopen every", "words to search for"));
                yield return new(new("\uE711", Phrase.Of("Close all open accounts…"), Phrase.Of("Accounts"), () => { window.GoTo(Place.Accounts); window.Accounts.EndAll(restarts: false); }) { IsLast = true }, Phrase.Of("quit end stop every", "words to search for"));
            }
        }
        if (model.ShowsList) yield return new(new("\uE787", Phrase.Of("When limits reset"), Phrase.Of("Usage and cost"), () => (window.GoTo(Place.Usage) as TokensPage)?.ShowResets()), Phrase.Of("calendar ics renew renewal reset time line dates subscription plan when", "words to search for"));
        yield return new(new("\uE737", Phrase.Of("Mini window"), Phrase.Of(model.ShowMini ? "On screen now. This takes it away" : "Keeps a few limits on screen"), () => model.ShowMini = !model.ShowMini) { IsAnywhere = true }, Phrase.Of("small show hide", "words to search for"));
        if (model.GoToRings is { } go) yield return new(new("\uE765", Phrase.Of("Go to the rings"), Phrase.Of("At the edge of the screen. Escape goes back"), () => { window.AwaitNothing(); go(); }) { IsAnywhere = true }, Phrase.Of("mini window edge panel keyboard", "words to search for"));
        yield return new(new("\uE756", Phrase.Of("Terminals"), Phrase.Of("In a window of OmniGraft"), window.AskForTerminals) { IsAnywhere = true }, Phrase.Of("console command line powershell shell side by side saved commands", "words to search for"));
        if (model.Dictation.CanCancel) yield return new(new("\uE711", Phrase.Of("Cancel dictation"), Phrase.Of("Dictation"), model.Dictation.Cancel), Phrase.Of("stop microphone", "words to search for"));
        if (model.Dictation.HasWords) yield return new(new("\uE8C8", Phrase.Of("Copy dictated words"), Phrase.Of("Dictation"), model.Dictation.CopyWords), Phrase.Of("clipboard speech", "words to search for"));
        if (model.Dictation.KeepsPast) yield return new(new("\uE720", Phrase.Of("Past dictations"), Phrase.Of("Dictation"), () => DictationsDialog.Open(window, model.Dictation)), Phrase.Of("history earlier spoken words copy statistics", "words to search for"));
        yield return new(new("\uEA8F", Phrase.Of("Past notifications"), Phrase.Of("What OmniGraft told you, and what was held back"), window.ShowNotices), Phrase.Of("history earlier missed alerts messages list", "words to search for"));
        if (model.OffersUpdate && model.CanUpdate) yield return new(new("\uE896", model.UpdateAction, Phrase.Of("The new version of OmniGraft"), () => _ = model.UpdateAsync()), Phrase.Of("update version", "words to search for"));
        else if (model.CanCheck) yield return new(new("\uE896", Phrase.Of("Check for updates"), app, () => _ = model.CheckForUpdateAsync(asked: true)), Phrase.Of("new version", "words to search for"));
        yield return new(new("\uED1A", Phrase.Of(model.HideNames ? "Show names again" : "Hide names and emails"), app, SwitchNames) { Keys = model.Keys.Text(KeyAction.Names), IsAnywhere = true }, Phrase.Of("privacy private screenshot anonymous sharing", "words to search for"));
        yield return new(new("\uE789", Phrase.Of("What’s new"), app, () => window.ShowNews(window, new())), Phrase.Of("changes version release notes", "words to search for"));
        yield return new(new("\uE897", Phrase.Of("How to use OmniGraft"), app, () => window.ShowHelp(null)) { Keys = model.Keys.Text(KeyAction.Help) }, Phrase.Of("help guide manual instructions learn questions", "words to search for"));
        yield return new(new("\uE765", Phrase.Of("Keyboard shortcuts"), app, () => new KeysDialog(model) { Owner = window }.ShowDialog()), Phrase.Of("keys hotkeys help change", "words to search for"));
        if (window.Reachable.Any(p => p is { Place: Place.Conversations, IsReady: true }))
        {
            yield return new(new("\uE8BD", Phrase.Of("New chat with an agent"), Phrase.Of("Conversations"), () => window.StartChat()), Phrase.Of("ask prompt talk message start claude codex", "words to search for"));
            yield return new(new("\uE716", Phrase.Of("Your agents and board"), Phrase.Of("Agents"), () => window.ShowCrew()), Phrase.Of("tasks cards kanban assistant roles memory own", "words to search for"));
            yield return new(new("\uE707", Phrase.Of("Map of past work"), Phrase.Of("What each project was about"), () => (window.GoTo(Place.Conversations) as ChatsPage)?.ShowMap()), Phrase.Of("topics projects memory overview history", "words to search for"));
            yield return new(new("\uE72E", Phrase.Of("Look for keys and passwords in conversations"), Phrase.Of("On this PC alone"), () => (window.GoTo(Place.Conversations) as ChatsPage)?.LookForSecrets()), Phrase.Of("secrets tokens leaked find scan credentials safety", "words to search for"));
        }
        if (window.Quit is { } quit) yield return new(new("\uE7E8", Phrase.Of("Quit OmniGraft…"), app, () => { if (model.AsksToEndPages || window.Confirm(QuitQuestion)) quit(); }) { IsLast = true }, Phrase.Of("exit close end stop", "words to search for"));
    }

    internal static string QuitQuestion => $"{Phrase.Of("Quit OmniGraft?")}\n\n{Phrase.Of("Accounts that are open stay open. You get no notifications until you open OmniGraft again.")}";

    private IEnumerable<(FoundLine Line, int Rank)> Settings(IReadOnlyList<string> typed)
    {
        // Each of these lines begins with “Settings”, so typing that as well must not lose them. Alone, it is the page.
        var name = Phrase.Of("Settings");
        var place = TypedWords.Of(name);
        var words = typed.Where(w => w.Length < 3 || !place.Any(p => p.StartsWith(w, StringComparison.Ordinal))).ToList();
        var page = window.SettingsHere;
        return page.Find(string.Join(' ', words.Count > 0 ? words : typed)).Select(f => (page.Line(f, $"{name} › ") with { Go = () => { window.Go(Place.Settings); page.Go(f.Setting); } }, f.Rank));
    }
}
