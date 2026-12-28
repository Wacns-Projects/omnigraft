using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// The window that hands a conversation to another app.
public sealed partial class TokensWindowTests
{
    private static async Task<(HandOverDialog Dialog, HandOverModel Model, FakeBackend Backend)> OpenHandOver(List<string> copied, double width = 0, string text = "Fix the total.")
    {
        var backend = new FakeBackend { Reading = _ => new([ChatModelTests.Step(0, StepKind.Prompt, text), ChatModelTests.Step(1, StepKind.Reply, "Done.")], false) };
        backend.OnlyThese = [Account.Default(Provider.Claude), new() { Provider = Provider.Grok, Name = "studio", DataDir = @"X:\s", HomeDir = @"X:\s" }];
        var reader = new ChatModel(backend, ChatModelTests.Made);
        await reader.ReadAsync();
        var model = reader.HandOver();
        var dialog = Placed(new HandOverDialog(null, model, copied.Add));
        if (width > 0) dialog.Width = width;
        await Until(dialog, () => model.CanHandOver);
        return (dialog, model, backend);
    }

    [Fact]
    public void The_reader_offers_another_app_beside_the_ways_to_go_on() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { Reading = _ => new([ChatModelTests.Step(0, StepKind.Prompt, "Hello")], false) };
        var window = await OpenReader(new(backend, ChatModelTests.Made));
        Assert.True(((Button)window.FindName("HandOverButton")).IsEnabled);
        Assert.Same(((Button)window.FindName("ResumeButton")).Parent, ((Button)window.FindName("HandOverButton")).Parent);
        window.Close();
        window = await OpenReader(new(backend, ChatModelTests.Made with { Helper = new("h") }));
        Assert.False(((Button)window.FindName("HandOverButton")).IsEnabled);
        window.Close();
    });

    [Theory]
    [InlineData(0)]
    [InlineData(340)]
    public void All_is_shown_first_and_the_keyboard_stays_somewhere(double width) => OnWindowThread(async () =>
    {
        var copied = new List<string>();
        var (dialog, model, backend) = await OpenHandOver(copied, width);
        await Until(dialog, () => dialog.TargetBox.IsKeyboardFocusWithin || !dialog.IsActive);
        Assert.Equal((model.Preview, model.Message), (dialog.PreviewBox.Text, dialog.MessageText.Text));
        Assert.Contains("> Fix the total.", dialog.PreviewBox.Text);
        Assert.True(dialog.PreviewBox.IsReadOnly);
        Assert.Equal("studio", ((HandOverTarget)dialog.TargetBox.SelectedItem).Account.Name);
        Assert.Equal(model.Amounts[0], dialog.AmountBox.SelectedItem);
        Assert.Equal(Visibility.Collapsed, dialog.TooMuch.Visibility);
        Assert.StartsWith("The company behind the other app gets this text", dialog.Secrets.Text);
        Assert.Empty(backend.HandedOver);
        await dialog.GoAsync();
        await Settle(dialog);
        Assert.True(model.IsDone);
        Assert.Equal([model.Message], copied);
        Assert.Equal((Visibility.Visible, false), (dialog.AgainButton.Visibility, dialog.GoButton.IsEnabled));
        Assert.Same(dialog.AgainButton, FocusManager.GetFocusedElement(dialog));
        // Nothing sticks out at the side.
        foreach (var part in new FrameworkElement[] { dialog.AgainButton, dialog.GoButton, dialog.CloseButton, dialog.AnswerText, dialog.PreviewBox, dialog.TargetBox })
            Assert.InRange(part.TranslatePoint(new(part.ActualWidth, 0), dialog.Root).X, 0, dialog.Root.ActualWidth + 0.5);
        dialog.Close();
    });

    /// It could stay open for hours while the app worked on.
    [Fact]
    public void The_conversation_is_read_again_before_it_is_handed_over() => OnWindowThread(async () =>
    {
        List<ChatStep> steps = [ChatModelTests.Step(0, StepKind.Prompt, "Hello")];
        var backend = new FakeBackend { Reading = _ => new([.. steps], false) };
        var window = await OpenReader(new(backend, ChatModelTests.Made));
        steps.Add(ChatModelTests.Step(1, StepKind.Reply, "An hour later."));
        var shown = new List<HandOverModel>();
        await window.HandOverAsync(shown.Add);
        await shown.Single().LoadAsync();
        Assert.Contains("> An hour later.", shown[0].Preview);
        // Its old state isn't handed over either when that fails.
        backend.Reading = _ => throw new IOException("Gone.");
        await window.HandOverAsync(shown.Add);
        Assert.Single(shown);
        window.Close();
    });

    [Fact]
    public void The_wheel_scrolls_and_chooses_nothing() => OnWindowThread(async () =>
    {
        var (dialog, model, backend) = await OpenHandOver([]);
        dialog.Height = 320;
        await Settle(dialog);
        var its = model.Target;
        foreach (var box in new[] { dialog.TargetBox, dialog.AmountBox })
        {
            dialog.Scroller.ScrollToTop();
            box.Focus();
            dialog.Scroller.ScrollToTop();
            await Settle(dialog);
            var turn = new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -120) { RoutedEvent = Mouse.PreviewMouseWheelEvent };
            box.RaiseEvent(turn);
            await Settle(dialog);
            Assert.True(turn.Handled);
            Assert.True(dialog.Scroller.VerticalOffset > 0);
        }
        Assert.Same(its, model.Target);
        dialog.Close();
    });

    [Fact]
    public void What_leaves_the_PC_and_how_the_account_starts_is_said() => OnWindowThread(async () =>
    {
        var (dialog, model, backend) = await OpenHandOver([]);
        Assert.Equal(Visibility.Collapsed, dialog.Loose.Visibility);
        Assert.Contains(Inside<TextBlock>(dialog), t => t.Text.Contains("If a program such as OneDrive or Dropbox keeps this folder the same elsewhere, it copies the record there as soon as it is saved."));
        backend.Starts["studio"] = new() { Options = "--yolo" };
        await model.LoadAsync();
        await Settle(dialog);
        Assert.Equal((Visibility.Visible, model.StartCaution), (dialog.Loose.Visibility, dialog.Loose.Text));
        Assert.NotEmpty(model.StartCaution);
        dialog.Close();
    });

    [Fact]
    public void Warnings_about_the_size_and_about_keys_are_seen() => OnWindowThread(async () =>
    {
        var (dialog, model, backend) = await OpenHandOver([], text: new string('a', 500_000));
        Assert.Equal((Visibility.Visible, model.Caution), (dialog.TooMuch.Visibility, dialog.TooMuch.Text));
        backend.Secrets = _ => 1;
        // A choice makes the record anew.
        await model.HandOverAsync(_ => { });
        await model.UseFolderAsync(@"X:\other");
        await model.Looking;
        Assert.StartsWith("OmniGraft found what looks like a key or password in it. The company", dialog.Secrets.Text);
        dialog.ChooseFolder = () => null;
        dialog.Close();
    });
}
