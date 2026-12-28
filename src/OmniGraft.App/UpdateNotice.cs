using System.ComponentModel;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>The notification about an update of OmniGraft, with buttons to install it or to be reminded tomorrow, and with the progress of a download that it began.</summary>
/// <param name="show">Opens the window, for a click beside the buttons.</param>
/// <param name="pop">Shows one of Windows: what is in it, what is done with the answer, and the values that change. Null when Windows can't.</param>
/// <param name="onUi">Answers come on a thread of Windows.</param>
internal sealed class UpdateNotice(MainModel model, Action show, Func<string, Action<string>, IReadOnlyDictionary<string, string>?, IPopped?> pop, Action<Action> onUi) : IDisposable
{
    private const string Install = "install", Later = "later", Cancel = "cancel";
    /// Whether the person can see the update in the window in front.
    public Func<bool> SeesIt { get; init; } = () => false;
    private IPopped? popped;
    private string offers = "";
    /// Of the install that a press began.
    private CancellationTokenSource? cancels;

    /// False when it has to be told in another way: it is no offer, details are hidden, or Windows can't show it.
    public bool Offer(string title, string text, string sound)
    {
        if (model.OfferedIn(title) is not { } version) return false;
        Take();
        if (SeesIt()) return true;
        if (model.HideDetails) return false;
        var install = Toast.Escape(model.UpdateIsReady ? Phrase.Of("Restart and install") : Phrase.Of("Download and install"));
        var later = Toast.Escape(Phrase.Of("Later", "remind me"));
        var its = pop($"""<toast>{Said(title, text)}<actions><action content="{install}" arguments="{Install}"/><action content="{later}" arguments="{Later}"/></actions>{Sound(sound)}</toast>""", answer => onUi(() => _ = AnswerAsync(version, answer)), null);
        if (its is null) return false;
        (popped, offers) = (its, version);
        model.PropertyChanged += Look;
        if (sound.Length > 0) model.Sound.Play(sound);
        return true;
    }

    private async Task AnswerAsync(string version, string answer)
    {
        switch (answer)
        {
            case Later: Take(); model.RemindLater(); break;
            case Install:
                Take();
                if (!model.UpdateIsReady && !model.IsOffline) ShowProgress(version);
                // Another one is on offer by now, or none. The window says which.
                using (cancels = new())
                    try { if (!await model.InstallOfferedAsync(version, new(cancels.Token, Take, show))) show(); }
                    catch (OperationCanceledException) { }
                    finally { Take(); cancels = null; }
                break;
            // Its notification is gone with the press.
            case Cancel: Take(); model.CancelDownload(); cancels?.Cancel(); break;
            default: show(); break;
        }
    }

    private void ShowProgress(string version)
    {
        var (heading, note) = (Toast.Escape(Phrase.Of($"Downloading OmniGraft {version}")), Toast.Escape(Phrase.Of("OmniGraft restarts when it is there. Your accounts stay open.")));
        var (status, cancel) = (Toast.Escape(Phrase.Of("Downloading")), Toast.Escape(Phrase.Of("Cancel download")));
        popped = pop($$"""<toast duration="long"><visual><binding template="ToastGeneric"><text>{{heading}}</text><text>{{note}}</text><progress value="{value}" valueStringOverride="{percent}" status="{{status}}"/></binding></visual><actions><action content="{{cancel}}" arguments="{{Cancel}}"/></actions><audio silent="true"/></toast>""", answer => onUi(() => _ = AnswerAsync(version, answer)), Values());
        if (popped is not null) model.PropertyChanged += Look;
    }

    private Dictionary<string, string> Values() => new() { ["value"] = (model.Downloaded / 100.0).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture), ["percent"] = $"{model.Downloaded}%" };

    private void Look(object? sender, PropertyChangedEventArgs e)
    {
        // Installed, skipped or withdrawn meanwhile, so its buttons would be wrong.
        if (offers.Length > 0) { if (!model.UpdateWaits || model.IsUpdating || !model.UpdateHint.Contains(offers)) Take(); }
        else if (e.PropertyName == nameof(MainModel.UpdateOffer) && model.IsDownloading) popped?.Update(Values());
    }

    private void Take()
    {
        model.PropertyChanged -= Look;
        popped?.Dispose();
        (popped, offers) = (null, "");
    }

    public void Dispose() => Take();

    private static string Said(string title, string text) => $"<visual><binding template=\"ToastGeneric\"><text>{Toast.Escape(title)}</text><text>{Toast.Escape(text)}</text></binding></visual>";
    /// Windows' own sound, or none while OmniGraft plays the chosen one or it should be quiet.
    private static string Sound(string sound) => sound.Length == 0 ? "" : "<audio silent=\"true\"/>";
}

/// <summary>A notification on screen.</summary>
internal interface IPopped : IDisposable
{
    bool Update(IReadOnlyDictionary<string, string> values);
}
