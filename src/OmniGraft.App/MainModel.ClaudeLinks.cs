using System.Diagnostics;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Whether OmniGraft takes claude links, which is only kept in Windows itself.</summary>
internal partial interface IBackend
{
    /// Only the installed OmniGraft can, as with its own links.
    bool CanTakeClaudeLinks { get; }
    bool TakesClaudeLinks { get; set; }
    /// The person chose OmniGraft for them in the settings of Windows. Null when it isn't known.
    bool? HasClaudeLinks { get; }
    void ShowDefaultApps();
}

internal sealed partial class LiveBackend
{
    public bool CanTakeClaudeLinks => updates.IsInstalled && Environment.GetEnvironmentVariable("OMNIGRAFT_HOME") is null or "";

    public bool TakesClaudeLinks
    {
        get => ClaudeLinkType.IsOffered(Environment.ProcessPath!);
        set
        {
            if (value && !CanTakeClaudeLinks) throw new GraftException(Phrase.Of("Only an installed OmniGraft can take these links."));
            if (value) ClaudeLinkType.Offer(Environment.ProcessPath!); else ClaudeLinkType.Remove(Environment.ProcessPath!);
        }
    }

    public bool? HasClaudeLinks => ClaudeLinkType.IsChosen();
    /// Leads to OmniGraft in the list. An older Windows opens the whole list.
    public void ShowDefaultApps() => Process.Start(new ProcessStartInfo("ms-settings:defaultapps?registeredAppUser=OmniGraft") { UseShellExecute = true })?.Dispose();
}

internal sealed partial class MainModel
{
    private Func<string> linkAnswer = () => "";
    private bool wereOurs;

    public bool CanTakeClaudeLinks { get { try { return backend.CanTakeClaudeLinks; } catch (Exception) { return false; } } }

    public bool TakesClaudeLinks
    {
        get { try { return backend.TakesClaudeLinks; } catch (Exception) { return false; } }
        set
        {
            linkAnswer = () => "";
            // Windows keeps the choice, though the program is gone from its list.
            if (!value) wereOurs = AreLinksOurs == true;
            try { backend.TakesClaudeLinks = value; }
            catch (Exception e) when (e is not OutOfMemoryException) { SayLinks(() => Problem.Describe(e, Phrase.Of("Windows didn’t take the change."))); }
            LookAtClaudeLinks();
        }
    }

    private bool? AreLinksOurs { get { try { return backend.HasClaudeLinks; } catch (Exception) { return null; } } }

    /// What Windows does with the links now. Nobody tells when it is changed there, so it is asked for again when the window comes back.
    public string ClaudeLinkState => !CanTakeClaudeLinks ? Phrase.Of("Only an installed OmniGraft can do this.")
        : !TakesClaudeLinks ? wereOurs ? Phrase.Of("Off. Windows may ask once what opens Claude’s links. Choose Claude then.") : ""
        : AreLinksOurs switch
        {
            true => Phrase.Of("On. Windows gives Claude’s links to OmniGraft."),
            false => Phrase.Of("One step is left, which only you can do: choose OmniGraft for CLAUDE in Default apps of Windows. Until then the links go to Claude as before."),
            null => Phrase.Of("Look in Default apps of Windows whether OmniGraft is chosen for CLAUDE. Only then do the links come here."),
        };
    public string ClaudeLinkAnswer => linkAnswer();
    /// Also after turning it off, to choose Claude again.
    public bool ShowsDefaultApps => TakesClaudeLinks || wereOurs && CanTakeClaudeLinks;

    private void SayLinks(Func<string> its) { linkAnswer = its; Changed(nameof(ClaudeLinkAnswer)); }

    public void LookAtClaudeLinks()
    {
        foreach (var name in new[] { nameof(CanTakeClaudeLinks), nameof(TakesClaudeLinks), nameof(ClaudeLinkState), nameof(ClaudeLinkAnswer), nameof(ShowsDefaultApps) }) Changed(name);
    }

    public async Task ShowDefaultAppsAsync()
    {
        SayLinks(() => "");
        try { await Task.Run(backend.ShowDefaultApps); }
        catch (Exception e) when (e is not OutOfMemoryException) { SayLinks(() => Problem.Describe(e, Phrase.Of("The settings of Windows couldn’t be opened."))); }
    }
}
