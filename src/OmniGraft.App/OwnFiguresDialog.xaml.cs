using System.Windows;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A limit that the person guesses for an account, and a command that prints figures for it.</summary>
internal partial class OwnFiguresDialog : Window
{
    private readonly MainModel model;
    private readonly AccountRow row;
    private object begun = ("", 0, "");
    private bool isBusy;

    /// Replaced by tests, which can't answer a dialog.
    internal Func<string, bool> Confirm { get; set; }

    public OwnFiguresDialog(Window? owner, MainModel model, AccountRow row)
    {
        (this.model, this.row) = (model, row);
        Confirm = text => QuestionBox.Asks(this, text, Phrase.Of("Own figures"));
        InitializeComponent();
        Languages.Dress(this);
        Owner = owner;
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(560 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        SizeChanged += (_, _) => OnScreen.Keep(this);
        // What was typed stays under a cover.
        Closing += (_, e) => e.Cancel |= Covered.IsHiding(this) && (isBusy || !Equals(Boxes, begun));
        ForText.Text = row.FullName;
        WindowBox.ItemsSource = GuessedLimit.Windows.Select(h => new KeyValuePair<int, string>(h, MainModel.WindowText(h))).ToList();
        WindowBox.SelectedValue = 7 * 24;
        if (row.HasLimits) (GuessCard.Visibility, ReadText.Visibility) = (Visibility.Collapsed, Visibility.Visible);
        Loaded += async (_, _) => await BeginAsync();
    }

    private object Boxes => (TokensBox.Text, WindowBox.SelectedValue as int? ?? 0, CommandBox.Text);

    internal async Task BeginAsync()
    {
        try
        {
            var its = await model.OwnFigureAsync(row);
            (TokensBox.Text, WindowBox.SelectedValue, CommandBox.Text) = (its.Guess is { } guess ? Numbers.ToType(guess.Tokens) : "", its.Guess?.Hours ?? 7 * 24, its.Command);
            (begun, ShownText.Text) = (Boxes, row.OwnFigures);
            GuessCard.IsEnabled = CommandCard.IsEnabled = SaveButton.IsEnabled = true;
        }
        catch (Exception e) { Say(Problem.Describe(e, Phrase.Of("Your own figures couldn’t be read."))); }
    }

    private async void SaveClick(object sender, RoutedEventArgs e) => await SaveAsync();

    internal async Task SaveAsync()
    {
        if (isBusy) return;
        ProblemText.Text = "";
        var (typed, command) = (TokensBox.Text.Trim(), CommandBox.Text.Trim());
        var tokens = Wording.Number(typed) is { } number and >= 1 and <= GuessedLimit.Most ? (long)number : 0;
        if (typed.Length > 0 && tokens == 0) { Say(Phrase.Of($"“{typed}” isn’t a number of tokens. Type one like {Numbers.Count(5_000_000)}. Nothing has changed yet.")); return; }
        if (OwnFigures.ProblemOf(command) is { } wrong) { Say(wrong); return; }
        // Asked each time it is saved, so that one that came here in some other way never runs unseen.
        if (command.Length > 0 && !Confirm(Phrase.Of($"OmniGraft will run this command on this PC every 10 minutes, with all your rights:\n\n{command}\n\nAllow it only if you know what it does."))) return;
        (isBusy, SaveButton.IsEnabled, ShownText.Text) = (true, false, Phrase.Of("Looking…"));
        try
        {
            var problem = await model.SaveOwnFigureAsync(row, typed.Length == 0 ? null : new(tokens, (int)WindowBox.SelectedValue), command);
            ShownText.Text = problem is null ? row.OwnFigures.Length > 0 ? row.OwnFigures : Phrase.Of("Saved.") : "";
            if (problem is null) begun = Boxes; else Say(problem);
        }
        finally { (isBusy, SaveButton.IsEnabled) = (false, true); }
    }

    private void Say(string problem)
    {
        ProblemText.Text = problem;
        MainWindow.Announce(ProblemText);
    }
}
