using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

internal sealed class ModelLine(string name, bool isShown)
{
    public string Name => name;
    public bool IsShown { get; set; } = isShown;
}

/// <summary>Adds an API service or changes one. A saved key or header is never shown again.</summary>
internal partial class ServiceDialog : Window
{
    private readonly MainModel model;
    private readonly ApiService its;
    private readonly IReadOnlyList<ModelLine> lines;
    private readonly ApiService begun;
    /// The saved key and headers go with Save.
    private bool forgets;

    /// <param name="found">What another file had for it.</param>
    /// <param name="from">The file or link it comes from, or nothing.</param>
    public ServiceDialog(Window? owner, MainModel model, ApiService its, ServiceSecret? found = null, string from = "")
    {
        (this.model, this.its) = (model, its);
        InitializeComponent();
        Languages.Dress(this);
        Owner = owner;
        Title = its.Id.Length > 0 ? Phrase.Of($"Edit {its.Name}") : Phrase.Of("Add an API service");
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(600 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        SizeChanged += (_, _) => OnScreen.Keep(this);
        if (from.Length > 0) (FromText.Text, FromText.Visibility) = (Phrase.Of($"This comes from {from}. Your key and what you write would go to the addresses below, so save it only if you know them."), Visibility.Visible);
        // Those stand further down in a part that is closed, and the key can go there too.
        if (from.Length > 0 && its.OtherHosts.Count > 0) (FromText.Text, MoreBox.IsExpanded) = (FromText.Text + " " + Phrase.Of($"It has more addresses, which can get your key as well: {string.Join(Phrase.Comma, its.OtherHosts)}"), true);
        lines = [.. its.Models.Select(m => new ModelLine(m, !its.HiddenModels.Contains(m)))];
        ModelList.ItemsSource = lines;
        HideLine.Visibility = lines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowModels();
        (NameBox.Text, NoteBox.Text, ClaudeBox.Text, OpenAiBox.Text) = (its.Name, its.Note, its.ClaudeAddress, its.OpenAiAddress);
        (ModelBox.Text, OpusBox.Text, SonnetBox.Text, HaikuBox.Text, CodexBox.Text) = (its.Model, its.Opus, its.Sonnet, its.Haiku, its.CodexModel);
        ContextBox.Text = its.Context > 0 ? Numbers.Count(its.Context) : "";
        HeaderSwitch.IsChecked = its.KeyInHeader;
        HostsBox.Text = string.Join(Environment.NewLine, its.OtherHosts);
        (BalanceBox.Text, FieldBox.Text, UnitBox.Text) = (its.Balance?.Address ?? "", its.Balance?.Field ?? "", its.Balance?.Unit ?? "");
        if (found is not null) (KeyBox.Password, HeadersBox.Text) = (found.Key, string.Join(Environment.NewLine, found.Headers.Select(h => $"{h.Name}: {h.Value}")));
        ShowSaved();
        begun = Chosen;
        // What was typed stays under a cover.
        Closing += (_, e) => e.Cancel |= Covered.IsHiding(this) && HasChanges;
        Loaded += (_, _) => { if (its.Name.Length == 0) NameBox.Focus(); else KeyBox.Focus(); };
    }

    private bool HasChanges => forgets || KeyBox.Password.Length + HeadersBox.Text.Length > 0 || ServiceShare.ToText([Chosen]) != ServiceShare.ToText([begun]);

    private void ShowSaved()
    {
        var isSaved = its.HasSecret && !forgets;
        SavedText.Text = isSaved ? Phrase.Of("What is saved isn’t shown. Leave the box empty to keep it.") : "";
        ForgetButton.Visibility = isSaved ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Forget(object sender, RoutedEventArgs e) { forgets = true; ShowSaved(); KeyBox.Focus(); }

    private void ShowsChanged(object sender, RoutedEventArgs e) => ShowModels();
    private void ShowModels()
    {
        foreach (var box in new[] { ModelBox, OpusBox, SonnetBox, HaikuBox, CodexBox })
        {
            // The box would lose its text with the line that goes.
            var text = box.Text;
            box.ItemsSource = lines.Where(l => l.IsShown).Select(l => l.Name).ToList();
            box.Text = text;
        }
    }

    private static List<string> Lines(TextBox box) => [.. box.Text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0)];
    private ApiService Chosen => its with
    {
        Name = NameBox.Text.Trim(), Note = NoteBox.Text.Trim(), ClaudeAddress = ClaudeBox.Text.Trim().TrimEnd('/'), OpenAiAddress = OpenAiBox.Text.Trim().TrimEnd('/'), KeyInHeader = HeaderSwitch.IsChecked == true,
        Model = ModelBox.Text.Trim(), Opus = OpusBox.Text.Trim(), Sonnet = SonnetBox.Text.Trim(), Haiku = HaikuBox.Text.Trim(), CodexModel = CodexBox.Text.Trim(),
        Context = ContextBox.Text.Trim().Length == 0 ? 0 : Wording.Number(ContextBox.Text) is { } size and >= 1 and <= 100_000_000 ? (int)size : -1,
        OtherHosts = [.. Lines(HostsBox).Select(h => h.TrimEnd('/'))], HiddenModels = [.. lines.Where(l => !l.IsShown).Select(l => l.Name)],
        Balance = BalanceBox.Text.Trim().Length + FieldBox.Text.Trim().Length > 0 ? new(BalanceBox.Text.Trim(), FieldBox.Text.Trim(), UnitBox.Text.Trim()) : null,
    };

    private async void SaveClick(object sender, RoutedEventArgs e) => await SaveAsync();

    internal async Task<bool> SaveAsync()
    {
        ProblemText.Text = "";
        var headers = ApiService.HeadersIn(HeadersBox.Text);
        var chosen = Chosen;
        if ((chosen.Problem() ?? (headers is null ? Phrase.Of("Write each header on its own line as Name: value.") : null)) is { } wrong) return Fail(wrong);
        var key = KeyBox.Password.Trim();
        Accept.IsEnabled = false;
        var problem = await model.SaveServiceAsync(chosen, key.Length > 0 || forgets ? key : null, headers!.Count > 0 || forgets ? headers : null);
        Accept.IsEnabled = true;
        if (problem is not null) return Fail(problem);
        KeyBox.Clear();
        HeadersBox.Clear();
        Close();
        return true;
    }

    private bool Fail(string problem)
    {
        ProblemText.Text = problem;
        MainWindow.Announce(ProblemText);
        return false;
    }
}
