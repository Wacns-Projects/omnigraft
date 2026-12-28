using System.Runtime.InteropServices;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Help and about, and whether Windows lets OmniGraft start with it.</summary>
internal sealed partial class MainModel
{
    /// Written when it is read, as names can be hidden meanwhile.
    private Func<string> startAnswer = () => "";

    /// The panel by the clock is on screen. It is in front then, so an answer that stands there too is heard only from it.
    public bool PanelIsOpen { get; set; }

    /// The switch says on, and Windows still doesn't start it.
    public bool StartIsBlocked { get { try { return StartsWithWindows && backend.StartIsBlocked; } catch (Exception) { return false; } } }
    /// Why the page of Windows didn't open.
    public string StartAnswer => startAnswer();
    private void SayStart(Func<string> its) { startAnswer = its; Changed(nameof(StartAnswer)); }

    /// Windows tells nobody when it is changed there.
    public void LookAtStart() => Changed(nameof(StartIsBlocked));

    public async Task ShowStartupAppsAsync()
    {
        SayStart(() => "");
        try { await Task.Run(backend.ShowStartupApps); }
        catch (Exception e) when (e is not OutOfMemoryException) { SayStart(() => Problem.Describe(e, Phrase.Of("The settings of Windows couldn’t be opened."))); }
    }

    /// Only versions, numbers and choices from fixed lists. The names and paths that are looked at on the way stay behind.
    public async Task<ProblemReport> ReportAsync()
    {
        var accounts = Enum.GetValues<Provider>().ToDictionary(p => p, p => 
            // A list that couldn't be read isn't an empty one.
            !ShowsList ? ((int?)null, 0) : (AllRows.Count(r => r.Account.Provider == p), AllRows.Count(r => r.Account.Provider == p && r.UsageFailed)));
        var (starts, blocked) = (StartsWithWindows, StartIsBlocked);
        return await Task.Run(() => ProblemReport.Of(backend.CheckUp(), VersionNumber, backend.FromSetup, Environment.OSVersion.Version, RuntimeInformation.OSArchitecture, p => accounts[p], starts, blocked));
    }

    /// Hands back why it didn't open, or "".
    public async Task<string> OpenPageAsync(string page)
    {
        try { await Task.Run(() => backend.OpenPage(page)); return ""; }
        catch (Exception e) when (e is not OutOfMemoryException) { return Problem.Describe(e, Phrase.Of("The page couldn’t be opened.")); }
    }
}
