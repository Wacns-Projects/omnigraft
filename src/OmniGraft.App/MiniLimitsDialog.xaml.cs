using System.Windows;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

internal sealed class MiniChoice(MiniLimit limit, Provider provider, string account, string name, bool shown, bool first, bool later, Action changed)
{
    private bool shown = shown;
    public MiniLimit Limit => limit;
    public Provider Provider => provider;
    /// There is another account above.
    public bool IsLater => later;
    public string Heading => first ? account : "";
    public string Name => name;
    public string Spoken => Phrase.Of($"Show the {name} limit of {account}");
    public bool Shown { get => shown; set { shown = value; changed(); } }
}

/// <summary>Chooses the limits of the small window. Every change is saved as it is made.</summary>
internal partial class MiniLimitsDialog : Window
{
    public MiniLimitsDialog(MainModel model)
    {
        InitializeComponent();
        Languages.Dress(this);
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(400 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        var all = MiniLimits.Choices(model);
        // Those of accounts that have no lines here now stay as they are.
        var there = MiniLimits.There(model);
        var others = model.MiniLimits.Where(l => !there.Contains(l.Account)).ToList();
        List<MiniChoice> lines = [];
        void Save() => model.MiniLimits = [.. others, .. lines.Where(l => l.Shown).Select(l => l.Limit)];
        lines.AddRange(all.Select((c, i) => new MiniChoice(c.Limit, c.App, c.Account, c.Name, c.Shown, i == 0 || all[i - 1].Limit.Account != c.Limit.Account, i > 0, Save)));
        List.ItemsSource = lines;
        Nothing.Text = MiniLimits.WhyNone(model);
        Card.Visibility = lines.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        Nothing.Visibility = lines.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
