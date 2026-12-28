using System.Windows;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

internal sealed class TrayChoice(string key, string name, bool shown, Action changed) : Observable
{
    private bool shown = shown, isFull;
    public string Key => key;
    public string Name => name;
    public bool Shown { get => shown; set { shown = value; changed(); } }
    /// As many as there may be are ticked.
    public bool IsFull { get => isFull; set { isFull = value; Changed(nameof(CanChoose)); } }
    public bool CanChoose => shown || !isFull;
    /// What a screen reader calls the item in the list.
    public override string ToString() => name;
}

/// <summary>Chooses the accounts that have an icon each. Every change is saved as it is made.</summary>
internal partial class TrayAccountsDialog : Window
{
    public TrayAccountsDialog(MainModel model)
    {
        InitializeComponent();
        Languages.Dress(this);
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(400 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        Intro.Text = Phrase.Of($"Tick at most {MainModel.MostTrayIcons} accounts. While none is ticked, the first ones in the list have an icon.");
        List<TrayChoice> lines = [];
        // Those that aren't listed now stay chosen, as long as their places aren't taken.
        var there = model.TrayCandidates.Select(r => MainModel.Key(r.Account)).ToHashSet();
        var others = model.TrayAccounts.Where(a => !there.Contains(a)).ToList();
        void Say()
        {
            var full = lines.Count(l => l.Shown) >= MainModel.MostTrayIcons;
            foreach (var line in lines) line.IsFull = full;
            State.Text = lines.Count == 0 ? Phrase.Of("There is no account to choose.") : full ? Phrase.Of($"{MainModel.MostTrayIcons} are ticked. Untick one to choose another.") : "";
        }
        lines.AddRange(model.TrayCandidates.Select(r => new TrayChoice(MainModel.Key(r.Account), r.FullName, model.TrayAccounts.Contains(MainModel.Key(r.Account)), () =>
        {
            model.TrayAccounts = [.. lines.Where(l => l.Shown).Select(l => l.Key).Concat(others).Take(MainModel.MostTrayIcons)];
            Say();
        })));
        List.ItemsSource = lines;
        Say();
    }
}
