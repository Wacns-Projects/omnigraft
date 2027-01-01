using System.Windows;
using System.Windows.Controls.Primitives;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// In the same class as the other windows, as they all set the text size.
public sealed partial class TokensWindowTests
{
    [Fact]
    public void The_window_with_chats_shows_one_from_its_beginning_to_a_question_and_two_side_by_side() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var model = await ModelOf(backend);
        var desk = model.Live;
        var first = desk.New(System.IO.Path.GetTempPath())!;
        var window = Off(new LiveWindow(desk));
        await Settle(window);
        Assert.Equal((Visibility.Visible, Visibility.Collapsed, false), (window.LeftPane.NewPart.Visibility, window.LeftPane.HeldPart.Visibility, window.SplitButton.IsEnabled));
        await window.LeftPane.BeginAsync();
        await Settle(window);
        Assert.Equal((Visibility.Collapsed, Visibility.Visible), (window.LeftPane.NewPart.Visibility, window.LeftPane.HeldPart.Visibility));
        window.LeftPane.DraftBox.Text = "Look around";
        await window.LeftPane.SendAsync();
        Assert.Equal("Look around", Assert.Single(backend.Live[0].Sent).Text);
        backend.Live[0].Tell(new LiveAsked(new("q", "Bash", System.Text.Json.JsonSerializer.SerializeToElement(new { command = "npm test" }), [new("allow", LiveAnswerKind.Allow), new("deny", LiveAnswerKind.Deny)])));
        await Soon(window, () => first.HasAsk);
        await Settle(window);
        Assert.Equal((Visibility.Visible, 1), (window.LeftPane.AskPart.Visibility, window.TabList.Items.Count));
        // Behind another window nobody saw it, so nothing can be answered before it is in front for a moment.
        Assert.DoesNotContain(first.Ask!.Buttons, b => b.CanPress);
        window.LeftPane.IsInFront = () => true;
        window.LeftPane.Again(null, EventArgs.Empty);
        Assert.DoesNotContain(first.Ask.Buttons, b => b.CanPress);
        await Soon(window, () => first.Ask.Buttons.All(b => b.CanPress));
        window.LeftPane.Again(null, EventArgs.Empty);
        Assert.DoesNotContain(first.Ask.Buttons, b => b.CanPress);
        // With little height, the buttons of a question stay in sight.
        (window.Width, window.Height) = (500, 420);
        await Settle(window);
        Assert.Equal(Visibility.Collapsed, window.LeftPane.Foot.Visibility);
        Assert.True(window.LeftPane.AskScroller.ActualHeight > 60, $"{window.LeftPane.AskScroller.ActualHeight}");
        Assert.Same(window.LeftPane.AskAll, window.LeftPane.WhyPart.Parent);
        // A long one that is there before the window counts as seen only after scrolling through it.
        backend.Live[0].Tell(new LiveUnasked("q"));
        backend.Live[0].Tell(new LiveAsked(new("long", "Bash", System.Text.Json.JsonSerializer.SerializeToElement(new { command = string.Join("\n", Enumerable.Range(1, 200).Select(i => $"echo {i}")) }), [new("allow", LiveAnswerKind.Allow), new("deny", LiveAnswerKind.Deny)])));
        await Soon(window, () => first.Ask?.Fields.Count > 0 && first.HasAsk);
        var pane = new LivePane { IsInFront = () => true, DataContext = first };
        var apart = Off(new Window { Content = pane, Width = 900, Height = 900, ShowInTaskbar = false, ShowActivated = false });
        await Soon(apart, () => first.Ask!.Buttons[1].CanPress);
        await Settle(apart);
        Assert.Same(pane.AskEnd, pane.WhyPart.Parent);
        Assert.Equal((false, "Scroll through all of it first."), (first.Ask!.Buttons[0].CanPress, first.Ask.Hint));
        for (var i = 0; i < 200 && !first.Ask.Buttons[0].CanPress; i++) { pane.AskScroller.PageDown(); await Settle(apart); }
        Assert.True(first.Ask.Buttons[0].CanPress);
        apart.Close();
        backend.Live[0].Tell(new LiveUnasked("long"));
        // The last words come along with the end.
        foreach (var its in new LiveEvent[] { new LiveUnasked("q"), new LiveSaid("m", StepKind.Reply, "Found it.", true), new LiveEnded(LiveEnd.Done) }) backend.Live[0].Tell(its);
        await Soon(window, () => !first.HasAsk);
        await Settle(window);
        Assert.Equal(("Found it.", Visibility.Visible), (first.Rows[^1].Step.Text, window.LeftPane.Foot.Visibility));
        desk.New(System.IO.Path.GetTempPath());
        window.SplitButton.RaiseEvent(new(ButtonBase.ClickEvent));
        await Settle(window);
        // One at a time where both have no room, the one that was chosen.
        Assert.Equal((true, 2, 1), (desk.IsSplit, window.TabList.Items.Count, new UIElement[] { window.LeftPane, window.RightPart }.Count(p => p.IsVisible)));
        desk.Show(desk.Right!);
        Assert.Equal((Visibility.Collapsed, Visibility.Visible), (window.LeftPane.Visibility, window.RightPart.Visibility));
        desk.Show(desk.Left!);
        Assert.Equal((Visibility.Visible, Visibility.Collapsed), (window.LeftPane.Visibility, window.RightPart.Visibility));
        (window.Width, window.Height) = (1000, 700);
        await Settle(window);
        Assert.Equal((Visibility.Visible, Visibility.Visible), (window.LeftPane.Visibility, window.RightPart.Visibility));
        window.End();
        Assert.Empty(desk.Tabs);
    });
}
