using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// In the same class as the other windows, as they all set the text size.
public sealed partial class TokensWindowTests
{
    internal static async Task Settle(Window window) => await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);

    [Theory]
    [InlineData(360, 1)]
    [InlineData(560, 1)]
    [InlineData(480, 2)]
    [InlineData(1120, 2)]
    public void The_subscriptions_window_adds_changes_and_removes(double width, double scale) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var backend = new FakeBackend();
            var model = new MainModel(backend, () => AppTests.Now);
            await model.LoadAsync();
            var window = new PageWindow(new SubscriptionsPage(model)) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, Width = width, Height = 360 * scale };
            window.Show();
            await Settle(window);
            T Find<T>(string name) => (T)window.FindName(name);
            var (list, status, root) = (Find<ItemsControl>("List"), Find<TextBlock>("Status"), Find<FrameworkElement>("Root"));
            Assert.Equal((true, false, false), (Find<FrameworkElement>("Nothing").IsVisible, Find<FrameworkElement>("Figures").IsVisible, Find<FrameworkElement>("Year").IsVisible));
            Assert.Contains(Inside<TextBlock>(Find<FrameworkElement>("Nothing")), t => t.Text == "Nothing here yet");
            Assert.StartsWith("Add a plan you pay for", Find<TextBlock>("Intro").Text);

            var today = DateOnly.FromDateTime(AppTests.Now.DateTime);
            Subscription Made(string name, int days) => new(Guid.NewGuid(), name, new(20, "USD"), Every.Month, today.AddDays(days)) { Account = MainModel.LinkTo(model.Rows.First()), Note = "A note that takes more than one line where there isn’t much room" };
            await model.Subscriptions.SaveAsync(Made("First", 1));
            await model.Subscriptions.SaveAsync(Made("Second_plan-with-a-long-name-that-has-no-spaces", 2));
            // Started on the 31st and shown as another day.
            await model.Subscriptions.SaveAsync(Made("Third", 3) with { Next = new(2030, 1, 31) });
            await Settle(window);
            Assert.Equal(3, list.Items.Count);
            Assert.Equal((false, true, "3"), (Find<FrameworkElement>("Nothing").IsVisible, Find<FrameworkElement>("Figures").IsVisible, Find<TextBlock>("PlanCount").Text));

            // The month that is chosen stays chosen when the list changes, and says what is paid in it.
            var months = Find<ListBox>("Months");
            Assert.Equal((today.Month, 3), (((MonthColumn)months.SelectedItem).Month.Month, Find<ItemsControl>("Payments").Items.Count));
            months.SelectedIndex = 2;
            var chosen = (MonthColumn)months.SelectedItem;
            Assert.Equal((chosen.Name, "$60.00"), (Find<TextBlock>("MonthName").Text, Find<TextBlock>("MonthSums").Text));
            // The arrows go from month to month.
            var item = (ListBoxItem)months.ItemContainerGenerator.ContainerFromIndex(2);
            item.Focus();
            void Arrow(Key key) => ((UIElement)Keyboard.FocusedElement).RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, key) { RoutedEvent = Keyboard.KeyDownEvent });
            Arrow(Key.Right);
            Assert.Equal(3, months.SelectedIndex);
            Arrow(Key.Left);
            Assert.Equal(2, months.SelectedIndex);
            await model.Subscriptions.SaveAsync(backend.Subscriptions[0] with { Price = new(30, "USD") });
            await Settle(window);
            Assert.Equal((chosen.Month, "$70.00"), (((MonthColumn)months.SelectedItem).Month, Find<TextBlock>("MonthSums").Text));

            var content = (FrameworkElement)Find<ScrollViewer>("Scroller").Content;
            foreach (var part in Inside<FrameworkElement>(content).Where(e => e is TextBlock or Button && e.IsVisible && e.ActualWidth > 0))
                Assert.InRange(part.TransformToAncestor(content).TransformBounds(new(0, 0, part.ActualWidth, 1)).Right, 1, content.ActualWidth + 0.5);
            var add = Find<Button>("AddButton");
            Assert.InRange(add.TransformToAncestor(root).TransformBounds(new(0, 0, add.ActualWidth, add.ActualHeight)).Bottom, 1, root.ActualHeight);
            // The buttons of the list leave most of a small window to the list.
            Assert.True(Find<ScrollViewer>("Scroller").ActualHeight > root.ActualHeight / 2);
            List<Button> Buttons(string name) => Inside<Button>(list).Where(b => b.Name == name).ToList();
            Assert.Equal(["Edit First", "Edit Second_plan-with-a-long-name-that-has-no-spaces", "Edit Third"], Buttons("EditButton").Select(AutomationProperties.GetName));
            Assert.Equal("Remove First", AutomationProperties.GetName(Buttons("RemoveButton")[0]));

            // Refused in the question, then by the disk, then removed.
            var question = "";
            window.PageAs<SubscriptionsPage>().Confirm = text => { question = text; return false; };
            async Task Press(Button button, Func<bool> done) { button.Focus(); button.RaiseEvent(new(ButtonBase.ClickEvent)); await Until(window, done); }
            string AnswerOf(int line) => ((SubscriptionLine)list.Items[line]).Answer;
            await Press(Buttons("RemoveButton")[1], () => question.Length > 0);
            // Time enough to remove it all the same.
            await Task.Delay(100);
            Assert.Contains("doesn’t cancel the subscription itself", question);
            Assert.Equal(3, backend.Subscriptions.Count);
            window.PageAs<SubscriptionsPage>().Confirm = _ => true;
            backend.SubscriptionsProblem = new GraftException("The disk is full.");
            await Press(Buttons("RemoveButton")[1], () => AnswerOf(1).Length > 0);
            Assert.Equal(["", "The disk is full.", ""], list.Items.Cast<SubscriptionLine>().Select(l => l.Answer));
            // A change is answered beside its line, and a new one beside Add.
            Subscription? opened = null;
            window.PageAs<SubscriptionsPage>().OpenDialog = one => { opened = one; return "Mine"; };
            await Press(add, () => status.Text.Length > 0);
            Assert.Equal((null, "Added “Mine”."), (opened, status.Text));
            Assert.All(list.Items.Cast<SubscriptionLine>(), l => Assert.Equal("", l.Answer));
            await Press(Buttons("EditButton")[0], () => AnswerOf(0).Length > 0);
            Assert.Equal((backend.Subscriptions[0], ""), (opened, status.Text));
            Assert.Equal(["Saved.", "", ""], list.Items.Cast<SubscriptionLine>().Select(l => l.Answer));
            window.PageAs<SubscriptionsPage>().OpenDialog = _ => null;
            await Press(Buttons("EditButton")[0], () => AnswerOf(0).Length == 0);
            Assert.All(list.Items.Cast<SubscriptionLine>(), l => Assert.Equal("", l.Answer));
            backend.SubscriptionsProblem = null;
            await Press(Buttons("RemoveButton")[1], () => status.Text.Length > 0);
            Assert.StartsWith("Removed “Second", status.Text);
            Assert.Equal(["First", "Third"], backend.Subscriptions.Select(s => s.Name));
            // The keyboard goes to the line that took its place.
            if (window.IsActive) Assert.Equal("Edit Third", AutomationProperties.GetName((DependencyObject)FocusManager.GetFocusedElement(window)));

            backend.SubscriptionsProblem = new GraftException("Can’t be read.");
            await model.Subscriptions.LoadAsync();
            Assert.Equal(("Can’t be read.", false, false), (Find<TextBlock>("ProblemText").Text, add.IsEnabled, list.IsVisible));
            await Press(Find<Button>("AgainButton"), () => Find<TextBlock>("AgainAnswer").Text.Length > 0);
            Assert.Equal("It still can’t be read.", Find<TextBlock>("AgainAnswer").Text);
            backend.SubscriptionsProblem = null;
            await Press(Find<Button>("AgainButton"), () => list.IsVisible);
            Assert.Equal((true, true), (add.IsEnabled, list.IsVisible));
            window.Close();
        }
        finally { TextSize.Scale = before; }
    }, "en-GB");

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void The_subscription_dialog_says_what_is_wrong_and_keeps_the_first_day(double scale) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var backend = new FakeBackend { Plan = "Pro" };
            var model = new MainModel(backend, () => AppTests.Now);
            await model.LoadAsync();
            await model.RefreshAsync();
            SubscriptionDialog Open(Subscription? one)
            {
                var opened = new SubscriptionDialog(null, model, one) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
                opened.MaxHeight = Math.Min(opened.MaxHeight, 720);
                opened.Show();
                return opened;
            }
            var dialog = Open(null);
            T Find<T>(string name) => (T)dialog.FindName(name);
            TextBox Box(string name) => Find<TextBox>(name);
            async Task<string> Save()
            {
                Find<Button>("Accept").RaiseEvent(new(ButtonBase.ClickEvent));
                // It is off exactly while it saves.
                await Until(dialog, () => Find<Button>("Accept").IsEnabled);
                return Find<TextBlock>("Problem").Text;
            }
            await Settle(dialog);
            Assert.Equal("Give the subscription a name.", await Save());
            // The account fills in a name, but never over one that was typed.
            var accounts = Find<ComboBox>("AccountBox");
            var work = accounts.Items.Cast<KeyValuePair<AccountLink?, string>>().ToList().FindIndex(a => a.Value == "Claude account work");
            accounts.SelectedIndex = work;
            Assert.Equal("Claude Pro", Box("NameBox").Text);
            Box("NameBox").Text = "Mine";
            accounts.SelectedIndex = 0;
            Assert.Equal("Mine", Box("NameBox").Text);
            accounts.SelectedIndex = work;

            Box("PriceBox").Text = "20,00 or so";
            Assert.Equal("“20,00 or so” isn’t a price. Type only the number, like 19.99.", await Save());
            Box("PriceBox").Text = "20";
            Box("CurrencyBox").Text = "E1";
            Assert.StartsWith("Type the currency as three letters", await Save());
            Assert.Equal("GBP", new SubscriptionDialog(null, model, null).FindName("CurrencyBox") is TextBox { Text: var usual } ? usual : "");
            Box("CurrencyBox").Text = "EUR";
            Assert.Equal("Type a date, like 14/06/2030.", await Save());
            Box("DateBox").Text = "soon";
            Assert.Equal("“soon” isn’t a date. Type one like 14/06/2030.", await Save());
            Box("DateBox").Text = "14/06/2300";
            Assert.StartsWith("That date is too far away.", await Save());
            Assert.Empty(backend.Subscriptions);
            var (accept, root) = (Find<Button>("Accept"), Find<FrameworkElement>("Root"));
            Assert.InRange(accept.TransformToAncestor(root).Transform(new(0, accept.ActualHeight)).Y, 1, root.ActualHeight);
            Assert.All(Inside<Control>(root).Where(c => c is TextBox { Name.Length: > 0, TemplatedParent: null } or ComboBox or CheckBox), c =>
                Assert.NotEqual("", System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(c).GetName()));
            Box("DateBox").Text = "31/01/2030";
            backend.SubscriptionsProblem = new GraftException("The disk is full.");
            Assert.Equal("The disk is full.", await Save());
            backend.SubscriptionsProblem = null;
            await Save();
            Assert.Equal("Mine", dialog.Saved);
            var saved = Assert.Single(backend.Subscriptions);
            Assert.Equal((new Money(20, "EUR"), Every.Month, new DateOnly(2030, 1, 31), true, model.Rows.Single(r => r.Name == "work").FullName), (saved.Price, saved.Every, saved.Next, saved.Renews, model.AccountOf(saved)));

            // A short month's day stands in for the 31st only on screen.
            var june = saved with { Next = new(2030, 3, 31) };
            var clock = new MainModel(backend, () => AppTests.Now.AddDays(20));
            await clock.LoadAsync();
            model = clock;
            dialog = Open(june);
            Assert.Equal("30/06/2030", Box("DateBox").Text);
            Box("NoteBox").Text = "Ours";
            await Save();
            Assert.Equal((june.Id, june.Next, "Ours"), (backend.Subscriptions[0].Id, backend.Subscriptions[0].Next, backend.Subscriptions[0].Note));
            // One that is cancelled ends on the day shown.
            dialog = Open(june);
            Find<CheckBox>("RenewsBox").IsChecked = false;
            Assert.Equal("Date it ends", AutomationProperties.GetName(Box("DateBox")));
            await Save();
            Assert.Equal((new DateOnly(2030, 6, 30), false), (backend.Subscriptions[0].Next, backend.Subscriptions[0].Renews));
        }
        finally { TextSize.Scale = before; }
    }, "en-GB");

    [Theory]
    [InlineData(440, 1)]
    [InlineData(440, 2)]
    [InlineData(680, 1)]
    [InlineData(1600, 2)]
    public void The_menu_and_the_buttons_below_it_fit_the_main_window(double width, double scale) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var model = new MainModel(new DemoBackend());
            await model.LoadAsync();
            var window = new MainWindow(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false, Width = width };
            window.Show();
            await Settle(window);
            var root = (FrameworkElement)window.FindName("Root");
            var buttons = Inside<ListBoxItem>(window.Menu).Concat<FrameworkElement>(Inside<Button>(window.Updates).Where(b => b.IsVisible))
                .Select(b => b.TransformToAncestor(root).TransformBounds(new(0, 0, b.ActualWidth, b.ActualHeight))).ToList();
            Assert.Equal(window.Menu.Items.Count + 1, buttons.Count);
            // Without enough room they keep their size and are cut off by the panel around them.
            Assert.All(Inside<ListBoxItem>(window.Menu), i => Assert.InRange(i.TransformToAncestor(window.Menu).Transform(new(i.ActualWidth, 0)).X, 1, window.Menu.ActualWidth + 0.5));
            var panel = window.UpdateButtons;
            Assert.All(panel.Children.OfType<FrameworkElement>().Where(b => b.IsVisible), b => Assert.InRange(b.TransformToAncestor(panel).Transform(new(b.ActualWidth, 0)).X, 1, panel.ActualWidth + 0.5));
            foreach (var one in buttons)
            {
                Assert.InRange(one.Right, 0, root.ActualWidth + 0.5);
                Assert.InRange(one.Bottom, 0, root.ActualHeight + 0.5);
                Assert.DoesNotContain(buttons, other => other != one && Rect.Intersect(one, other) is { IsEmpty: false, Width: > 1, Height: > 1 });
            }
            window.Close();
        }
        finally { TextSize.Scale = before; }
    });
}
