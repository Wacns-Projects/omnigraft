using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using OmniGraft.App;
using Xunit;

namespace OmniGraft.AppTests;

/// Choosing several accounts in the list.
public sealed partial class TokensWindowTests
{
    private static SeveralLine LineOf(AccountsPage page, string label) => (SeveralLine)page.SeveralPane.Buttons.Single(b => ((SeveralLine)b.DataContext).Action.Label == label).DataContext;
    private static string[] Names(IEnumerable<AccountRow> rows) => [.. rows.Select(r => r.FullName)];

    [Fact]
    public void Several_are_ticked_over_all_apps_and_what_can_be_done_says_with_how_many() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        var (page, all) = (window.Accounts, model.Groups.SelectMany(g => g.Listed).ToList());
        Assert.DoesNotContain(Inside<CheckBox>(page.Scroller), b => b.IsVisible);
        // The one whose details are open is the first of them.
        page.Choose(all[1]);
        page.Pick(all[^1]);
        await Settle(window);
        Assert.Equal([all[1], all[^1]], page.Picked);
        Assert.Equal((null, false, true, true), (page.Chosen, page.Pane.IsVisible, page.SeveralPane.IsVisible, page.SeveralButton.IsChecked));
        Assert.False(all[1].IsChosen);
        Assert.Equal("2 accounts chosen", page.SeveralPane.Heading.Text);
        Assert.Equal(("1 of 2", "Close, 1 account of 2"), (LineOf(page, "Close…").Count, LineOf(page, "Close…").Spoken));
        Assert.Equal("", LineOf(page, "Refresh usage").Count);
        Assert.Equal([all[1]], LineOf(page, "Close…").Rows);
        // From the last one ticked, and shorter again from there.
        page.PickTo(all[3]);
        Assert.Equal([all[1], .. all[3..]], page.Picked);
        page.PickTo(all[^2]);
        Assert.Equal([all[1], .. all[^2..]], page.Picked);
        // A tick is taken away by the box, and the box shows what came of it.
        var box = Inside<CheckBox>(page.Scroller).Single(b => b.DataContext == all[1]);
        Assert.Equal(("Choose " + all[1].FullName, true), (AutomationProperties.GetName(box), box.IsChecked));
        box.RaiseEvent(new(ButtonBase.ClickEvent));
        Assert.Equal((false, false), (all[1].IsPicked, box.IsChecked));
        // Of all that are open, those that can be closed here.
        foreach (var row in page.Picked) page.Pick(row);
        await Settle(window);
        Assert.Equal(("1 of 3", 3), (LineOf(page, "Close…").Count, all.Count(r => r.IsOpen == true)));
        // Details of one account end it.
        page.Choose(all[0]);
        await Settle(window);
        Assert.Equal((false, 0, true), (page.IsPicking, model.AllRows.Count(r => r.IsPicked), page.Pane.IsVisible));
        window.Close();
    });

    [Fact]
    public void What_the_list_leaves_out_is_not_chosen_any_more() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        var page = window.Accounts;
        ApplicationCommands.SelectAll.Execute(null, page);
        Assert.Equal(model.Rows.Count(), page.Picked.Count);
        model.Search = "studio";
        await Settle(window);
        Assert.Equal(["studio"], page.Picked.Select(r => r.Name));
        model.Search = "";
        await Settle(window);
        Assert.Equal(1, model.AllRows.Count(r => r.IsPicked));
        // In the search, the same keys choose its text.
        page.FilterButton.IsChecked = true;
        await Settle(window);
        page.SearchBox.Text = "abc";
        page.SearchBox.Focus();
        page.StopPicking();
        ApplicationCommands.SelectAll.Execute(null, page.SearchBox);
        Assert.Equal((3, false), (page.SearchBox.SelectionLength, page.IsPicking));
        window.Close();
    });

    [Fact]
    public void Escape_ends_it_and_where_the_list_is_covered_goes_back_to_it_first() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        await Widen(window, 400);
        var page = window.Accounts;
        page.Pick(model.Rows.First());
        await Settle(window);
        // The list has to stay in sight for the next one.
        Assert.Equal((true, true, false), (page.Body.IsVisible, page.PickBar.IsVisible, page.SeveralPane.IsVisible));
        Assert.Equal("1 account chosen", page.PickCount.Text);
        // One line there. The reasons are where the actions are.
        await model.Several.RefreshAsync(page.Picked);
        await model.Several.RefreshAsync(page.Picked);
        Assert.Equal("Refreshed 0 of 1 account. See Actions.", page.PickAnswer.Text);
        page.ActionsButton.RaiseEvent(new(ButtonBase.ClickEvent));
        await Settle(window);
        Assert.Equal((false, true), (page.Body.IsVisible, page.SeveralPane.IsVisible));
        Assert.True(IsIn(page.SeveralPane, HeldIn(window)));
        await Type(window, Key.Escape);
        Assert.Equal((true, true, 1), (page.IsPicking, page.Body.IsVisible, page.Picked.Count));
        Assert.Same(page.ActionsButton, HeldIn(window));
        await Type(window, Key.Escape);
        Assert.Equal((false, 0), (page.IsPicking, page.Picked.Count));
        Assert.Same(page.SeveralButton, HeldIn(window));
        await Widen(window, 1000);
        page.Pick(model.Rows.First());
        await Settle(window);
        Assert.Equal((true, false, true), (page.Body.IsVisible, page.PickBar.IsVisible, page.SeveralPane.IsVisible));
        window.Close();
    });

    [Fact]
    public void Work_goes_on_with_those_from_the_beginning_and_the_keyboard_comes_back() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var (model, window) = await OpenFrame(backend);
        var (page, work, other) = (window.Accounts, model.Rows.Single(r => r.Name == "work"), model.Rows.Single(r => r.Name == "new"));
        page.Pick(work);
        await Settle(window);
        var goes = new TaskCompletionSource();
        backend.Launching = a => { goes.Task.Wait(); backend.Open.Add(a.Name); };
        var button = page.SeveralPane.Buttons.Single(b => ((SeveralLine)b.DataContext).Action.Label == "Open");
        button.Focus();
        button.RaiseEvent(new(ButtonBase.ClickEvent));
        await Settle(window);
        Assert.False(model.Several.IsIdle);
        Assert.All(page.SeveralPane.Buttons, b => Assert.Equal(((SeveralLine)b.DataContext).Action.OnlyChooses, b.IsEnabled));
        page.Pick(other);
        page.Pick(work);
        goes.SetResult();
        await Until(window, () => model.Several.IsIdle);
        await Settle(window);
        Assert.Equal(["work"], backend.Open);
        Assert.Equal([other], page.Picked);
        Assert.NotNull(page.SeveralPane.Saying("Opened 1 account."));
        Assert.True(IsIn(page.SeveralPane, HeldIn(window)));
        Assert.Equal("Open", ((SeveralLine)((FrameworkElement)HeldIn(window)!).DataContext).Action.Label);
        // Another choice makes it old.
        page.Pick(work);
        Assert.Equal("", model.Several.Newest);
        window.Close();
    });

    [Fact]
    public void Ctrl_and_Shift_choose_several_with_the_mouse_and_the_keyboard() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(Four(), 1180, 1600);
        var (page, all) = (window.Accounts, model.Groups.SelectMany(g => g.Listed).ToList());
        void With(bool ctrl, bool shift, Action does)
        {
            var keys = new byte[256];
            if (ctrl) keys[0x11] = keys[0xA2] = 0x80;
            if (shift) keys[0x10] = keys[0xA0] = 0x80;
            SetKeyboardState(keys);
            try { does(); }
            finally { SetKeyboardState(new byte[256]); }
        }
        void Click(AccountRow row) { MouseButtonOn(NameIn(window, row), down: true); MouseButtonOn(NameIn(window, row), down: false); }
        void Tap(Key key)
        {
            var on = (UIElement)HeldIn(window)!;
            foreach (var half in new[] { Keyboard.PreviewKeyDownEvent, Keyboard.KeyDownEvent })
            {
                var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, key) { RoutedEvent = half };
                on.RaiseEvent(e);
                if (e.Handled) return;
            }
        }
        // As before: one click, one account.
        Click(all[1]);
        Assert.Equal((all[1], false), (page.Chosen, page.IsPicking));
        With(ctrl: true, shift: false, () => Click(all[3]));
        Assert.Equal([all[1], all[3]], page.Picked);
        // A plain click ticks as well now, and takes the tick away again.
        Click(all[0]);
        Click(all[0]);
        Assert.Equal([all[1], all[3]], page.Picked);
        With(ctrl: false, shift: true, () => Click(all[2]));
        Assert.Equal(all[..4], page.Picked);
        page.StopPicking();
        await Settle(window);

        DetailsOf(window, all[1]).Focus();
        With(ctrl: true, shift: false, () => Tap(Key.Space));
        Assert.Equal([all[1]], page.Picked);
        With(ctrl: false, shift: true, () => Tap(Key.Down));
        With(ctrl: false, shift: true, () => Tap(Key.Down));
        Assert.Equal(all[1..4], page.Picked);
        Assert.Same(all[3], ((FrameworkElement)HeldIn(window)!).DataContext);
        With(ctrl: false, shift: true, () => Tap(Key.Up));
        Assert.Equal(all[1..3], page.Picked);
        window.Close();
    });

    [Fact]
    public void The_dialog_for_several_changes_only_what_was_touched() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { Tags = { ["work"] = ("Client", "Berlin") } };
        var (model, window) = await OpenFrame(backend);
        List<AccountRow> rows = [model.Rows.Single(r => r.Name == "work"), model.Rows.Single(r => r.Name == "new")];
        SeveralDialog Open() { var its = new SeveralDialog(null, model, rows) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual }; its.Show(); return its; }
        var first = Open();
        Press(first.Accept);
        Assert.Equal((true, ""), (model.Several.IsIdle, model.Several.Newest));
        var dialog = Open();
        await Settle(dialog);
        var goes = dialog.Theirs.Items.Cast<TagToRemove>().ToList();
        Assert.Equal(["Berlin", "Client"], goes.Select(t => t.Tag));
        Assert.Equal("Take away the tag Berlin, which 1 of 2 have", goes[0].Spoken);
        goes[0].Goes = true;
        dialog.TagsBox.Text = "Urgent";
        Press(dialog.Accept);
        await Until(window, () => model.Several.IsIdle && model.Several.Newest.Length > 0);
        Assert.Equal("Changed 2 accounts.", model.Several.AnswerIn(SeveralWork.Account));
        Assert.Equal(["Client", "Urgent"], rows[0].Account.Tags);
        Assert.Equal(["Urgent"], rows[1].Account.Tags);
        Assert.All(rows, r => Assert.Null(r.Account.Colour));
        window.Close();
    });

    [Fact]
    public void The_button_that_closes_the_actions_says_what_it_does_at_every_width() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        await Widen(window, 700);
        var page = window.Accounts;
        (string, object) Says() => (AutomationProperties.GetName(page.SeveralPane.LeaveButton), page.SeveralPane.LeaveButton.ToolTip);
        page.Pick(model.Rows.First());
        await Settle(window);
        page.ActionsButton.RaiseEvent(new(ButtonBase.ClickEvent));
        Assert.Equal(("Back to the list", "Back to the list (Esc)"), Says());
        await Widen(window, 1000);
        Assert.Equal(("Stop choosing several", "Stop choosing several (Esc)"), Says());
        await Widen(window, 700);
        Assert.Equal(("Back to the list", "Back to the list (Esc)"), Says());
        window.Close();
    });

    [Fact]
    public void The_keyboard_has_a_place_when_only_one_account_is_left() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(new FakeBackend { ChatGpts = { ["one"] = null } });
        var page = window.Accounts;
        page.Pick(model.Rows.First());
        await Settle(window);
        page.SeveralPane.LeaveButton.Focus();
        model.Show(OmniGraft.Core.Provider.Claude, false);
        await Settle(window);
        Assert.Single(model.Rows);
        Assert.Equal((false, false), (page.CanPick, page.IsPicking));
        Assert.Same(page.AddButton, HeldIn(window));
        window.Close();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_account_moved_from_its_box_keeps_the_keyboard_there(bool cards) => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(Four(), 1180, 1600);
        if (cards) model.Layout = Layout.Cards;
        await Settle(window);
        var (page, row) = (window.Accounts, model.Rows.Single(r => r.Name == "three"));
        page.Pick(row);
        await Settle(window);
        CheckBox Box() => Inside<CheckBox>(page.Scroller).Single(b => b.DataContext == row);
        Box().Focus();
        Assert.Same(Box(), HeldIn(window));
        await page.MoveHeldAsync(up: true);
        await Settle(window);
        Assert.Equal("one,three,two,four", OrderIn(model));
        Assert.Same(Box(), HeldIn(window));
        await page.MoveHeldAsync(up: false);
        await page.MoveHeldAsync(up: false);
        await Settle(window);
        Assert.Equal("one,two,four,three", OrderIn(model));
        Assert.Same(Box(), HeldIn(window));
        window.Close();
    });
}
