using System.IO;
using System.Windows;
using System.Windows.Controls;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>An API service in the list, and what came of asking it.</summary>
internal sealed class ServiceRow(ApiService its, string about) : Observable
{
    public ApiService Its => its;
    public string About => about;
    public string Answer { get; set { field = value; Changed(); } } = "";
    public bool IsFree { get; set { field = value; Changed(); } } = true;
    public string TestName => Phrase.Of($"Test {its.Name}");
    public string EditName => Phrase.Of($"Edit {its.Name}");
    public string MoreName => Phrase.Of($"More for {its.Name}");
}

/// <summary>The API services, in Settings.</summary>
internal partial class ServicesBox : UserControl
{
    /// Replaced by tests, which can't answer a dialog.
    internal Func<Window, bool?> OpenDialog { get; set; } = d => d.ShowDialog();
    internal Func<string, bool> Asks { get; set; }
    internal Func<string?> AskFile { get; set; }
    internal Func<string?> AskPlace { get; set; }
    internal Action<string> CopyText { get; set; } = Clipboard.SetText;

    public ServicesBox()
    {
        InitializeComponent();
        Languages.Dress(this);
        ReadyChoice.ItemsSource = ReadyServices.All;
        ReadyChoice.SelectedIndex = 0;
        Asks = text => QuestionBox.Asks(Host, text);
        var kinds = $"{Phrase.Of("Settings of a tool")}|*.json;*.toml";
        AskFile = () => new Microsoft.Win32.OpenFileDialog { Title = Phrase.Of("Import API services"), Filter = kinds } is var d && d.ShowDialog(Host) == true ? d.FileName : null;
        AskPlace = () => new Microsoft.Win32.SaveFileDialog { Title = Phrase.Of("Export API services"), Filter = "JSON|*.json", FileName = "omnigraft-services.json" } is var d && d.ShowDialog(Host) == true ? d.FileName : null;
        IsVisibleChanged += async (_, e) => { if (e.NewValue is true) await LookAsync(); };
    }

    private Window? Host => Window.GetWindow(this);
    private MainModel? Model => DataContext as MainModel;
    internal IReadOnlyList<ServiceRow> Rows => List.ItemsSource as IReadOnlyList<ServiceRow> ?? [];

    internal async Task LookAsync()
    {
        if (Model is not { } model) return;
        try
        {
            var book = await model.ServicesAsync();
            var before = Rows;
            List.ItemsSource = book.Services.Select(s =>
            {
                var apps = Enum.GetValues<Provider>().Where(s.Fits).Select(Apps.ProgramName).ToList();
                var users = model.AllRows.Where(r => book.IdOf(r.Account) == s.Id).Select(r => r.FullName).ToList();
                var about = Phrase.Of($"For {string.Join(Phrase.Comma, apps)}.") + " " + (users.Count == 0 ? Phrase.Of("No account uses it.") : Phrase.Of($"Used by {string.Join(Phrase.Comma, users)}."));
                var was = before.FirstOrDefault(r => r.Its.Id == s.Id);
                return new ServiceRow(s, about) { Answer = was?.Answer ?? "", IsFree = was?.IsFree ?? true };
            }).ToList();
            ProblemText.Text = "";
        }
        catch (Exception e) when (e is not OutOfMemoryException) { List.ItemsSource = null; ProblemText.Text = Problem.Describe(e, Phrase.Of("The services couldn’t be read.")); }
        EmptyText.Visibility = Rows.Count == 0 && ProblemText.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ExportButton.IsEnabled = CompareButton.IsEnabled = Rows.Count > 0;
    }

    private static ServiceRow RowOf(object sender) => (ServiceRow)((FrameworkElement)sender).DataContext;
    private async void Test(object sender, RoutedEventArgs e) => await AskAsync(RowOf(sender), async (m, s) => await m.TestServiceAsync(s));

    /// One thing at a time for each, and the answer stands below it.
    internal async Task AskAsync(ServiceRow row, Func<MainModel, ApiService, Task<string?>> ask)
    {
        if (Model is not { } model || !row.IsFree) return;
        (row.IsFree, row.Answer) = (false, Phrase.Of("Asking…"));
        var answer = await ask(model, row.Its) ?? "";
        // The list can have been read again meanwhile.
        row = Rows.FirstOrDefault(r => r.Its.Id == row.Its.Id) ?? row;
        row.IsFree = true;
        row.Answer = answer;
        await LookAsync();
    }

