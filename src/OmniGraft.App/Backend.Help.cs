using System.Diagnostics;
using Microsoft.Win32;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>What Help and about, the start with Windows and the cleaning of OmniGraft's own files need.</summary>
internal partial interface IBackend
{
    /// Whether Windows' own page Startup apps has turned OmniGraft off. It is only read.
    bool StartIsBlocked { get; }
    void ShowStartupApps();
    /// What `omnigraft doctor` finds. Its paths stay on this PC.
    Checkup CheckUp();
    /// Whether the setup installed this copy.
    bool FromSetup { get; }
    /// Only for addresses that are written in the code, or made by ProblemReport.
    void OpenPage(string page);
    CleanResult DeleteOwn(IReadOnlyCollection<OwnKind> kinds);
}

internal sealed partial class LiveBackend
{
    public bool StartIsBlocked
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(StartupApproval.Key, writable: false);
                return StartupApproval.IsBlocked(key?.GetValue("OmniGraft"));
            }
            catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException) { return false; }
        }
    }

    public void ShowStartupApps() => Process.Start(new ProcessStartInfo("ms-settings:startupapps") { UseShellExecute = true })?.Dispose();
    public Checkup CheckUp() => Checkup.Of(store);
    public bool FromSetup => updates.IsInstalled;
    public void OpenPage(string page) => News.OpenPage(page);
    public CleanResult DeleteOwn(IReadOnlyCollection<OwnKind> kinds) 
    {
        try { return new Space(store).CleanOwn(kinds); }
        finally { if (kinds.Contains(OwnKind.Logs)) problems.Forget(); }
    }
}
