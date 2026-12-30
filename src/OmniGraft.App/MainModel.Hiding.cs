using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>What is left out of sight. Each has what the one before it has.</summary>
internal enum Hiding { Nothing, Emails, Names }

/// <summary>Hides names and emails while others can see the screen. HiddenNames has what stands for them.</summary>
internal sealed partial class MainModel
{
    /// The choice in Settings.
    public Hiding Hiding
    {
        get => Settings.HideNames ? Hiding.Names : Settings.HideEmails ? Hiding.Emails : Hiding.Nothing;
        // With names hidden, what to go back to stays as it was.
        set
        {
            if (value == Hiding) return;
            if (value == Hiding.Emails) Settings.Choose(nameof(Settings.HideEmails));
            Hide(value == Hiding.Names ? Settings.HideEmails : value == Hiding.Emails, value == Hiding.Names);
        }
    }

    /// For the key, the menu by the clock and the button above the list, which go back to the choice from before.
    public bool HideNames { get => Settings.HideNames; set { if (value != Settings.HideNames) Hide(Settings.HideEmails, value); } }
    public bool HidesEmails => Settings.HideEmails || Settings.HideNames;

    /// The names were hidden, or can be seen again. What was written with the others has to go.
    public event Action? NamesChanged;

    private void Hide(bool emails, bool names)
    {
        var isOther = names != Settings.HideNames;
        if (isOther) PutAside(names);
        Messages.Rewrite(() =>
        {
            // Only what is another one now, as what stays may only be so for now and is no choice.
            if (emails != Settings.HideEmails) Settings.HideEmails = emails;
            if (isOther) Settings.HideNames = names;
            Message = words?.Invoke() ?? HiddenNames.Said(message, "");
            updateMessage = updateWords?.Invoke() ?? HiddenNames.Said(updateMessage, "");
            Changed("");
            if (updateMessage.Length > 0) Changed(nameof(UpdateStatus));
            ShowUsage();
            if (!isOther) return;
            foreach (var row in AllRows) row.NamesChanged();
            NoticesProblem = HiddenNames.Said(NoticesProblem, NotAdded);
            foreach (var its in Followers) its.NamesChanged();
            ClaudeInstaller.NamesChanged();
            foreach (var group in Groups) group.OldChanged();
            Storage.NamesChanged();
            Dictation.NamesChanged();
            Backup.Again();
            Health.NamesChanged();
            foreach (var ask in Asks.All) ask.NamesChanged();
            NamesChanged?.Invoke();
        });
        // Its answer is a new message.
        SaveSettings();
    }
}
