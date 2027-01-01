using OmniGraft.Core;

namespace OmniGraft.App;

/// Kimi's own web page: started, shown and stopped for one account. It lives as long as OmniGraft does.
internal sealed partial class MainModel
{
    /// Asked before something ends that the person may still use. Set by the running app.
    internal Func<string, bool> AgreesTo { get; set; } = _ => true;

    /// Those that are being started or stopped.
    private readonly HashSet<AccountRow> pagesAtWork = [];
    private IEnumerable<AccountRow> WithPage => AllRows.Where(r => r.PageIsOn);
    private bool HoldsPages => pagesAtWork.Count > 0 || WithPage.Any();

    /// One can end by itself, such as when Kimi has a fault.
    private void ShowPages()
    {
        var changed = false;
        foreach (var row in AllRows)
        {
            var isOn = row.HasOwnPage && backend.KimiPageIsOn(row.Account);
            if (row.PageIsOn == isOn) continue;
            (row.PageIsOn, changed) = (isOn, true);
            if (!isOn && !pagesAtWork.Contains(row) && !Several.IsQuitting) SayPage(row, () => Phrase.Of("Kimi ended its web page by itself."));
        }
        if (changed) LookWhyItWaits();
    }

    /// Without its account in the list, nobody could stop it any more.
    private void StopPageOf(AccountRow gone) { if (gone.PageIsOn) _ = Task.Run(() => backend.StopKimiPage(gone.Account)); }

    private void SayPage(AccountRow row, Func<string> words) { row.SayOpened(words); row.OpenedAt = now(); }

    public async Task OpenPageAsync(AccountRow row)
    {
        if (!pagesAtWork.Add(row)) return;
        if (!row.PageIsOn) SayPage(row, () => Phrase.Of("Starting Kimi’s web page…"));
        try
        {
            RefuseWhileErasing(row.Account);
            await Task.Run(() => backend.OpenKimiPage(row.Account));
            SayPage(row, () => Phrase.Of("Kimi’s web page opens in your browser."));
        }
        catch (Exception e) { SayPage(row, () => HiddenNames.Said(Problem.Describe(e, Phrase.Of("Kimi’s web page couldn’t be opened.")), Phrase.Of("Kimi’s web page couldn’t be opened."))); }
        ShowPages();
        // The account left the list while the page was starting.
        if (!AllRows.Contains(row)) { row.PageIsOn = backend.KimiPageIsOn(row.Account); StopPageOf(row); }
        pagesAtWork.Remove(row);
    }

    public async Task StopPageAsync(AccountRow row)
    {
        if (!pagesAtWork.Add(row)) return;
        SayPage(row, () => Phrase.Of("Stopping Kimi’s web page…"));
        try
        {
            await Task.Run(() => backend.StopKimiPage(row.Account));
            SayPage(row, () => Phrase.Of("Kimi’s web page was stopped."));
        }
        catch (Exception e) { SayPage(row, () => HiddenNames.Said(Problem.Describe(e, Phrase.Of("Kimi’s web page couldn’t be stopped.")), Phrase.Of("Kimi’s web page couldn’t be stopped."))); }
        ShowPages();
        pagesAtWork.Remove(row);
    }

    internal static string StopPageQuestion(AccountRow row) => $"{Phrase.Of($"Stop Kimi’s web page of “{row.Name}”?")}\n\n{WhatEnds}";
    private static string WhatEnds => Phrase.Of("What Kimi is still doing there is cut off, and its tabs in the browser stop working. The conversations stay.");

    /// Quitting then has a question of its own, and one is enough.
    public bool AsksToEndPages => WithPage.Any() || ownTerminals?.InUse > 0;

    /// Before OmniGraft ends because the person wants it to. True when nothing is lost by it or they agree.
    public bool MayEndPages(string why)
    {
        var all = WithPage.ToList();
        var terminals = ownTerminals?.InUse ?? 0;
        if (all.Count == 0 && terminals == 0) return true;
        var cut = terminals == 0 ? "" : $"{Phrase.Count(terminals, $"1 terminal in OmniGraft is in use and ends with it.", $"{Numbers.Count(terminals):count} terminals in OmniGraft are in use and end with it.")} {Phrase.Of("What runs there is cut off.")}";
        if (all.Count == 0) return AgreesTo($"{why}\n\n{cut}");
        var ends = all.Count == 1 ? Phrase.Of($"Kimi’s web page of “{all[0].Name}” is on and ends with OmniGraft.")
            : Phrase.Count(all.Count, $"Kimi’s web page of 1 account is on and ends with OmniGraft.", $"Kimi’s web pages of {Numbers.Count(all.Count):count} accounts are on and end with OmniGraft.");
        return AgreesTo($"{why}\n\n{ends} {WhatEnds}{(cut.Length > 0 ? "\n\n" + cut : "")}");
    }
}
