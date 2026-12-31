using System.Windows;
using System.Windows.Controls;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// In the same class as the other windows, as they all set the text size.
public sealed partial class TokensWindowTests
{
    private static async Task<MainModel> ModelOf(FakeBackend backend)
    {
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        return model;
    }
    private static T Off<T>(T window) where T : Window { (window.Left, window.Top, window.WindowStartupLocation) = (-20_000, 0, WindowStartupLocation.Manual); window.Show(); return window; }
    private static PcUsage UsageOf(string pc, long tokens) => new(pc, AppTests.Now, [new("claude", "work", "Max", AppTests.Now, [new("Weekly", 41.9, null)], tokens, 2)]);

    [Fact]
    public void Computers_are_added_up_and_their_places_saved() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { Own = UsageOf("DESKTOP", 1_000), PcAnswers = [new("laptop", UsageOf("LAPTOP", 2_000), null), new("server", null, "ssh couldn’t connect.")] };
        var dialog = Off(new ComputersDialog(null, await ModelOf(backend)));
        await Soon(dialog, () => dialog.List.Items.Count == 3);
        Assert.Contains("on 2 computers", dialog.SumText.Text);
        var rows = dialog.List.Items.Cast<PcRow>().ToList();
        Assert.Equal(("DESKTOP (this PC)", "LAPTOP", "server"), (rows[0].Name, rows[1].Name, rows[2].Name));
        Assert.Equal("ssh couldn’t connect.", rows[2].State);
        Assert.Equal("Weekly: 41 % left", rows[1].Accounts[0].Limits);
        dialog.HostsBox.Text = "laptop\r\n\r\n me@server \r\nLAPTOP";
        await dialog.SaveAsync();
        Assert.Equal(["laptop", "me@server"], backend.Pcs.Hosts);
        Assert.Equal(1, backend.UsageShared);
        backend.PcProblem = new GraftException("That isn’t a name.");
        await dialog.SaveAsync();
        Assert.Equal("That isn’t a name.", dialog.ProblemText.Text);
        dialog.Close();
    });

    [Fact]
    public void A_phone_is_added_with_a_code_and_removed() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var model = await ModelOf(backend);
        model.Settings.AcceptedRisks.Add($"{Risk.Phone}");
        var dialog = Off(new PhoneDialog(null, model));
        await Settle(dialog);
        Assert.False(dialog.AddPart.IsVisible);
        backend.PhoneProblem = new GraftException("Another program uses it.");
        await dialog.SwitchAsync(true);
        Assert.Equal((false, "Another program uses it."), (model.PhonePage, dialog.ProblemText.Text));
        backend.PhoneProblem = null;
        await dialog.SwitchAsync(true);
        Assert.True(model.PhonePage && backend.ServesPhones);
        Assert.True(dialog.CodeBack.IsVisible && dialog.Code.Source is not null);
        Assert.Equal(backend.Invitation, dialog.LinkBox.Text);
        backend.PhoneList = [new(Guid.NewGuid(), "iPhone", "", AppTests.Now, AppTests.Now)];
        backend.PhoneAdded!();
        await Soon(dialog, () => dialog.List.Items.Count == 1 && !dialog.CodeBack.IsVisible);
        Assert.Contains("iPhone", ((PhoneRow)dialog.List.Items[0]).RemoveName);
        Assert.Null(await model.RemovePhoneAsync(backend.PhoneList[0]));
        Assert.Empty(backend.PhoneList);
        backend.Invitation = null;
        await dialog.SwitchAsync(true);
        Assert.Contains("no home network", dialog.AddNote.Text);
        await dialog.SwitchAsync(false);
        Assert.False(model.PhonePage || backend.ServesPhones || dialog.AddPart.IsVisible);
        dialog.Close();
    });

    [Fact]
    public void The_phone_page_comes_back_at_the_start_only_when_it_was_on() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var model = await ModelOf(backend);
        await model.StartPhonePageAsync();
        Assert.False(backend.ServesPhones);
        model.Settings.PhonePage = true;
        await model.StartPhonePageAsync();
        Assert.True(backend.ServesPhones);
    });

    [Fact]
    public void The_way_into_the_Claude_app_has_what_is_entered_there() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var its = Service() with { ClaudeAddress = "https://api.example.com/x/v1/", Model = "big", Haiku = "small", KeyInHeader = true };
        var copied = new List<string>();
        var dialog = Off(new DesktopServiceDialog(null, await ModelOf(backend), its) { CopyText = copied.Add });
        await Settle(dialog);
        Assert.Equal(("https://api.example.com/x", "x-api-key", "big, small"), (dialog.AddressLine.Note, dialog.SchemeLine.Note, dialog.ModelsLine.Note));
        await dialog.CopyKeyAsync();
        Assert.Equal("made-up-key", Assert.Single(copied));
        Assert.DoesNotContain("made-up-key", dialog.Status.Text + dialog.KeyLine.Note);
        backend.ProviderProblem = new GraftException("It can’t be read here.");
        await dialog.CopyKeyAsync();
        Assert.Equal("It can’t be read here.", dialog.Status.Text);
        dialog.Close();
    });

    [Fact]
    public void Paid_credits_of_Antigravity_are_warned_of_before_they_are_saved() => OnWindowThread(async () =>
    {
        var (backend, _, dialog) = await OpenCodeSettings(Provider.Antigravity, b => b.Antigravity = true);
        Assert.False(dialog.LooserText.IsVisible || dialog.AnswersCard.IsVisible || dialog.RulesCard.IsVisible);
        ((ComboBox)FieldOf(dialog, Provider.Antigravity, CodeSettings.PaidCredits)).SelectedValue = "true";
        Assert.Contains("pay for", dialog.LooserText.Text);
        await dialog.SaveAsync();
        Assert.NotNull(backend.CodeSaved);
        dialog.Close();
    });
}
