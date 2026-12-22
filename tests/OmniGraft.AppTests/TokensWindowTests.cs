using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// <summary>What only the real window can show: its boxes and what fits in it.</summary>
public sealed class TokensWindowTests
{
    private static IEnumerable<T> Inside<T>(DependencyObject parent) where T : DependencyObject =>
        Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(parent)).Select(i => VisualTreeHelper.GetChild(parent, i))
            .SelectMany(c => c is T found ? Inside<T>(c).Prepend(found) : Inside<T>(c));

    /// On a thread with windows, which xUnit doesn't have.
    private static void OnWindowThread(Func<Task> action)
    {
        Exception? problem = null;
        var thread = new Thread(() =>
        {
            Dispatcher.CurrentDispatcher.BeginInvoke(async () =>
            {
                try { await action(); }
                catch (Exception e) { problem = e; }
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromMinutes(1)));
        if (problem is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(problem);
    }

    [Fact]
    public void The_filter_keeps_its_choice_and_every_name_fits_a_narrow_window() => OnWindowThread(async () =>
    {
        var backend = new DemoBackend();
        var all = backend.Accounts().ToList();
        var model = new TokensModel(backend, () => all, () => DateTimeOffset.Now, default);
        var window = new TokensWindow(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
        window.Show();
        async Task Settle()
        {
            while (!model.CanCount) await Task.Delay(20);
            await Task.Delay(300);
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        }
        await Settle();
        var box = Inside<ComboBox>(window).Single(b => b.DisplayMemberPath == "Value");
        Assert.Equal("", box.SelectedValue);
        var work = all.First(a => a.Provider == Provider.Claude && !a.IsDefault);
        box.SelectedValue = $"{work.Provider}/{work.DataDir}";
        all[all.IndexOf(work)] = work with { Name = "renamed" };
        await model.CountAsync();
        await Settle();
        Assert.Equal($"{work.Provider}/{work.DataDir}", box.SelectedValue);
        Assert.Equal("Claude: renamed", ((KeyValuePair<string, string>)box.SelectedItem).Value);
        all.RemoveAll(a => a.DataDir == work.DataDir);
        await model.CountAsync();
        await Settle();
        Assert.Equal("", box.SelectedValue);

        window.MinWidth = 0;
        window.Width = 304; // Half of a small screen at the largest text size.
        await Settle();
        foreach (var text in Inside<TextBlock>(window).Where(t => t.IsVisible && t.Text.Length > 0))
        {
            var needs = new TextBlock { Text = text.Text, FontSize = text.FontSize, FontWeight = text.FontWeight, FontFamily = text.FontFamily };
            needs.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            if (text.TextWrapping == TextWrapping.NoWrap) Assert.True(text.ActualWidth + 1 >= needs.DesiredSize.Width, $"“{text.Text}” is cut off");
        }
        window.Close();
    });
}
