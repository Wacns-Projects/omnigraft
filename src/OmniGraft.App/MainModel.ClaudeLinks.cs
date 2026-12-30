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
    /// Nobody else sorts these links yet.
    bool MayOfferClaudeLinks { get; }
    /// Windows then asks the person, in a window of its own.
    void AskForClaudeLinks();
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
    public bool MayOfferClaudeLinks => !ClaudeLinkType.IsClaudeGraft();
    public void AskForClaudeLinks()
    {
        // Without it, only its button in the taskbar blinks.
        Program.AllowSetForegroundWindow(-1);
        ClaudeLinkType.BeNew();
        Process.Start(new ProcessStartInfo(ClaudeLinkType.Question) { UseShellExecute = true })?.Dispose();
    }
    /// Leads to OmniGraft in the list. An older Windows opens the whole list.
    public void ShowDefaultApps() => Process.Start(new ProcessStartInfo("ms-settings:defaultapps?registeredAppUser=OmniGraft") { UseShellExecute = true })?.Dispose();
}

internal sealed partial class MainModel
{
    private Func<string> linkAnswer = () => "";
    private bool wereOurs;
    /// Set up from the card, and now it works. The card says so until it is closed.
    private bool linksAsked, linksDone;

    /// Not once the switch was turned off, or another program was chosen in Windows.
    private bool AreLinksDone => linksDone && TakesClaudeLinks && AreLinksOurs != false;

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
            catch (Exception e) when (e is not OutOfMemoryException) { SayLinks(() => Problem.Describe(e, Phrase.Of("Windows didn’t take the change."))); LookAtClaudeLinks(); return; }
            if (!value) AnswerLinks();
            LookAtClaudeLinks();
            if (value && AreLinksOurs == false) _ = AskForClaudeLinksAsync();
        }
    }

    private bool? AreLinksOurs { get { try { return backend.HasClaudeLinks; } catch (Exception) { return null; } } }

    /// What Windows does with the links now. Nobody tells when it is changed there, so it is asked for again when the window comes back.
    public string ClaudeLinkState => !CanTakeClaudeLinks ? Phrase.Of("Only an installed OmniGraft can do this.")
        : !TakesClaudeLinks ? wereOurs ? Phrase.Of("Off. Windows may ask once what opens Claude’s links. Choose Claude then.") : ""
        : AreLinksOurs switch
        {
            true => Phrase.Of("On. Windows gives Claude’s links to OmniGraft."),
            false => Phrase.Of("One step is left, which only you can do: click Choose OmniGraft…, and in the window that Windows opens click OmniGraft and then Always. Until then the links go to Claude as before."),
            null => Phrase.Of("Look in Default apps of Windows whether OmniGraft is chosen for CLAUDE. Only then do the links come here."),
        };
    public string ClaudeLinkAnswer => linkAnswer();
    public bool AsksWindows => TakesClaudeLinks && AreLinksOurs == false;
    /// Also after turning it off, to choose Claude again.
    public bool ShowsDefaultApps => TakesClaudeLinks || wereOurs && CanTakeClaudeLinks;

    private void SayLinks(Func<string> its) { linkAnswer = its; Changed(nameof(ClaudeLinkAnswer)); }

    /// For whenever the window comes to the front: nobody hears of it unless something is new.
    public void LookAgainAtClaudeLinks() { if (LinksNow() != linksSeen) LookAtClaudeLinks(); }
    private (bool, bool, bool?, string)? linksSeen;
    private (bool, bool, bool?, string) LinksNow() => (CanTakeClaudeLinks, TakesClaudeLinks, AreLinksOurs, LinkCard);

    public void LookAtClaudeLinks()
    {
        if (linksAsked && AreLinksOurs == true) { (linksAsked, linksDone) = (false, true); AnswerLinks(); }
        linksDone = AreLinksDone;
        linksSeen = LinksNow();
        foreach (var name in new[] { nameof(CanTakeClaudeLinks), nameof(TakesClaudeLinks), nameof(ClaudeLinkState), nameof(ClaudeLinkAnswer), nameof(ShowsDefaultApps), nameof(AsksWindows), nameof(LinkCard), nameof(OffersLinks), nameof(LinksAreDone), nameof(CanRefuseLinks) }) Changed(name);
    }

    /// The offer on the Accounts page, for whoever has several Claudes. "" for none.
    public string LinkCard => !ShowsList || !AllRows.Any(r => r is { Account.Provider: Provider.Claude, IsExtra: true, OpensApart: true }) ? ""
        : AreLinksDone ? Phrase.Of("Done. After a sign-in to Claude in the browser, OmniGraft now asks which open account it is for.")
        : Settings.LinksAnswered || !CanTakeClaudeLinks || AreLinksOurs != false || !MayOfferLinks ? ""
        : TakesClaudeLinks ? ClaudeLinkState
        : Phrase.Of("Signing in to Claude with Google, a company or an emailed link ends in your usual Claude, whichever account you started in. OmniGraft can ask which account it is for. All links of Claude then go through OmniGraft first.");
    public bool OffersLinks => !AreLinksDone && !TakesClaudeLinks;
    public bool LinksAreDone => AreLinksDone;
    public bool CanRefuseLinks => !AreLinksDone;
    private bool MayOfferLinks { get { try { return backend.MayOfferClaudeLinks; } catch (Exception) { return false; } } }

    public void AcceptLinks() { linksAsked = true; TakesClaudeLinks = true; }

    /// Also halfway, so that nothing is left behind.
    public void RefuseLinks()
    {
        (linksAsked, linksDone) = (false, false);
        if (AreLinksOurs != true && TakesClaudeLinks) TakesClaudeLinks = false;
        AnswerLinks();
        LookAtClaudeLinks();
    }

    private void AnswerLinks() { if (Settings.LinksAnswered) return; Settings.LinksAnswered = true; SaveSettings(); }

    public async Task AskForClaudeLinksAsync()
    {
        SayLinks(() => "");
        try { await Task.Run(backend.AskForClaudeLinks); }
        catch (Exception e) when (e is not OutOfMemoryException) { SayLinks(() => Problem.Describe(e, Phrase.Of("Windows couldn’t ask. Open Default apps and choose OmniGraft for CLAUDE there."))); }
    }

    public async Task ShowDefaultAppsAsync()
    {
        SayLinks(() => "");
        try { await Task.Run(backend.ShowDefaultApps); }
        catch (Exception e) when (e is not OutOfMemoryException) { SayLinks(() => Problem.Describe(e, Phrase.Of("The settings of Windows couldn’t be opened."))); }
    }
}
