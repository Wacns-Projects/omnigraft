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
    [Fact]
    public void A_folder_of_ones_own_is_offered_only_for_an_app_that_can_use_it_and_takes_the_name_along() => OnWindowThread(async () =>
    {
        var (_, model) = await KimiAndGrok();
        var window = new MainWindow(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        var dialog = NameDialog.Add(window, model);
        var (choice, button) = ((ComboBox)dialog.FindName("AppChoice"), (Button)dialog.FindName("FromFolder"));
        foreach (var item in choice.Items.Cast<ComboBoxItem>())
        {
            choice.SelectedItem = item;
            Assert.Equal(AppParts.CanUseFolder(((AppGroup)item.Tag).Provider), button.Visibility == Visibility.Visible);
        }
        choice.SelectedItem = choice.Items.Cast<ComboBoxItem>().Single(i => Equals(i.Content, "Kimi"));
        dialog.Show();
        ((TextBox)dialog.FindName("NameBox")).Text = "client";
        var (title, name) = ("", "");
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += (_, _) =>
        {
            if (window.OwnedWindows.OfType<FolderDialog>().FirstOrDefault() is not { } next) return;
            (title, name) = (next.Title, ((TextBox)next.FindName("NameBox")).Text);
            timer.Stop();
            next.Close();
        };
        timer.Start();
        button.RaiseEvent(new(ButtonBase.ClickEvent));
        await Came(() => title.Length > 0);
        Assert.Equal(("Use a folder you have for Kimi", "client"), (title, name));
        window.Close();
    });

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void A_folder_of_ones_own_is_shown_before_it_is_added_and_each_answer_is_beside_its_control(double scale) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var (backend, model) = await KimiAndGrok();
            string? chosen = null;
            var dialog = new FolderDialog(model, Provider.Grok) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, Choose = () => chosen };
            dialog.Show();
            T Named<T>(string name) => (T)dialog.FindName(name);
            var (choose, accept, status, found, name, problem) = (Named<Button>("ChooseButton"), Named<Button>("Accept"), Named<TextBlock>("Status"), Named<StackPanel>("Found"), Named<TextBox>("NameBox"), Named<TextBlock>("Problem"));
            void Press(Button button) => button.RaiseEvent(new(ButtonBase.ClickEvent));
            Assert.Contains("GROK_HOME", Named<TextBlock>("Intro").Text);

            // Nothing was chosen.
            Press(choose);
            Assert.Equal((0, "", false, false), (backend.Folders.Count, status.Text, accept.IsEnabled, found.IsVisible));
            chosen = @"D:\bad";
            Press(choose);
            await Came(() => status.Text == "Nothing of it was found there.");
            Assert.Equal((false, false), (accept.IsEnabled, found.IsVisible));

            chosen = @"D:\a good one with a rather long name that does not fit on a single line of this dialog\grok";
            Press(choose);
            await Came(() => found.IsVisible && accept.IsEnabled);
            Assert.Equal("", status.Text);
            Assert.Equal(chosen, Named<TextBlock>("FolderText").Text);
            Assert.Equal("2 conversations\nIts settings\nA sign-in, which wasn’t opened for this", Named<TextBlock>("Facts").Text);
            Assert.DoesNotContain(backend.Folders, f => f.StartsWith("add"));
            var body = Named<FrameworkElement>("Root");
            await dialog.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            // What was found is in sight, also where not all has room.
            var seen = Named<ScrollViewer>("Scroller");
            var top = found.TranslatePoint(new(), seen).Y;
            Assert.InRange(top, -0.5, seen.ActualHeight - 1);
            Assert.True(seen.ScrollableHeight > 0 ? choose.IsKeyboardFocused || choose.IsFocused : name.IsFocused);
            foreach (var part in Inside<FrameworkElement>(body).Where(p => p is Button { IsVisible: true } or TextBlock { Text.Length: > 0, IsVisible: true }))
                Assert.InRange(part.TransformToAncestor(body).TransformBounds(new(0, 0, part.ActualWidth, 1)).Right, 1, body.ActualWidth + 0.5);

            name.Text = "taken";
            Press(accept);
            await Came(() => problem.Text.Contains("already an account"));
            Assert.True(dialog.IsVisible && accept.IsEnabled);
            // Another folder that can't be used takes back what was found.
            chosen = @"D:\bad";
            Press(choose);
            await Came(() => status.Text.Length > 0 && choose.IsEnabled);
            Assert.Equal((false, false, ""), (accept.IsEnabled, found.IsVisible, problem.Text));

            chosen = @"D:\good without";
            Press(choose);
            await Came(() => accept.IsEnabled);
            Assert.Contains("No sign-in yet", Named<TextBlock>("Facts").Text);
            name.Text = "folder";
            Press(accept);
            await Came(() => !dialog.IsVisible);
            Assert.Equal(@"add Grok folder D:\good without", backend.Folders[^1]);
            Assert.Contains("Its folder stays where it is", model.Message);
            Assert.Contains("Sign in", model.Message);
            Assert.Equal("In a folder of yours", RowOf(model, Provider.Grok, "folder").Origin);
        }
        finally { TextSize.Scale = before; }
    });

    [Fact]
    public void Removing_an_account_in_a_folder_of_ones_own_offers_no_deletion() => OnWindowThread(async () =>
    {
        var (backend, model) = await KimiAndGrok();
        Assert.Null(await model.UseFolderAsync(new(Provider.Kimi, @"D:\good", 1, true, true), "folder"));
        var row = RowOf(model, Provider.Kimi, "folder");
        var dialog = new RemoveDialog(null, model, row);
        Assert.Equal(Visibility.Collapsed, ((UIElement)dialog.FindName("Choices")).Visibility);
        Assert.Contains("You made its folder yourself, so it stays as it is", ((TextBlock)dialog.FindName("Explanation")).Text);
        dialog.Close();
    });
}
