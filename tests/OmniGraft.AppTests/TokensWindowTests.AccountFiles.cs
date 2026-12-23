using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed partial class TokensWindowTests
{
    private static async Task Settle(Window window, Func<bool> done)
    {
        for (var i = 0; !done(); i++) { Assert.True(i < 1000); await Task.Delay(5); }
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        var body = (FrameworkElement)window.FindName("Root");
        foreach (var part in Inside<FrameworkElement>(body).Where(p => p is Button { IsVisible: true } or TextBox { IsVisible: true } or TextBlock { Text.Length: > 0, IsVisible: true }))
            Assert.InRange(part.TransformToAncestor(body).TransformBounds(new(0, 0, part.ActualWidth, 1)).Right, 1, body.ActualWidth + 0.5);
    }

    private static T Placed<T>(T window) where T : Window
    {
        (window.Left, window.Top, window.WindowStartupLocation) = (-20_000, 0, WindowStartupLocation.Manual);
        window.Show();
        return window;
    }

    [Theory, InlineData(1), InlineData(2)]
    public void Accounts_are_exported_with_a_password_only_when_logins_go_along(double scale) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var backend = new FakeBackend();
            var model = new MainModel(backend, () => AppTests.Now);
            await model.LoadAsync();
            string? chosen = null;
            var copied = "";
            var dialog = Placed(new ExportAccountsDialog(model) { Choose = () => chosen, Copy = t => copied = t });
            var (save, status, logins, password) = ((Button)dialog.FindName("SaveButton"), (TextBlock)dialog.FindName("Status"), (CheckBox)dialog.FindName("WithLogins"), (TextBox)dialog.FindName("PasswordBox"));
            void Press(ButtonBase button) => button.RaiseEvent(new(ButtonBase.ClickEvent));
            await Settle(dialog, () => save.IsVisible);
            Assert.False(password.IsVisible);
            // Cancelled.
            Press(save);
            Assert.Empty(backend.Exported);
            chosen = @"C:\x\mine.omnigraft-accounts";
            Press(save);
            await Settle(dialog, () => status.Text == "Saved 2 accounts in mine.omnigraft-accounts.");
            Assert.Equal((chosen, "work,new", null), Assert.Single(backend.Exported));

            logins.IsChecked = true;
            await Settle(dialog, () => password.IsVisible);
            Press((Button)dialog.FindName("CopyButton"));
            Assert.Equal(password.Text, copied);
            var suggested = password.Text;
            password.Text = "123456789012";
            Press(save);
            Assert.StartsWith("This password is too easy", status.Text);
            Assert.Single(backend.Exported);
            password.Text = suggested;
            Press(save);
            // Until it is done, nothing it depends on can change, and the window stays.
            Assert.Equal((false, false), (password.IsEnabled, logins.IsEnabled));
            dialog.Close();
            Assert.True(dialog.IsVisible);
            await Settle(dialog, () => status.Text.Contains("The login of “work” is in it."));
            Assert.True(password.IsEnabled);
            Assert.Equal(suggested, backend.Exported[1].Password);

            foreach (ExportLine line in ((ItemsControl)dialog.FindName("List")).Items) line.Chosen = false;
            await Settle(dialog, () => !save.IsEnabled);
            dialog.Close();
        }
        finally { TextSize.Scale = before; }
    });

    [Theory, InlineData(1), InlineData(2)]
    public void Accounts_of_a_file_are_shown_before_the_chosen_ones_are_added(double scale) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var backend = new FakeBackend
            {
                LookingAtFile = (_, password) => password is null ? throw new PasswordNeeded() : password != "right" ? throw new GraftException("The password is wrong, or the file is damaged.") :
                [
                    new() { App = Provider.Claude, Name = "one", Note = new string('w', 150) }, new() { App = Provider.ChatGpt, Name = "two", HasLogin = true, Email = "you@example.com" },
                    new() { App = Provider.ChatGpt, Name = "same", HasLogin = true, Suggested = false, Remark = "The same account as “x”" }, new() { App = Provider.ChatGpt, Name = "old", Kind = OfferKind.Known, Suggested = false },
                ],
            };
            var model = new MainModel(backend, () => AppTests.Now);
            await model.LoadAsync();
            var dialog = Placed(new ImportAccountsDialog(model) { Choose = () => @"C:\x\mine.omnigraft-accounts" });
            T Named<T>(string name) => (T)dialog.FindName(name);
            var (status, import, list, password, logins) = (Named<TextBlock>("Status"), Named<Button>("ImportButton"), Named<ItemsControl>("List"), Named<PasswordBox>("PasswordField"), Named<FrameworkElement>("LoginPart"));
            void Press(string name) => Named<Button>(name).RaiseEvent(new(ButtonBase.ClickEvent));
            Press("ChooseButton");
            await Settle(dialog, () => status.Text.StartsWith("This file has a password"));
            Assert.False(import.IsVisible);
            password.Password = "wrong";
            Press("OpenButton");
            await Settle(dialog, () => status.Text.StartsWith("The password is wrong"));
            Assert.True(password.IsVisible);
            password.Password = "right";
            Press("OpenButton");
            await Settle(dialog, () => list.Items.Count == 4);
            Assert.False(password.IsVisible);
            Assert.Equal("", password.Password);
            var lines = list.Items.Cast<OfferLine>().ToList();
            Assert.Equal([true, true, false, false], lines.Select(l => l.Chosen));
            Assert.Contains("you@example.com", lines[1].About);
            Assert.Equal("Import 2 accounts", import.Content);
            Assert.True(logins.IsVisible);
            lines[1].Chosen = false;
            await Settle(dialog, () => (string)import.Content == "Import 1 account");
            // Nothing with a login is chosen.
            Assert.False(logins.IsVisible);
            lines[1].Chosen = true;
            lines[0].Name = "not a name";
            Press("ImportButton");
            Assert.StartsWith("“not a name” can’t be the name", status.Text);
            Assert.Empty(backend.ImportedOffers);
            lines[0].Name = " renamed ";
            Assert.Contains("renamed", lines[0].Spoken);

            backend.ImportProblem = new GraftException("“two” is open.");
            Press("ImportButton");
            await Settle(dialog, () => status.Text == "“two” is open.");
            Assert.Equal(4, list.Items.Count);
            backend.ImportProblem = null;
            Named<CheckBox>("OnlyHere").IsChecked = true;
            Press("ImportButton");
            await Settle(dialog, () => status.Text.StartsWith("Imported “renamed” and “two”. Open “renamed” and sign in once. Keep the file: it still has the login of “same”, which"));
            Assert.Equal(("renamed,two", true), Assert.Single(backend.ImportedOffers));
            Assert.Equal((0, false), (list.Items.Count, import.IsVisible));
            Assert.Contains(model.Rows, r => r.Name == "renamed");
            dialog.Close();
        }
        finally { TextSize.Scale = before; }
    });

    [Fact]
    public void A_copied_password_stays_out_of_the_clipboards_history() => OnWindowThread(() =>
    {
        var data = ExportAccountsDialog.Secret("made-up");
        Assert.Equal("made-up", data.GetData(DataFormats.UnicodeText));
        Assert.True(data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing"));
        Assert.Equal(new byte[4], Assert.IsType<System.IO.MemoryStream>(data.GetData("CanIncludeInClipboardHistory")).ToArray());
        return Task.CompletedTask;
    });

    [Fact]
    public void An_email_address_in_a_file_is_hidden_when_they_are_hidden_everywhere() =>
        Assert.DoesNotContain("@", new OfferLine(new() { App = Provider.ChatGpt, Name = "x", Email = "you@example.com" }, hidesEmail: true).Spoken);
}
