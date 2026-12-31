using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using OmniGraft.App;
using Xunit;

namespace OmniGraft.AppTests;

public sealed partial class TokensWindowTests
{
    private static async Task<(PageWindow Window, SettingsPage Page, MainModel Model)> Settings(double width = 1000, Func<MainModel, SettingsPage>? make = null)
    {
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        var page = make?.Invoke(model) ?? new SettingsPage(model);
        var window = new PageWindow(page) { Left = -20_000, Top = 0, Width = width, Height = 700, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        await Idle(window);
        return (window, page, model);
    }

    private static async Task Idle(Window window) => await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);

    [Theory]
    [InlineData(1000, 1)]
    [InlineData(376, 1)]
    [InlineData(1000, 2.25)]
    // Narrower than the window can be with the largest text.
    [InlineData(450, 2.25)]
    public void Settings_show_one_category_and_everything_in_it_has_a_name_and_fits(double width, double scale) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var (window, page, _) = await Settings(width);
            if (width < window.ActualWidth - 1) (window.MinWidth, window.Width) = (0, width);
            await Idle(window);
            var all = page.Categories.Children.Cast<SettingCategory>().ToList();
            Assert.Equal(["Look", "Limits", "Notifications", "Conversations", "Agents", "Dictation", "Accounts and files", "API services", "Storage", "Backup and reset", "Windows and updates", "How to use OmniGraft", "Help and about"], all.Select(c => c.Title));
            Assert.Same(page.Look, page.Category);
            var cut = new List<string>();
            foreach (var category in all)
            {
                page.Choose(category);
                await Idle(window);
                Assert.Same(category, Assert.Single(all, c => c.IsVisible));
                Assert.Equal(0, page.Scroller.VerticalOffset);
                var controls = Inside<Control>(category).Where(c => c is ButtonBase or ComboBox or TextBox && c.TemplatedParent is null or ContentPresenter && c.IsVisible).ToList();
                Assert.NotEmpty(controls);
                Assert.All(controls, c =>
                {
                    Assert.NotEqual("", new[] { AutomationProperties.GetName(c), (c as ContentControl)?.Content as string ?? "" }.Max());
                    var place = c.TransformToAncestor(page.Categories).TransformBounds(new(c.RenderSize));
                    Assert.InRange(place.Left, 0, place.Right);
                    Assert.True(place.Right >= 1);
                    if (place.Right > page.Categories.ActualWidth + 0.5) cut.Add($"{category.Title}, {AutomationProperties.GetName(c)} {(c as ContentControl)?.Content}: {place.Right} of {page.Categories.ActualWidth}");
                });
                page.Scroller.ScrollToEnd();
                await Idle(window);
            }
            // All of them, so that one run is enough.
            Assert.True(cut.Count == 0, string.Join(" | ", cut));
            window.Close();
        }
        finally { TextSize.Scale = before; }
    });

    [Fact]
    public void A_narrow_page_has_a_choice_instead_of_the_list_of_categories() => OnWindowThread(async () =>
    {
        var (window, page, _) = await Settings();
        Assert.True(page.CategoryList.IsVisible && !page.CategoryChoice.IsVisible);
        page.Choose(page.Notifications);
        window.Width = 500;
        await Idle(window);
        Assert.True(!page.CategoryList.IsVisible && page.CategoryChoice.IsVisible);
        Assert.Equal("Notifications", page.CategoryChoice.SelectedItem.ToString());
        page.CategoryChoice.SelectedIndex = 1;
        Assert.Same(page.Limits, page.Category);
        // A choice in a category isn't one of a category.
        await Idle(window);
        page.AmountChoice.SelectedIndex = 1;
        Assert.Same(page.Limits, page.Category);
        window.Width = 1000;
        await Idle(window);
        Assert.Equal("Limits", page.CategoryList.SelectedItem.ToString());
        window.Close();
    });

    [Fact]
    public void The_keyboard_goes_from_the_categories_through_the_lines_in_their_order() => OnWindowThread(async () =>
    {
        var (window, page, _) = await Settings();
        page.Choose(page.Notifications);
        page.TakeKeyboard();
        await Idle(window);
        var passed = new List<string>();
        for (var i = 0; i < 7; i++)
        {
            var at = (FrameworkElement)FocusManager.GetFocusedElement(window);
            passed.Add(AutomationProperties.GetName(at));
            at.MoveFocus(new(FocusNavigationDirection.Next));
        }
        Assert.Equal(["Notifications", "Tell me when a limit is low", "Start it with Windows", "No, don’t start OmniGraft with Windows for this", "Levels for each account and kind of limit", "Tell me when a limit is used up", "Tell me when an account can be used again"], passed);
        window.Close();
    });

    [Fact]
    public void Settings_of_agents_open_at_their_category_and_keep_words_when_leaving_it() => OnWindowThread(async () =>
    {
        var (window, page, model) = await Settings(make: SettingsPage.AtAgents);
        Assert.Same(page.Agents, page.Category);
        Assert.True(page.AgentsHeading.IsVisible);
        page.WordsBox.Focus();
        page.WordsBox.Text = "deploy";
        page.Choose(page.Look);
        Assert.Equal("deploy", model.WarnOfWords);
        window.Close();
    });

    [Fact]
    public void Agents_say_why_everything_is_off_without_conversations() => OnWindowThread(async () =>
    {
        var (window, page, model) = await Settings(make: SettingsPage.AtAgents);
        bool Says() => Inside<SettingCard>(page.Agents).Any(c => c is { Heading: "Conversations are off", IsVisible: true });
        Assert.False(Says());
        model.ShowConversations = false;
        await Idle(window);
        Assert.True(Says());
        Inside<Button>(page.Agents).Single(b => AutomationProperties.GetName(b) == "Show the settings of conversations").RaiseEvent(new(ButtonBase.ClickEvent));
        Assert.Same(page.Conversations, page.Category);
        window.Close();
    });

    [Fact]
    public void A_switch_stays_a_checkbox_that_says_On_or_Off() => OnWindowThread(async () =>
    {
        var (window, page, model) = await Settings();
        page.Choose(page.Limits);
        await Idle(window);
        // The letters of a category that isn't on screen do nothing.
        page.Choose(page.Look);
        await Idle(window);
        var untouched = model.ShowPace;
        AccessKeyManager.ProcessKey(PresentationSource.FromVisual(window), "W", false);
        Assert.Equal(untouched, model.ShowPace);
        page.Choose(page.Limits);
        await Idle(window);
        SettingLine Line(string text) => Inside<SettingLine>(page.Limits).Single(l => l.Text == text);
        string State(CheckBox box) => Inside<TextBlock>(box).Single(t => t.Name == "State").Text;
        var pace = Line("Sho_w the pace");
        var box = (CheckBox)pace.Content;
        Assert.Equal(("Show the pace", pace.Note), (AutomationProperties.GetName(box), AutomationProperties.GetHelpText(box)));
        // The letter of Alt goes to the checkbox itself.
        Assert.Same(box, Inside<Label>(pace).Single().Target);
        var was = model.ShowPace;
        Assert.Equal(was ? "On" : "Off", State(box));
        var peer = UIElementAutomationPeer.CreatePeerForElement(box);
        Assert.Equal(AutomationControlType.CheckBox, peer.GetAutomationControlType());
        ((IToggleProvider)peer.GetPattern(PatternInterface.Toggle)).Toggle();
        Assert.Equal((!was, was ? "Off" : "On"), (model.ShowPace, State(box)));
        // As a click on its name does.
        pace.Toggle();
        Assert.Equal((was, was ? "On" : "Off"), (model.ShowPace, State(box)));
        // As Alt+W does.
        AccessKeyManager.ProcessKey(PresentationSource.FromVisual(window), "W", false);
        Assert.Equal((!was, was ? "Off" : "On"), (model.ShowPace, State(box)));
        model.RefreshEvery = 0;
        var often = model.OpenOnesMoreOften;
        Line("Refresh o_pen accounts every 3 minutes").Toggle();
        Assert.Equal(often, model.OpenOnesMoreOften);
        // Headings and explanations are there for a screen reader.
        var heading = Inside<TextBlock>(page.Limits).First(t => t.Text == "How limits are shown");
        Assert.True(UIElementAutomationPeer.CreatePeerForElement(heading).IsControlElement());
        window.Close();
    });
}
