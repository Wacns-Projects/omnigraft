using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed partial class TokensWindowTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Folders_are_added_renamed_and_removed_with_answers_beside_the_buttons(double scale) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        var root = Path.Combine(Path.GetTempPath(), "og-places-" + Guid.NewGuid().ToString("N"));
        try
        {
            var backend = new FakeBackend();
            var model = new TokensModel(backend, backend.Accounts, () => DateTimeOffset.Now, default);
            await model.CountAsync();
            var (chosen, sure) = ((string?)null, false);
            var dialog = new PlacesDialog(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, Choose = () => chosen, Confirm = _ => sure };
            dialog.Show();
            SetActiveWindow(new System.Windows.Interop.WindowInteropHelper(dialog).Handle);
            T Named<T>(string name) => (T)dialog.FindName(name);
            var (add, status, list, body) = (Named<Button>("AddButton"), Named<TextBlock>("Status"), Named<ItemsControl>("List"), Named<FrameworkElement>("Root"));
            // Nobody has to leave a folder out because of copies.
            Assert.Contains("the total counts them once", string.Join(" ", Inside<TextBlock>(body).Select(t => t.Text)));
            async Task Settled(Func<bool> done)
            {
                for (var i = 0; !done() || !model.CanCount; i++) { Assert.True(i < 1000); await Task.Delay(5); }
                await dialog.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                foreach (var part in Inside<FrameworkElement>(body).Where(p => p.IsVisible && p is TextBox or Button || p is TextBlock { Text.Length: > 0, IsVisible: true }))
                    Assert.InRange(part.TransformToAncestor(body).TransformBounds(new(0, 0, part.ActualWidth, 1)).Right, 1, body.ActualWidth + 0.5);
            }
            T Part<T>(string name) where T : FrameworkElement => (T)list.ItemTemplate.FindName(name, (ContentPresenter)list.ItemContainerGenerator.ContainerFromIndex(0));
            void Press(Button button) => button.RaiseEvent(new(ButtonBase.ClickEvent));

            Press(add);
            Assert.Equal("", status.Text);
            chosen = @"\\server.example.com\share\.claude";
            Press(add);
            await Settled(() => status.Text.StartsWith("Only folders on this PC"));
            chosen = PlacesTests.Made(root, "Old PC with a long name");
            Press(add);
            await Settled(() => list.Items.Count == 1);
            Assert.Equal("Added Claude: old-pc-with-a-long-name.", status.Text);

            var (box, answer, remove) = (Part<TextBox>("NameBox"), Part<TextBlock>("LineAnswer"), Part<Button>("RemoveButton"));
            Assert.Equal(("Name of Claude: old-pc-with-a-long-name", "Remove Claude: old-pc-with-a-long-name"), (AutomationProperties.GetName(box), AutomationProperties.GetName(remove)));
            box.Focus();
            box.Text = "work";
            // The reason would go with the window.
            dialog.Close();
            await Settled(() => answer.Text.Length > 0);
            Assert.Equal((true, "old-pc-with-a-long-name"), (dialog.IsVisible, box.Text));
            Assert.Contains("already a Claude account called 'work'", answer.Text);
            box.Text = "attic";
            add.Focus();
            await Settled(() => answer.Text == "Saved.");
            Assert.Equal("attic", Assert.Single(backend.Choices.Places).Name);

            Press(remove);
            Assert.Single(backend.Choices.Places);
            sure = true;
            remove.Focus();
            Press(remove);
            await Settled(() => list.Items.Count == 0);
            Assert.Equal(("Removed Claude: attic.", true, 0), (status.Text, add.IsKeyboardFocused, backend.Choices.Places.Count));
            Assert.Contains("attic", backend.Forgotten);
            dialog.Close();
            Assert.False(dialog.IsVisible);

            backend.ChoicesProblem = new GraftException("The file can't be read.");
            await model.LookAtChoicesAsync();
            dialog = new PlacesDialog(model);
            Assert.Equal((false, Visibility.Visible), (Named<Button>("AddButton").IsEnabled, Named<TextBlock>("Problem").Visibility));
        }
        finally
        {
            TextSize.Scale = before;
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    });
}
