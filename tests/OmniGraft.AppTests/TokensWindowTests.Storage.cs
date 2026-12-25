using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed partial class TokensWindowTests
{
    [Fact]
    public void Storage_is_measured_only_while_it_is_looked_at() => OnWindowThread(async () =>
    {
        var (window, page, model) = await Settings();
        Assert.False(model.Storage.HasReport);
        page.Choose(page.Storage);
        for (var i = 0; !model.Storage.HasReport; i++) { Assert.True(i < 500); await Task.Delay(10); }
        await Idle(window);
        // Each bar says its value to a screen reader.
        var bars = Inside<ProgressBar>(page.StoragePart.AccountCard).ToList();
        Assert.Equal(model.Storage.ByAccount.Select(l => (l.Spoken, l.Share)), bars.Select(b => (AutomationProperties.GetName(b), b.Value)));
        window.Close();

        var slow = new MainModel(new DemoBackend { Measures = false });
        await slow.LoadAsync();
        page = new SettingsPage(slow);
        window = new PageWindow(page) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        page.Choose(page.Storage);
        await Idle(window);
        Assert.True(slow.Storage.IsMeasuring);
        page.Choose(page.Look);
        for (var i = 0; slow.Storage.IsMeasuring; i++) { Assert.True(i < 500); await Task.Delay(10); }
        window.Close();
    });

    [Fact]
    public void Nothing_in_storage_is_deleted_without_a_yes() => OnWindowThread(async () =>
    {
        var (window, page, model) = await Settings();
        page.Choose(page.Storage);
        for (var i = 0; !model.Storage.CanClean; i++) { Assert.True(i < 500); await Task.Delay(10); }
        await Idle(window);
        var (box, answer, asked) = (page.StoragePart, false, new List<string>());
        box.Ask = lines => { asked.Add($"{lines.Count(l => l.Chosen)} of {lines.Count}"); return answer; };
        box.Confirm = text => { asked.Add(text); return answer; };
        var before = model.Storage.Total;
        Button DeleteLeft() => Inside<Button>(box.LeftCard).First(b => AutomationProperties.GetName(b).StartsWith("Delete the folder"));
        async Task Both()
        {
            var count = asked.Count;
            Press(box.CleanButton);
            for (var i = 0; asked.Count == count || model.Storage.CleanState == "Deleting caches…"; i++) { Assert.True(i < 500); await Task.Delay(10); }
            await Idle(window);
            Press(DeleteLeft());
            // After a no, time enough to delete it all the same.
            if (answer) await Until(window, () => model.Storage.Left.Count == 1); else await Task.Delay(100);
            await Idle(window);
        }
        await Both();
        Assert.Equal((before, 2), (model.Storage.Total, model.Storage.Left.Count));
        Assert.Equal("5 of 8", asked[0]);
        Assert.Contains("old-client", asked[1]);
        Assert.Contains("sign-in is still in it", asked[1]);
        answer = true;
        await Both();
        Assert.NotEqual(before, model.Storage.Total);
        Assert.Contains("deleted.", model.Storage.CleanState);
        Assert.Equal("trial", Assert.Single(model.Storage.Left).Left.Name);
        window.Close();
    });

    [Fact]
    public void The_keyboard_reaches_everything_in_storage() => OnWindowThread(async () =>
    {
        var (window, page, model) = await Settings();
        page.Choose(page.Storage);
        for (var i = 0; !model.Storage.CanClean; i++) { Assert.True(i < 500); await Task.Delay(10); }
        await Idle(window);
        page.TakeKeyboard();
        await Idle(window);
        var passed = new List<string>();
        for (var i = 0; i < 8; i++)
        {
            var at = (FrameworkElement)System.Windows.Input.FocusManager.GetFocusedElement(window);
            passed.Add(AutomationProperties.GetName(at));
            at.MoveFocus(new(System.Windows.Input.FocusNavigationDirection.Next));
        }
        Assert.Equal(["Storage", "Measure the space again", "Choose the caches to delete", "Open the folder “old-client” of a removed Claude account", "Delete the folder “old-client” of a removed Claude account",
            "Open the folder “trial” of a removed ChatGPT account", "Delete the folder “trial” of a removed ChatGPT account", "Show OmniGraft’s own files by kind"], passed);
        window.Close();
    });

    /// Work that goes on until the test has looked, as real deleting takes a while.
    private sealed class SlowBackend : DemoBackend, IBackend
    {
        public bool Refuses { get; set; }
        public SemaphoreSlim Seen { get; } = new(0);
        CleanResult IBackend.DeleteCaches(Account account) { Seen.Wait(TimeSpan.FromSeconds(20)); return DeleteCaches(account); }
        void IBackend.RecycleLeft(string folder) { Seen.Wait(TimeSpan.FromSeconds(20)); if (Refuses) throw new GraftException("In use."); RecycleLeft(folder); }
    }

    [Fact]
    public void The_keyboard_in_storage_stays_where_the_work_was() => OnWindowThread(async () =>
    {
        var backend = new SlowBackend();
        var model = new MainModel(backend);
        await model.LoadAsync();
        var page = new SettingsPage(model);
        var window = new PageWindow(page) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        window.Activate();
        page.Choose(page.Storage);
        for (var i = 0; !model.Storage.CanClean; i++) { Assert.True(i < 500); await Task.Delay(10); }
        await Idle(window);
        var box = page.StoragePart;
        (box.Ask, box.Confirm) = (lines => { foreach (var line in lines.Skip(1)) line.Chosen = false; return true; }, _ => true);
        string Held() => System.Windows.Input.FocusManager.GetFocusedElement(window) is FrameworkElement { IsEnabled: true } at ? AutomationProperties.GetName(at) : "";
        async Task<string> After(string name)
        {
            var button = Inside<Button>(box).First(b => AutomationProperties.GetName(b) == name);
            AppPage.GiveKeyboard(button);
            await Idle(window);
            Press(button);
            await Idle(window);
            Assert.False(button.IsEnabled);
            backend.Seen.Release();
            for (var i = 0; !model.Storage.CanMeasure; i++) { Assert.True(i < 500); await Task.Delay(10); }
            await Idle(window);
            return Held();
        }
        const string choose = "Choose the caches to delete", delete = "Delete the folder “old-client” of a removed Claude account";
        Assert.Equal(choose, await After(choose));
        backend.Refuses = true;
        Assert.Equal(delete, await After(delete));
        backend.Refuses = false;
        Assert.Equal("Open the folder “trial” of a removed ChatGPT account", await After(delete));
        Assert.Equal("Measure the space again", await After("Delete the folder “trial” of a removed ChatGPT account"));
        window.Close();
    });

    [Fact]
    public void The_question_about_caches_starts_at_Cancel_and_counts_what_is_chosen() => OnWindowThread(async () =>
    {
        var lines = DemoBackend.CacheLines(new DemoBackend().Accounts());
        var dialog = new CachesDialog(CachesDialog.Caches, lines) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
        dialog.Show();
        await Idle(dialog);
        Assert.True(dialog.Cancel.IsDefault && dialog.Cancel.IsCancel && dialog.Cancel.IsFocused);
        var boxes = Inside<CheckBox>(dialog.List).ToList();
        Assert.Equal(lines.Select(l => (l.CanChoose, l.CanChoose)), boxes.Select(b => (b.IsEnabled, b.IsChecked == true)));
        Assert.Equal($"Delete {StorageModel.Size(lines.Where(l => l.CanChoose).Sum(l => l.Space.CanFree))}", dialog.Accept.Content);
        foreach (var box in boxes) box.IsChecked = false;
        Assert.Equal((false, "Delete"), (dialog.Accept.IsEnabled, dialog.Accept.Content));
        dialog.Close();
    });
}
