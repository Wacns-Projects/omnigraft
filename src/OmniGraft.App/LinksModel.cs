using System.Diagnostics;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Whether OmniGraft takes the links of an app, which is only kept in Windows itself.</summary>
internal partial interface IBackend
{
    /// Only the installed OmniGraft can, as with its own links.
    bool CanTakeLinks { get; }
    bool TakesLinks(LinkApp app);
    void TakeLinks(LinkApp app, bool on);
    /// The person chose OmniGraft for them in the settings of Windows. Null when it isn't known.
    bool? HasLinks(LinkApp app);
    /// Nobody else sorts these links yet.
    bool MayOfferLinks(LinkApp app);
    /// Windows then asks the person, in a window of its own.
    void AskForLinks(LinkApp app);
    void ShowDefaultApps();
}

internal sealed partial class LiveBackend
{
    public bool CanTakeLinks => updates.IsInstalled && Environment.GetEnvironmentVariable("OMNIGRAFT_HOME") is null or "";
    public bool TakesLinks(LinkApp app) => AppLinkType.Of(app).IsOffered(Environment.ProcessPath!);

    public void TakeLinks(LinkApp app, bool on)
    {
        if (on && !CanTakeLinks) throw new GraftException(Phrase.Of("Only an installed OmniGraft can take these links."));
        if (on) AppLinkType.Of(app).Offer(Environment.ProcessPath!); else AppLinkType.Of(app).Remove(Environment.ProcessPath!);
    }

    public bool? HasLinks(LinkApp app) => AppLinkType.Of(app).IsChosen();
    public bool MayOfferLinks(LinkApp app) => !AppLinkType.Of(app).IsClaudeGraft();
    public void AskForLinks(LinkApp app)
    {
        // Without it, only its button in the taskbar blinks.
        Program.AllowSetForegroundWindow(-1);
        AppLinkType.Of(app).BeNew();
        Process.Start(new ProcessStartInfo(AppLinkType.Of(app).Question) { UseShellExecute = true })?.Dispose();
    }
    /// Leads to OmniGraft in the list. An older Windows opens the whole list.
    public void ShowDefaultApps() => Process.Start(new ProcessStartInfo("ms-settings:defaultapps?registeredAppUser=OmniGraft") { UseShellExecute = true })?.Dispose();
}

internal sealed partial class MainModel
{
    public LinksModel ClaudeLinks { get; }
    public LinksModel ChatGptLinks { get; }
    public LinksModel AntigravityLinks { get; }
    public LinksModel ClaudeCodeLinks { get; }
    /// In the order in which they are offered.
    public IReadOnlyList<LinksModel> AllLinks => [ClaudeLinks, ChatGptLinks, AntigravityLinks, ClaudeCodeLinks];

    /// For whenever the window comes to the front: nobody hears of it unless something is new.
    public void LookAgainAtLinks() { if (AllLinks.Any(l => l.IsNew)) LookAtLinks(); }
    /// Together, as the card of one waits for those before it.
    public void LookAtLinks() { foreach (var links in AllLinks) links.Look(); }
}

/// <summary>The links of one app: whether OmniGraft gets them, which step is left, and the card on the Accounts page that offers it.</summary>
internal sealed class LinksModel(MainModel model, IBackend backend, LinkApp app) : Observable
{
    private readonly string name = AppLinks.NameOf(app), listed = AppLinks.SchemeOf(app).ToUpperInvariant();
    private Func<string> answer = () => "";
    private bool wereOurs;
    /// Set up from the card, and now it works. The card says so until it is closed.
    private bool isAsked, isDone;

    /// Not once the switch was turned off, or another program was chosen in Windows.
    public bool IsDone => isDone && IsTaken && AreOurs != false;

    public bool CanTake { get { try { return backend.CanTakeLinks; } catch (Exception) { return false; } } }

    public bool IsTaken
    {
        get { try { return backend.TakesLinks(app); } catch (Exception) { return false; } }
        set
        {
            answer = () => "";
            // Windows keeps the choice, though the program is gone from its list.
            if (!value) wereOurs = AreOurs == true;
            try { backend.TakeLinks(app, value); }
            catch (Exception e) when (e is not OutOfMemoryException) { Say(() => Problem.Describe(e, Phrase.Of("Windows didn’t take the change."))); model.LookAtLinks(); return; }
            if (!value) IsAnswered = true;
            model.LookAtLinks();
            if (value && AreOurs == false) _ = AskAsync();
        }
    }

    private bool? AreOurs { get { try { return backend.HasLinks(app); } catch (Exception) { return null; } } }

