using System.Windows;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// In the same class as the other windows, as they all set the text size.
public sealed partial class TokensWindowTests
{
    private static ApiService Service(string name = "Made up") => new() { Id = "a", Name = name, ClaudeAddress = "https://api.example.com/x", OtherHosts = ["https://eu.example.com"], Secret = "c2F2ZWQ=" };

    [Fact]
    public void An_API_service_is_added_tested_and_removed() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var (window, page, model) = await SettingsOf(backend, p => p.Services);
        var box = page.ServicesPart;
        await box.LookAsync();
        Assert.True(box.EmptyText.IsVisible);
        Assert.False(box.ExportButton.IsEnabled);
        backend.Provided = new() { Services = [Service()] };
        await box.LookAsync();
        var row = Assert.Single(box.Rows);
        Assert.Contains("No account uses it", row.About);
        await box.AskAsync(row, (m, s) => m.TestServiceAsync(s)!);
        Assert.All(box.Rows, r => Assert.True(r.IsFree));
        Assert.Contains("2 models", Assert.Single(box.Rows).Answer);
        Assert.Equal(["big", "small"], backend.Provided.Services[0].Models);
        Assert.Contains("eu.example.com", await model.FastestServiceAsync(box.Rows[0].Its));
        Assert.StartsWith("https://eu.example.com", backend.Provided.Services[0].ClaudeAddress);
        await box.LookAsync();
        string copied = "";
        box.CopyText = t => copied = t;
        await box.ActionsOf(box.Rows[0]).Single(a => a.Name.Contains("link")).Work();
        Assert.Equal("Made up", ServiceShare.FromLink(copied)!.Name);
        backend.ProviderProblem = new GraftException("The key was refused.");
        await box.AskAsync(box.Rows[0], (m, s) => m.TestServiceAsync(s)!);
        Assert.Equal("The key was refused.", box.Rows[0].Answer);
        box.Asks = _ => false;
        await box.ActionsOf(box.Rows[0]).Last().Work();
        Assert.Single(box.Rows);
        box.Asks = _ => true;
        await box.ActionsOf(box.Rows[0]).Last().Work();
        Assert.Empty(box.Rows);
        window.Close();
    });

    [Fact]
    public void A_saved_key_stays_unless_another_is_typed_or_it_is_forgotten() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { Provided = new() { Services = [Service()] } };
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        ServiceDialog Open(ApiService its, string from = "") { var d = new ServiceDialog(null, model, its, null, from) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual }; d.Show(); return d; }
        var dialog = Open(Service());
        Assert.True(dialog.ForgetButton.IsVisible);
        Assert.False(dialog.FromText.IsVisible);
        dialog.NameBox.Text = "";
        Assert.False(await dialog.SaveAsync());
        Assert.NotEqual("", dialog.ProblemText.Text);
        dialog.NameBox.Text = "Other";
        dialog.ContextBox.Text = "200000";
        Assert.True(await dialog.SaveAsync());
        Assert.Equal(("Other", 200_000, null, null), (backend.ServicesSaved[^1].Its.Name, backend.ServicesSaved[^1].Its.Context, backend.ServicesSaved[^1].Key, backend.ServicesSaved[^1].Headers));
        dialog = Open(Service());
        dialog.KeyBox.Password = " sk-made-up-2 ";
        Assert.True(await dialog.SaveAsync());
        Assert.Equal(("sk-made-up-2", null), (backend.ServicesSaved[^1].Key, backend.ServicesSaved[^1].Headers));
        dialog = Open(Service());
        dialog.ForgetButton.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.False(dialog.ForgetButton.IsVisible);
        Assert.True(await dialog.SaveAsync());
        Assert.Equal("", backend.ServicesSaved[^1].Key);
        Assert.Empty(backend.ServicesSaved[^1].Headers!);
        var saved = backend.ServicesSaved.Count;
        dialog = Open(Service() with { Id = "", Secret = "" }, "a link");
        Assert.True(dialog.FromText.IsVisible);
        dialog.Close();
        Assert.Equal(saved, backend.ServicesSaved.Count);
    });

    [Fact]
    public void An_account_uses_a_service_or_its_own_sign_in() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { Provided = new() { Services = [Service(), Service("Only Codex") with { Id = "b", ClaudeAddress = "", OpenAiAddress = "https://api.example.com/v1" }] } };
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        var row = model.AllRows.First(r => r.Provider == Provider.Claude && r.IsExtra);
        async Task<StartDialog> Open() { var d = new StartDialog(null, model, row) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual }; d.Show(); while (d.ServiceChoice.Items.Count == 0) await Settle(d); return d; }
        var dialog = await Open();
        Assert.Equal("", dialog.ServiceChoice.SelectedValue);
        dialog.ServiceChoice.SelectedValue = "b";
        await dialog.SaveAsync();
        Assert.True(dialog.SaveProblem.IsVisible);
        Assert.Empty(backend.Provided.Uses);
        dialog.ServiceChoice.SelectedValue = "a";
        await dialog.SaveAsync();
        Assert.Equal("a", Assert.Single(backend.Provided.Uses).Service);
        dialog = await Open();
        Assert.Equal("a", dialog.ServiceChoice.SelectedValue);
        dialog.ServiceChoice.SelectedValue = "";
        await dialog.SaveAsync();
        Assert.Empty(backend.Provided.Uses);
    });

    [Fact]
    public void Models_are_compared_one_after_the_other() => OnWindowThread(async () =>
    {
        var model = new MainModel(new FakeBackend(), () => AppTests.Now);
        await model.LoadAsync();
        var dialog = new CompareDialog(null, model, [Service() with { Model = "big", Models = ["big", "small"], HiddenModels = ["small"] }]) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
        dialog.Show();
        Assert.Equal(["big"], dialog.ModelChoice.Items.Cast<string>());
        Assert.False(dialog.AskButton.IsEnabled);
        dialog.Add();
        dialog.Add();
        Assert.Single(dialog.Chosen);
        dialog.ModelChoice.Text = "";
        dialog.Add();
        Assert.True(dialog.ProblemText.IsVisible);
        dialog.QuestionText.Text = "Why?";
        await dialog.AskAsync();
        Assert.Equal("big: Why?", dialog.Chosen[0].Text);
        Assert.NotEqual("", dialog.Chosen[0].Took);
        dialog.Close();
    });
}
