using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// In the same class as the other windows, as they all set the text size.
public sealed partial class TokensWindowTests
{
    [Fact]
    public void Each_topic_searches_for_itself() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { Past = new([new(@"C:\made-up\shop", 3, AppTests.Now, [new("invoice", 2)]), new("", 1, AppTests.Now, [])], 1) };
        var searched = new List<string>();
        var window = new PastMapWindow(new PastMapModel(backend, () => Task.FromResult(new AllChats([], 0, () => "")), default)) { Search = searched.Add, Left = -20_000, Top = 0, WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, ShowActivated = false };
        window.Show();
        for (var i = 0; i < 100 && window.List.Items.Count < 2; i++) await Task.Delay(20);
        window.UpdateLayout();
        var rows = window.List.Items.Cast<PastProjectRow>().ToList();
        Assert.Equal(["shop", "Without a folder"], rows.Select(r => r.Name));
        Assert.Contains("1 conversation couldn’t be read", window.StatusText.Text);
        var topic = Assert.Single(Inside<Button>(window.List));
        topic.RaiseEvent(new(ButtonBase.ClickEvent));
        Assert.Equal(["invoice"], searched);
        window.Close();
    });
}