    private async void Edit(object sender, RoutedEventArgs e) => await EditAsync(RowOf(sender).Its);
    private async void AddReady(object sender, RoutedEventArgs e) => await EditAsync((ApiService)ReadyChoice.SelectedItem);
    private async void AddOwn(object sender, RoutedEventArgs e) => await EditAsync(new());

    internal async Task EditAsync(ApiService its, ServiceSecret? found = null, string from = "")
    {
        if (Model is not { } model) return;
        OpenDialog(new ServiceDialog(Host, model, its, found, from));
        await LookAsync();
    }

    private void More(object sender, RoutedEventArgs e)
    {
        var row = RowOf(sender);
        var menu = new ContextMenu { PlacementTarget = (UIElement)sender };
        foreach (var (name, isThere, work) in ActionsOf(row))
        {
            if (!isThere) continue;
            var item = new MenuItem { Header = name };
            item.Click += async (_, _) => await work();
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    internal IReadOnlyList<(string Name, bool IsThere, Func<Task> Work)> ActionsOf(ServiceRow row)
    {
        var at = Rows.ToList().IndexOf(row);
        return
        [
            (Phrase.Of("Show what is left"), row.Its.Balance is not null, () => AskAsync(row, (m, s) => m.ServiceBalanceAsync(s)!)),
            (Phrase.Of("Use the fastest address"), row.Its.OtherHosts.Count > 0, () => AskAsync(row, (m, s) => m.FastestServiceAsync(s)!)),
            (Phrase.Of("Use in the Claude app…"), row.Its.ClaudeAddress.Length > 0, () => { if (Model is { } model) OpenDialog(new DesktopServiceDialog(Host, model, row.Its)); return Task.CompletedTask; }),
            (Phrase.Of("Make a copy"), true, () => AskAsync(row, (m, s) => m.CopyServiceAsync(s))),
            (Phrase.Of("Move up"), at > 0, () => AskAsync(row, (m, s) => m.ShiftServiceAsync(s, -1))),
            (Phrase.Of("Move down"), at < Rows.Count - 1, () => AskAsync(row, (m, s) => m.ShiftServiceAsync(s, 1))),
            (Phrase.Of("Copy a link without the key"), true, () => { CopyLink(row); return Task.CompletedTask; }),
            (Phrase.Of("Remove…"), true, () => RemoveAsync(row)),
        ];
    }

    private void CopyLink(ServiceRow row)
    {
        try { CopyText(ServiceShare.LinkTo(row.Its)); row.Answer = Phrase.Of("The link is copied. Who opens it in OmniGraft adds this service with a key of their own."); }
        catch (Exception e) when (e is not OutOfMemoryException) { row.Answer = Phrase.Of("The link couldn’t be copied. Another program is using the clipboard."); }
    }

    private async Task RemoveAsync(ServiceRow row)
    {
        if (!Asks(Phrase.Of($"Remove {row.Its.Name} and its key from OmniGraft? Accounts that use it go back to their own sign-in. This can’t be undone.")) || Model is not { } model) return;
        if (await model.RemoveServiceAsync(row.Its) is { } problem) row.Answer = problem; else await LookAsync();
    }

    private async void Import(object sender, RoutedEventArgs e) => await ImportAsync();
    internal async Task ImportAsync()
    {
        if (AskFile() is not { } file) return;
        FileText.Text = "";
        try
        {
            if (new FileInfo(file).Length > 1 << 22) throw new GraftException(Phrase.Of("This file is too large."));
            var found = ServiceShare.Read(await File.ReadAllTextAsync(file));
            // Each one is seen before it is saved.
            foreach (var (its, secret) in found) await EditAsync(its, secret, Path.GetFileName(file));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { FileText.Text = Problem.Describe(ex, Phrase.Of("The file couldn’t be read.")); }
    }

    private async void Export(object sender, RoutedEventArgs e) => await ExportAsync();
    internal async Task ExportAsync()
    {
        if (Model is not { } model || AskPlace() is not { } file) return;
        try
        {
            await File.WriteAllTextAsync(file, ServiceShare.ToText((await model.ServicesAsync()).Services));
            FileText.Text = Phrase.Of("Exported, without the keys.");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { FileText.Text = Problem.Describe(ex, Phrase.Of("The file couldn’t be written.")); }
    }

    private void Compare(object sender, RoutedEventArgs e) { if (Model is { } model) OpenDialog(new CompareDialog(Host, model, [.. Rows.Select(r => r.Its)])); }
}
