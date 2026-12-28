using System.Windows;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>One choice in a list of levels. The text of the first one says what it comes to, which another list can change.</summary>
internal sealed class LevelText(string key, Func<string> text) : Observable
{
    public string Key => key;
    public string Text => text();
    public void Again() => Changed(nameof(Text));
    /// What a screen reader says.
    public override string ToString() => Text;
}

/// <summary>The level of one kind of limit, of one account or of every one. Saved as it is chosen.</summary>
internal sealed class LevelChoice(MainModel model, AccountLink? account, string name, bool isLong, Action changed)
{
    public IReadOnlyList<LevelText> Choices { get; } =
    [
        new(Levels.Usual, () => Levels.UsualText(Usual(model, account, isLong))),
        .. Levels.Choices.Select(k => new LevelText(k, () => Levels.Text(k))),
    ];
    public string? Below
    {
        get => Levels.Chosen(model.Settings, account, isLong);
        set
        {
            if (value is null || value == Below) return;
            model.ChooseLevel(account, isLong, value);
            changed();
        }
    }
    public string Spoken => isLong ? Phrase.Of($"{name}, weekly and longer limits") : Phrase.Of($"{name}, 5-hour limit");
    public void Again() => Choices[0].Again();

    private static string Usual(MainModel model, AccountLink? account, bool isLong) => account is not null ? Levels.Holds(model.Settings, null, isLong)
        : model.Settings.AlertBelow.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>The lists of one account, or a note instead of them.</summary>
internal sealed record LevelLine(string Name, Provider? Provider, LevelChoice Short, LevelChoice Long, string Note);

/// <summary>Chooses at which levels a limit is told to be low, for every account and for each.</summary>
internal partial class LevelsDialog : Window
{
    public LevelsDialog(MainModel model)
    {
        InitializeComponent();
        Languages.Dress(this);
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(540 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        Muted.Text = model.MutedNote;
        List<LevelLine> lines = [];
        void Again() { foreach (var line in lines) { line.Short.Again(); line.Long.Again(); } }
        // The card of every account has that as its heading already.
        lines.Add(new("", null, new(model, null, Phrase.Of("Every account"), false, Again), new(model, null, Phrase.Of("Every account"), true, Again), ""));
        lines.AddRange(model.AllRows.Where(r => r.HasReadableLimits).Select(r => new LevelLine(r.FullName, r.Account.Provider, new(model, MainModel.LinkTo(r), r.FullName, false, Again), new(model, MainModel.LinkTo(r), r.FullName, true, Again), r.LevelsAt is { } at ? Phrase.Of($"Same account as “{at.Name}”, so the levels of “{at.Name}” count.") : "")));
        Every.ItemsSource = lines[..1];
        Each.ItemsSource = lines[1..];
    }
}
