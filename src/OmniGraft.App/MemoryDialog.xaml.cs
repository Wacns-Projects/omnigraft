using System.Windows;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>What a personal assistant remembers, for the person to read and change.</summary>
internal partial class MemoryDialog : Window
{
    private readonly MainModel model;
    private readonly OwnAgent whose;
    private string begun = "";

    public MemoryDialog(Window? owner, MainModel model, OwnAgent whose)
    {
        (this.model, this.whose) = (model, whose);
        InitializeComponent();
        Languages.Dress(this);
        Owner = owner;
        Title = Phrase.Of($"What {HiddenNames.Own(whose.Name)} remembers");
        Root.LayoutTransform = new System.Windows.Media.ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(540 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        SizeChanged += (_, _) => OnScreen.Keep(this);
        Accept.IsEnabled = MemoryBox.IsEnabled = false;
        Closing += (_, e) => e.Cancel |= Covered.IsHiding(this) && MemoryBox.Text != begun;
        Loaded += async (_, _) => await LoadAsync();
    }

    internal async Task LoadAsync()
    {
        var (text, problem) = await model.Crew.MemoryAsync(whose);
        if (problem is not null) { Say(problem); return; }
        MemoryBox.Text = begun = text;
        Accept.IsEnabled = MemoryBox.IsEnabled = true;
        MemoryBox.Focus();
    }

    private void Say(string problem) { ProblemText.Text = problem; MainWindow.Announce(ProblemText); }

    private async void SaveClick(object sender, RoutedEventArgs e)
    {
        Accept.IsEnabled = false;
        var text = MemoryBox.Text;
        var problem = await model.Crew.SaveMemoryAsync(whose, text);
        Accept.IsEnabled = true;
        if (problem is not null) { Say(problem); return; }
        begun = text;
        Close();
    }
}
