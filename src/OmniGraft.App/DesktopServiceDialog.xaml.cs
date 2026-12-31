using System.Windows;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Leads through the Claude app's own window for another service. The names of its menus and fields stay as the app has them.</summary>
internal partial class DesktopServiceDialog : Window
{
    private readonly MainModel model;
    private readonly ApiService its;
    /// Replaced by tests. The clipboard belongs to everybody.
    internal Action<string> CopyText { get; set; } = ExportAccountsDialog.CopySecret;

    public DesktopServiceDialog(Window? owner, MainModel model, ApiService its)
    {
        (this.model, this.its) = (model, its);
        InitializeComponent();
        Languages.Dress(this);
        Owner = owner;
        Title = Phrase.Of($"Use {its.Name} in the Claude app");
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(560 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        SizeChanged += (_, _) => OnScreen.Keep(this);
        // As the app writes them, in English only.
        var (developer, setup) = ("Help > Troubleshooting > Enable Developer Mode", "Developer > Configure Third-Party Inference…");
        var (provider, gateway, kind, fixedKey) = ("Inference provider", "Gateway", "Credential kind", "Static API key");
        var (test, apply, restart) = ("Test connection", "Apply Changes", "Save & Restart");
        WayText.Text = string.Join("\n",
            Phrase.Of($"1. Open the menu ☰ at the top left, then {developer}. Once is enough."),
            Phrase.Of($"2. Open {setup}"),
            Phrase.Of($"3. Choose “{gateway}” as the “{provider}” and “{fixedKey}” as the “{kind}”, and enter what stands below."),
            Phrase.Of($"4. Press “{test}”. If it works, press “{apply}” and then “{restart}”."));
        AddressLine.Note = Address;
        KeyLine.Note = its.HasSecret ? Phrase.Of("Saved here. It isn’t shown, and what you copy stays out of the clipboard’s history") : Phrase.Of("None is saved here. The Claude app wants one, so enter any word");
        KeyButton.Visibility = its.HasSecret ? Visibility.Visible : Visibility.Collapsed;
        SchemeLine.Note = its.KeyInHeader ? "x-api-key" : "Bearer";
        var models = Models;
        ModelsLine.Note = models.Count > 0 ? string.Join(Phrase.Comma, models) : Phrase.Of("Leave them empty. The app then asks the service, and shows those whose names say Claude");
        ModelsButton.Visibility = models.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        BackText.Text = Phrase.Of($"Choose the sign-in with Anthropic when the app starts. {setup} is also there to change the values or take them out.");
    }

    /// The app adds /v1/messages itself.
    private string Address => its.ClaudeAddress.TrimEnd('/') is var address && address.EndsWith("/v1", StringComparison.OrdinalIgnoreCase) ? address[..^3].TrimEnd('/') : address;
    /// Without the “[1m]” at the end, which only Claude Code understands.
    private IReadOnlyList<string> Models => [.. new[] { its.Model, its.Opus, its.Sonnet, its.Haiku }.Select(m => m.EndsWith("[1m]", StringComparison.OrdinalIgnoreCase) ? m[..^4] : m).Where(m => m.Length > 0).Distinct()];

    private void CopyAddress(object sender, RoutedEventArgs e) => Copy(Address, Phrase.Of("The address is copied."));
    private void CopyModels(object sender, RoutedEventArgs e) => Copy(string.Join("\n", Models), Phrase.Of("The names are copied, one on each line."));
    private async void CopyKey(object sender, RoutedEventArgs e) => await CopyKeyAsync();

    internal async Task CopyKeyAsync()
    {
        try { Copy(await model.KeyOfAsync(its), Phrase.Of("The key is copied. Enter it only in the Claude app.")); }
        catch (Exception e) when (e is not OutOfMemoryException) { Say(Problem.Describe(e, Phrase.Of("The key couldn’t be read."))); }
    }

    private void Copy(string text, string done)
    {
        try { CopyText(text); Say(done); }
        catch (Exception e) when (e is not OutOfMemoryException) { Say(Phrase.Of("It couldn’t be copied. Another program is using the clipboard.")); }
    }

    private void Say(string text)
    {
        Status.Text = text;
        MainWindow.Announce(Status);
    }
}
