using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using OmniGraft.Core;

namespace OmniGraft.App;

internal enum CrewPart { Board, Agents, Asked }

/// <summary>The board with tasks for agents, the person's own agents, and what connected assistants asked of others.</summary>
internal partial class CrewWindow : Window
{
    private readonly MainModel model;
    private UniformGrid? grid;
    private CrewModel Crew => model.Crew;

    public Action<OwnAgent> Chat { get; init; } = _ => { };
    public Action<Chat> GoOn { get; init; } = _ => { };

    public CrewWindow(MainModel model, CrewPart part = CrewPart.Board)
    {
        this.model = model;
        DataContext = Crew;
        InitializeComponent();
        Languages.Dress(this);
        GrowingWindow.Follow(this, Root, () => new(Math.Max(400, 320 * TextSize.Scale), Math.Max(420, 320 * TextSize.Scale)));
        Width = Math.Min(1040 * TextSize.Scale, SystemParameters.WorkArea.Width);
        Height = Math.Min(720 * TextSize.Scale, SystemParameters.WorkArea.Height);
        Show(part);
        Crew.PropertyChanged += Told;
        BoardColumns.SizeChanged += (_, _) => Fit();
        Closing += (_, e) => e.Cancel |= Covered.IsHiding(this);
        Closed += (_, _) => Crew.PropertyChanged -= Told;
        Loaded += async (_, _) => { await Crew.LoadAsync(); await Crew.LoadAskedAsync(); Fill(); };
    }

    public void Show(CrewPart part) => Parts.SelectedIndex = (int)part;
    private void Told(object? sender, System.ComponentModel.PropertyChangedEventArgs e) { if (e.PropertyName is nameof(CrewModel.HasAgents) or nameof(CrewModel.HasAsked) or nameof(CrewModel.BoardProblem)) Fill(); }

    private void Fill()
    {
        static Visibility When(bool its) => its ? Visibility.Visible : Visibility.Collapsed;
        (NoAgents.Visibility, NoAsked.Visibility) = (When(!Crew.HasAgents && Crew.AgentsProblem.Length == 0), When(!Crew.HasAsked && Crew.AskedProblem.Length == 0));
        (NewAgent.IsEnabled, NewCard.IsEnabled) = (Crew.AgentsProblem.Length == 0, Crew.BoardProblem.Length == 0);
        if (new[] { Crew.BoardProblem, Crew.AgentsProblem, Crew.AskedProblem }.FirstOrDefault(p => p.Length > 0) is { } problem) ProblemText.Text = problem;
    }

    private void GridLoaded(object sender, RoutedEventArgs e) { grid = (UniformGrid)sender; Fit(); }
    /// Beside each other where each column has room for its buttons, and else one under the other.
    private void Fit() { if (grid is not null) grid.Columns = BoardColumns.ActualWidth switch { >= 840 => 4, >= 440 => 2, _ => 1 }; }

    private async void PartChosen(object sender, SelectionChangedEventArgs e)
    {
        if (e.OriginalSource != Parts) return;
        ProblemText.Text = "";
        if (IsLoaded && Parts.SelectedItem == AskedPart) await Crew.LoadAskedAsync();
        Fill();
    }

    private static T Of<T>(object sender) => (T)((FrameworkElement)sender).DataContext;
    private void Say(string? problem)
    {
        ProblemText.Text = problem ?? "";
        if (problem is not null) MainWindow.Announce(ProblemText);
    }

    private void NewCardClick(object sender, RoutedEventArgs e) => new BoardCardDialog(this, model, null).ShowDialog();
    private void EditCardClick(object sender, RoutedEventArgs e) => new BoardCardDialog(this, model, Of<CardRow>(sender).Its).ShowDialog();
    private async void StartClick(object sender, RoutedEventArgs e) { var its = Of<CardRow>(sender).Its; if (!RiskDialog.Accepts(this, model, Risk.Unattended)) return; Say(null); if (await Crew.StartAsync(its) is { } problem) Say(problem); }
    private void StopClick(object sender, RoutedEventArgs e) => Crew.Stop(Of<CardRow>(sender).Its);
    private async void DoneClick(object sender, RoutedEventArgs e) => Say(await Crew.MoveAsync(Of<CardRow>(sender).Its, CardState.Done));
    private async void AgainClick(object sender, RoutedEventArgs e) => Say(await Crew.MoveAsync(Of<CardRow>(sender).Its, CardState.ToDo));
    private async void GoOnClick(object sender, RoutedEventArgs e)
    {
        if (await model.ChatOfAsync(Of<CardRow>(sender).Its) is { } chat) { Say(null); GoOn(chat); }
        else Say(Phrase.Of("This conversation wasn’t found. It may have been deleted."));
    }
    private async void CopyClick(object sender, RoutedEventArgs e)
    {
        var row = Of<CardRow>(sender);
        var (question, problem) = await Crew.AboutCopyAsync(row.Its);
        if (problem is not null) { Say(problem); return; }
        if (IsVisible && QuestionBox.Asks(this, question)) Say(await Crew.RemoveCopyAsync(row.Its));
    }
    private async void RemoveCardClick(object sender, RoutedEventArgs e)
    {
        var row = Of<CardRow>(sender);
        var stays = row.Its.Copy is null ? Phrase.Of("Its conversation stays in the app.") : Phrase.Of("Its conversation and its copy of the project stay.");
        if (QuestionBox.Asks(this, $"{Phrase.Of($"Remove the task “{row.Title}” from the board?")} {stays}")) Say(await Crew.RemoveCardAsync(row.Its));
    }

    private void NewAgentClick(object sender, RoutedEventArgs e) => new OwnAgentDialog(this, model, null).ShowDialog();
    private void EditAgentClick(object sender, RoutedEventArgs e) => new OwnAgentDialog(this, model, Of<OwnRow>(sender).Its).ShowDialog();
    private void TaskClick(object sender, RoutedEventArgs e) { if (new BoardCardDialog(this, model, null, Of<OwnRow>(sender).Its).ShowDialog() == true) Show(CrewPart.Board); }
    private void ChatClick(object sender, RoutedEventArgs e) => Chat(Of<OwnRow>(sender).Its);
    private void MemoryClick(object sender, RoutedEventArgs e) => new MemoryDialog(this, model, Of<OwnRow>(sender).Its).ShowDialog();
    private async void RemoveAgentClick(object sender, RoutedEventArgs e)
    {
        var row = Of<OwnRow>(sender);
        var lost = row.IsAssistant ? Phrase.Of("What it remembers is deleted. Its conversations stay in the app.") : Phrase.Of("Its conversations stay in the app.");
        if (QuestionBox.Asks(this, $"{Phrase.Of($"Remove the agent “{row.Name}”?")} {lost}")) Say(await Crew.RemoveAgentAsync(row.Its));
    }
    private async void YesClick(object sender, RoutedEventArgs e) => Say(await Crew.DecideAsync(Of<IdeaRow>(sender), true));
    private async void NoClick(object sender, RoutedEventArgs e) => Say(await Crew.DecideAsync(Of<IdeaRow>(sender), false));
    private async void ClearClick(object sender, RoutedEventArgs e) { if (QuestionBox.Asks(this, Phrase.Of("Clear this list? The conversations stay in the apps."))) Say(await Crew.ClearAskedAsync()); }
}