    /// What Windows does with the links now. Nobody tells when it is changed there, so it is asked for again when the window comes back.
    public string State => !CanTake ? Phrase.Of("Only an installed OmniGraft can do this.")
        : !IsTaken ? wereOurs ? Phrase.Of($"Off. Windows may ask once what opens the links of {name}. Choose {name} then.") : ""
        : AreOurs switch
        {
            true => Phrase.Of($"On. Windows gives the links of {name} to OmniGraft."),
            false => Phrase.Of($"One step is left, which only you can do: click Choose OmniGraft…, and in the window that Windows opens click OmniGraft and then Always. Until then the links go to {name} as before."),
            null => Phrase.Of($"Look in Default apps of Windows whether OmniGraft is chosen for {listed}. Only then do the links come here."),
        };
    public string Answer => answer();
    public bool AsksWindows => IsTaken && AreOurs == false;
    /// Also after turning it off, to choose the app again.
    public bool ShowsDefaultApps => IsTaken || wereOurs && CanTake;

    private void Say(Func<string> its) { answer = its; Changed(nameof(Answer)); }

    private (bool, bool, bool?, string)? seen;
    private (bool, bool, bool?, string) Now() => (CanTake, IsTaken, AreOurs, Card);
    public bool IsNew => Now() != seen;

    public void Look()
    {
        if (isAsked && AreOurs == true) { (isAsked, isDone) = (false, true); IsAnswered = true; }
        isDone = IsDone;
        seen = Now();
        Changed("");
    }

    /// The offer on the Accounts page, for whoever has several accounts of the app. "" for none. Never two at a time.
    public string Card => !model.ShowsList || !model.AllRows.Any(r => r is { IsExtra: true, OpensApart: true } && r.Account.Provider == AppLinks.ProviderOf(app)) || model.AllLinks.TakeWhile(l => l != this).Any(l => l.Card.Length > 0) ? ""
        : IsDone ? app == LinkApp.Claude ? Phrase.Of("Done. After a sign-in to Claude in the browser, OmniGraft now asks which open account it is for.")
            : app == LinkApp.ClaudeCode ? Phrase.Of("Done. When a link opens Claude Code, OmniGraft now asks which account the terminal should use.")
            : Phrase.Of($"Done. When a link opens {name}, OmniGraft now asks which open account it is for.")
        : IsAnswered || !CanTake || AreOurs != false || !MayOffer ? ""
        : IsTaken ? State
        : app == LinkApp.Claude ? Phrase.Of("Signing in to Claude with Google, a company or an emailed link ends in your usual Claude, whichever account you started in. OmniGraft can ask which account it is for. All links of Claude then go through OmniGraft first.")
        : app == LinkApp.ClaudeCode ? Phrase.Of("When a website opens Claude Code, the new terminal always uses your usual account. OmniGraft can ask which account it should use. All links of Claude Code then go through OmniGraft first.")
        : Phrase.Of($"When a sign-in or a website opens {name}, your usual {name} comes up, whichever account you meant. OmniGraft can ask which account it is for. All links of {name} then go through OmniGraft first.");
    public bool Offers => !IsDone && !IsTaken;
    public bool CanRefuse => !IsDone;
    public string NoName => Phrase.Of($"No, leave the links of {name} as they are");
    public string CloseName => Phrase.Of($"Close this note about the links of {name}");
    private bool MayOffer { get { try { return backend.MayOfferLinks(app); } catch (Exception) { return false; } } }

    public void Accept() { isAsked = true; IsTaken = true; }

    /// Also halfway, so that nothing is left behind.
    public void Refuse()
    {
        (isAsked, isDone) = (false, false);
        if (AreOurs != true && IsTaken) IsTaken = false;
        IsAnswered = true;
        model.LookAtLinks();
    }

    private bool IsAnswered
    {
        get => app switch { LinkApp.Claude => model.Settings.LinksAnswered, LinkApp.ChatGpt => model.Settings.ChatGptLinksAnswered, LinkApp.ClaudeCode => model.Settings.ClaudeCodeLinksAnswered, _ => model.Settings.AntigravityLinksAnswered };
        set
        {
            if (IsAnswered == value) return;
            if (app == LinkApp.Claude) model.Settings.LinksAnswered = value;
            else if (app == LinkApp.ChatGpt) model.Settings.ChatGptLinksAnswered = value;
            else if (app == LinkApp.ClaudeCode) model.Settings.ClaudeCodeLinksAnswered = value;
            else model.Settings.AntigravityLinksAnswered = value;
            model.SaveSettings();
        }
    }

    public async Task AskAsync()
    {
        Say(() => "");
        try { await Task.Run(() => backend.AskForLinks(app)); }
        catch (Exception e) when (e is not OutOfMemoryException) { Say(() => Problem.Describe(e, Phrase.Of($"Windows couldn’t ask. Open Default apps and choose OmniGraft for {listed} there."))); }
    }

    public async Task ShowDefaultAppsAsync()
    {
        Say(() => "");
        try { await Task.Run(backend.ShowDefaultApps); }
        catch (Exception e) when (e is not OutOfMemoryException) { Say(() => Problem.Describe(e, Phrase.Of("The settings of Windows couldn’t be opened."))); }
    }
}
