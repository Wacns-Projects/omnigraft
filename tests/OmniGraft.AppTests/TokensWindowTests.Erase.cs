using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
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
    public void Erasing_asks_first_and_leaves_a_card_that_turns_counting_on(double scale) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var backend = new FakeBackend { EraseProblem = new GraftException("Counting is off, but 12 files couldn't be erased. Try again.") };
            backend.Tokens["work"] = [new(DateTimeOffset.Now, "claude-opus-5-6", @"C:\work\shop", "a", 0, 0, 0, 0, 1000)];
            var model = new TokensModel(backend, backend.Accounts, () => DateTimeOffset.Now, default);
            var window = new PageWindow(new TokensPage(model)) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
            (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
            window.Show();
            SetActiveWindow(new System.Windows.Interop.WindowInteropHelper(window).Handle);
            async Task Settled()
            {
                do await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); while (!model.CanCount);
                await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            }
            await Settled();
            T Named<T>(string name) => (T)window.FindName(name);
            var (card, on, answer, budget) = (Named<Border>("OffCard"), Named<Button>("OnButton"), Named<TextBlock>("OnAnswer"), Named<TextBox>("BudgetBox"));
            var erase = Named<Button>("MoreButton").ContextMenu.Items.Cast<MenuItem>().Single(i => (string)i.Header == "_Erase and stop counting…");
            var asked = "";
            async Task Erase(bool sure)
            {
                window.PageAs<TokensPage>().Confirm = text => { asked = text; return sure; };
                erase.RaiseEvent(new(MenuItem.ClickEvent));
                await Settled();
            }
            async Task PressOn()
            {
                on.RaiseEvent(new(ButtonBase.ClickEvent));
                // It loses the keyboard until there is an answer, which takes as long as the erasing.
                for (var i = 0; i < 1000 && model.IsOff && !on.IsKeyboardFocused; i++) await Task.Delay(10);
                await Settled();
            }
            await Choose(window, "PlansTab");
            budget.Focus();
            await Erase(sure: false);
            Assert.Equal((model.EraseQuestion, false, false, true), (asked, model.IsOff, card.IsVisible, model.HasUse));

            await Erase(sure: true);
            Assert.Equal((true, false, true), (card.IsVisible, budget.IsVisible, on.IsKeyboardFocused));
            Assert.StartsWith("Counting is off, but 12 files", model.State);
            void Fits()
            {
                Assert.InRange(Named<FrameworkElement>("Scroller").ActualHeight, Named<FrameworkElement>("Root").ActualHeight / 2, double.MaxValue);
                foreach (var part in Inside<TextBlock>(card).Where(t => t.IsVisible).Concat<FrameworkElement>([on]))
                    Assert.InRange(part.TransformToAncestor(card).TransformBounds(new(0, 0, part.ActualWidth, 1)).Right, 1, card.ActualWidth);
            }
            Fits();

            await PressOn();
            Assert.Equal((true, true, true), (model.IsOff, answer.IsVisible, on.IsKeyboardFocused));
            Assert.StartsWith("Counting is off, but 12 files", answer.Text);
            Fits();
            backend.EraseProblem = null;

            backend.ChoicesProblem = new GraftException("The file can't be read.");
            await PressOn();
            Assert.Equal(("The file can't be read.", true, true), (answer.Text, answer.IsVisible, on.IsKeyboardFocused));
            Fits();
            backend.ChoicesProblem = null;
            await PressOn();
            Assert.Equal((false, false, true), (model.IsOff, card.IsVisible, budget.IsVisible));
            window.Close();
        }
        finally { TextSize.Scale = before; }
    });
}
