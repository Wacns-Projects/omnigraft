using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>What only works while OmniGraft runs, each with a switch of its own in Settings. Saved by name.</summary>
internal enum StartFeature { Limits, Agents, Backup, Copies, Dictation }

/// <summary>Beside the switch of such a feature: that it needs OmniGraft to run, and that Windows can start it. Until the person answers, and then never again there.</summary>
internal sealed class StartOffer : Observable
{
    private readonly MainModel model;
    private readonly StartFeature feature;

    public StartOffer(MainModel model, StartFeature feature)
    {
        (this.model, this.feature) = (model, feature);
        model.PropertyChanged += (_, e) => { if (e.PropertyName is "" or nameof(MainModel.StartsWithWindows) or nameof(MainModel.BacksUpDaily)) Changed(""); };
        // It has its switch in a model of its own.
        if (feature == StartFeature.Dictation) model.Dictation.PropertyChanged += (_, e) => { if (e.PropertyName is "" or nameof(Dictation.On)) Changed(""); };
    }

    public bool IsOffered => Answer.Length == 0 && model.OffersStart(feature);
    /// What came of it. It takes the place of the buttons.
    public string Answer { get; private set; } = "";
    public bool IsShown => IsOffered || Answer.Length > 0;

    public string Why => feature switch
    {
        StartFeature.Backup => Phrase.Of("Backups are made only while OmniGraft runs."), StartFeature.Copies => Phrase.Of("Copies are made only while OmniGraft runs."),
        StartFeature.Dictation => Phrase.Of("The key works only while OmniGraft runs."), _ => Phrase.Of("OmniGraft tells you only while it runs."),
    };

    public void Accept()
    {
        model.StartsWithWindows = true;
        Say(!model.StartsWithWindows ? Phrase.Of("It couldn’t be turned on.") : model.StartIsBlocked ? Phrase.Of("It is on, but Windows blocks it. See Start with Windows, under Windows and updates.") : Phrase.Of("OmniGraft now starts with Windows. You can change that under Windows and updates."));
    }

    public void Refuse()
    {
        model.AnswerStart(feature);
        Say(Phrase.Of("You won’t be asked here again. Start with Windows is under Windows and updates."));
    }

    /// It was read by the time the person comes back.
    public void Forget() { if (Answer.Length > 0) Say(""); }

    private void Say(string answer) { Answer = answer; Changed(""); }
}

internal sealed partial class MainModel
{
    private readonly Dictionary<StartFeature, StartOffer> startOffers = [];
    private StartOffer OfferOf(StartFeature feature) => startOffers.TryGetValue(feature, out var its) ? its : startOffers[feature] = new(this, feature);
    public StartOffer StartForLimits => OfferOf(StartFeature.Limits);
    public StartOffer StartForAgents => OfferOf(StartFeature.Agents);
    public StartOffer StartForBackup => OfferOf(StartFeature.Backup);
    public StartOffer StartForCopies => OfferOf(StartFeature.Copies);
    public StartOffer StartForDictation => OfferOf(StartFeature.Dictation);
    public void ForgetStartAnswers() { foreach (var its in startOffers.Values) its.Forget(); }

    private bool Uses(StartFeature feature) => feature switch
    {
        StartFeature.Limits => AlertsAtAll, StartFeature.Agents => ShowConversations && (AlertWhenAgentWaits || AlertWhenAgentIsDone), StartFeature.Backup => BacksUpDaily,
        StartFeature.Copies => ShowConversations && OldChats.IsOn, _ => Dictation.On,
    };

    internal bool OffersStart(StartFeature feature) => !Settings.StartAnswered.Contains(feature.ToString()) && Uses(feature) && !StartsWithWindows;

    internal void AnswerStart(params IEnumerable<StartFeature> features)
    {
        Settings.StartAnswered = [.. Settings.StartAnswered.Union(features.Select(f => f.ToString()))];
        SaveSettings();
    }

    /// Whoever turns it off by hand knows what that means for what is on now.
    private void TurnedStartOff() => AnswerStart(Enum.GetValues<StartFeature>().Where(Uses));
}
