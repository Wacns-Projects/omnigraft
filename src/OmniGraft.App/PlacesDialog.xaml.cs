using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A folder the person added. A new name is saved when they leave the box.</summary>
internal sealed class PlaceLine(TokenPlace place, TokensModel model) : Observable
{
    private string answer = "", state = "";

    public TokenPlace Place { get; private set; } = place;
    public string Heading => $"{Providers.Label(Place.Provider)}: {Place.Name}";
    public string Folder => Place.Folder;
    /// Looked up, because it can take a moment.
    public string State { get => state; private set => Set(ref state, value); }
    public async Task LookAsync() => State = await model.PlaceStateAsync(Place);
    public string NameSpoken => Phrase.Of($"Name of {Heading}");
    public string RemoveSpoken => Phrase.Of($"Remove {Heading}");
    /// What came of the last change, beside the box and the button.
    public string Answer { get => answer; set => Set(ref answer, value); }
    /// The last name that was typed is saved.
    public bool IsSaved { get; private set; }

    public string Name
    {
        get => Place.Name;
        set
        {
            var name = value.Trim();
            // The same answer as the last time wouldn't be read out again.
            Answer = "";
            var problem = name == Place.Name ? null : model.RenamePlace(Place, name);
            IsSaved = problem is { Length: 0 };
            Answer = IsSaved ? Phrase.Of("Saved.") : problem is null ? "" : $"{problem} {Phrase.Of($"It is still called “{Place.Name}”.")}";
            if (IsSaved) Place = Place with { Name = name };
            foreach (var changed in new[] { nameof(Name), nameof(Heading), nameof(NameSpoken), nameof(RemoveSpoken) }) Changed(changed);
        }
    }
}

/// <summary>Other folders whose chats are counted beside those of the accounts.</summary>
internal partial class PlacesDialog : Window
{
    private readonly TokensModel model;
    private readonly ObservableCollection<PlaceLine> lines;
    private bool busy;

    /// Replaced by tests, which can't answer a dialog.
    internal Func<string?> Choose { get; set; }
    internal Func<string, bool> Confirm { get; set; }

    public PlacesDialog(TokensModel model)
    {
        this.model = model;
        InitializeComponent();
        Languages.Dress(this);
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(540 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        Choose = () =>
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Phrase.Of("Choose a .claude or .codex folder"), InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) };
            return dialog.ShowDialog(this) == true ? dialog.FolderName : null;
        };
        Confirm = text => QuestionBox.Asks(this, text, Phrase.Of("Remove folder"));
        _ = model.LookAtChoicesAsync();
        AddButton.IsEnabled = model.ChoicesProblem.Length == 0;
        lines = new(model.ChoicesProblem.Length > 0 ? [] : model.Choices.Places.Select(p => new PlaceLine(p, model)));
        List.ItemsSource = lines;
        if (model.ChoicesProblem.Length > 0) (Problem.Text, Problem.Visibility) = (model.ChoicesProblem, Visibility.Visible);
        Loaded += async (_, _) =>
        {
            AddButton.Focus();
            await Task.WhenAll(lines.ToList().Select(l => l.LookAsync()));
        };
    }

    private async void Add(object sender, RoutedEventArgs e)
    {
        if (busy || Choose() is not { } folder) return;
        busy = true;
        Say(Phrase.Of("Looking for chats…"));
        PlaceLine? line = null;
        var problem = "";
        try
        {
            (var added, problem) = await model.AddPlaceAsync(folder);
            if (added is not null)
            {
                lines.Add(line = new(added, model));
                await line.LookAsync();
            }
        }
        finally { busy = false; }
        Say(line is null ? problem : Phrase.Of($"Added {line.Heading}.") + (model.IsOff ? " " + Phrase.Of("It is counted once you turn counting on.") : ""));
    }

    private async void Remove(object sender, RoutedEventArgs e)
    {
        var line = (PlaceLine)((FrameworkElement)sender).DataContext;
        if (busy || !Confirm($"{Phrase.Of($"Stop counting {line.Heading}?")}\n\n{Phrase.Of("Its counts are deleted. Chats that are gone from the folder can’t be counted again, even if you add it again. The folder itself stays as it is.")}")) return;
        busy = true;
        line.Answer = Phrase.Of("Removing…");
        var problem = await model.RemovePlaceAsync(line.Place);
        busy = false;
        if (model.Choices.Places.Any(p => TokenPlaces.IsSame(p, line.Place))) { line.Answer = problem; return; }
        // The button goes with its line, and nobody should remove the next one by pressing the same key again.
        AddButton.Focus();
        lines.Remove(line);
        Say(problem.Length > 0 ? problem : Phrase.Of($"Removed {line.Heading}."));
    }

    private void Say(string text)
    {
        Status.Text = text;
        Status.BringIntoView();
        MainWindow.Announce(Status);
    }

    private void AnswerChanged(object? sender, DataTransferEventArgs e)
    {
        // It has to be on screen before it can be read out.
        if (sender is TextBlock { Text.Length: > 0 } text) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { text.BringIntoView(); MainWindow.Announce(text); });
    }

    /// Enter and Escape close the window without leaving the box, which would lose the name in it.
    protected override void OnClosing(CancelEventArgs e)
    {
        // Its answer would go with the window.
        e.Cancel = Covered.IsHiding(this) && busy;
        if (FocusManager.GetFocusedElement(this) is TextBox { DataContext: PlaceLine line } box && box.Text.Trim() != line.Name)
        {
            box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            // It was refused, and the reason would go with the window.
            e.Cancel |= !line.IsSaved;
        }
        base.OnClosing(e);
    }
}
