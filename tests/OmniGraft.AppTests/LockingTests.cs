using System.Windows;
using System.Windows.Controls;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed class LockingTests
{
    private sealed class FakeHello : IHello
    {
        public bool Says { get; set; } = true;
        public Task<bool> IsThereAsync() => Task.FromResult(true);
        public Task<bool> AskAsync(nint window, string why) => Task.FromResult(Says);
    }

    private static Window Open(string title)
    {
        var window = new Window { Title = title, Content = new TextBox { Text = "typed" }, Left = -20_000, Top = 0, Width = 400, Height = 300, ShowInTaskbar = false, ShowActivated = false };
        window.Show();
        return window;
    }

    [Fact]
    public void Every_window_is_covered_until_the_password_is_right() => TokensWindowTests.OnWindowThread(async () =>
    {
        var its = new List<Window>();
        var locking = new Locking(new FakeBackend(), new(() => its, its.Contains));
        locking.Save(AppLock.None.WithPassword("right one") with { Minutes = 5 });
        var first = Open("Secret title");
        its.Add(first);
        locking.LookAtTime(locking.LastUse.AddMinutes(4));
        Assert.False(locking.IsLocked);
        locking.LookAtTime(locking.LastUse.AddMinutes(5));
        Assert.True(locking.IsLocked && Locking.Covers(first));
        Assert.Equal(("OmniGraft", false), (first.Title, first.Content is TextBox));
        // One that opens meanwhile too.
        var later = new Window { Title = "Later", Content = new TextBox(), Left = -20_000, Top = 0, Width = 300, Height = 200, ShowInTaskbar = false, ShowActivated = false };
        its.Add(later);
        later.Show();
        await later.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        Assert.False(later.Content is TextBox);
        Assert.NotNull(await locking.UnlockAsync("wrong"));
        Assert.True(locking.IsLocked);
        locking.Lifted(() => Assert.True(first.Content is TextBox));
        Assert.False(first.Content is TextBox);
        Assert.Null(await locking.UnlockAsync("right one"));
        Assert.Equal(("Secret title", "typed", "Later"), (first.Title, ((TextBox)first.Content).Text, later.Title));
        first.Close();
        later.Close();
    });

    [Fact]
    public void Windows_Hello_is_tried_before_it_counts() => TokensWindowTests.OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var model = new MainModel(backend, () => AppTests.Now);
        var hello = new FakeHello { Says = false };
        model.Lock.Hello = hello;
        var box = new LockBox { DataContext = model };
        await box.LookAsync();
        await box.SetHelloAsync(true);
        Assert.Equal((false, false), (backend.SavedLock.IsOn, box.HelloSwitch.IsChecked == true));
        hello.Says = true;
        await box.SetHelloAsync(true);
        Assert.True(backend.SavedLock.Hello && box.TimeLine.IsEnabled);
        box.PasswordText.Password = "abc";
        await box.SetPasswordAsync();
        Assert.False(backend.SavedLock.HasPassword);
        box.PasswordText.Password = "abcd";
        await box.SetPasswordAsync();
        Assert.True(backend.SavedLock.Fits("abcd") && backend.SavedLock.Hello);
        Assert.Equal((Visibility.Visible, ""), (box.RemoveButton.Visibility, box.PasswordText.Password));
    });
}
