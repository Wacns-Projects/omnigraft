using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

internal sealed class ComparedModel(ApiService its, string model) : Observable
{
    public ApiService Its => its;
    public string Model => model;
    public string Name => $"{its.Name}: {model}";
    public string RemoveName => Phrase.Of($"Remove {Name}");
    public string Text { get; set { field = value; Changed(); } } = "";
    public string Took { get; set { field = value; Changed(); } } = "";
}

/// <summary>Sends one question to several models of the person's API services and shows the answers beside the time they took. Nothing of it is saved.</summary>
internal partial class CompareDialog : Window
{
    private const int Most = 6;
    private readonly MainModel model;
    private bool isAsking, isClosed;
    internal ObservableCollection<ComparedModel> Chosen { get; } = [];

    public CompareDialog(Window? owner, MainModel model, IReadOnlyList<ApiService> services)
    {
        this.model = model;
        InitializeComponent();
        Languages.Dress(this);
        Owner = owner;
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(600 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        SizeChanged += (_, _) => OnScreen.Keep(this);
        List.ItemsSource = Chosen;
        QuestionText.Text = Phrase.Of("Explain in two sentences why the sky is blue.");
        ServiceChoice.ItemsSource = services;
        ServiceChoice.SelectedIndex = 0;
        Chosen.CollectionChanged += (_, _) => Fit();
        Closed += (_, _) => isClosed = true;
    }

    private void Fit() => (AskButton.IsEnabled, AddButton.IsEnabled, ModelsCard.IsEnabled) = (!isAsking && Chosen.Count > 0, !isAsking && Chosen.Count < Most, !isAsking);

    private void ServiceChosen(object sender, SelectionChangedEventArgs e)
    {
        if (ServiceChoice.SelectedItem is not ApiService its) return;
        ModelChoice.ItemsSource = its.ShownModels;
        ModelChoice.Text = new[] { its.Model, its.CodexModel, its.Sonnet }.FirstOrDefault(m => m.Length > 0) ?? its.ShownModels.FirstOrDefault() ?? "";
    }

    private void AddClick(object sender, RoutedEventArgs e) => Add();
    internal void Add()
    {
        var name = ModelChoice.Text.Trim();
        ProblemText.Text = ServiceChoice.SelectedItem is not ApiService || !ApiService.IsModel(name) ? Phrase.Of("Choose a model first.") : "";
        if (ProblemText.Text.Length > 0) { MainWindow.Announce(ProblemText); return; }
        var chosen = (ApiService)ServiceChoice.SelectedItem;
        if (Chosen.All(c => c.Model != name || !c.Its.Equals(chosen))) Chosen.Add(new(chosen, name));
    }

    private void RemoveClick(object sender, RoutedEventArgs e) { if (!isAsking) Chosen.Remove((ComparedModel)((FrameworkElement)sender).DataContext); }

    private async void AskClick(object sender, RoutedEventArgs e) => await AskAsync();
    internal async Task AskAsync()
    {
        var question = QuestionText.Text.Trim();
        if (question.Length == 0 || isAsking) return;
        isAsking = true;
        Fit();
        foreach (var one in Chosen) (one.Text, one.Took) = ("", "");
        foreach (var one in Chosen.ToList())
        {
            // Whoever closes it doesn't pay for the rest.
            if (isClosed) break;
            one.Took = Phrase.Of("Asking…");
            (one.Text, one.Took) = await model.AskServiceAsync(one.Its, one.Model, question);
        }
        isAsking = false;
        Fit();
    }
}
