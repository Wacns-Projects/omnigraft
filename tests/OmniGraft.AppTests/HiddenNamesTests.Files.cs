using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed partial class HiddenNamesTests
{
    [Fact]
    public void In_the_files_of_a_conversation_names_are_hidden_and_shown_elsewhere_only_after_a_question() => TokensWindowTests.OnWindowThread(async () =>
    {
        Hiding(Made(Provider.Claude, "zebra"));
        var backend = new FakeBackend();
        var files = new[] { @"C:\work\shop\zebra.txt", @"C:\Users\you\zebra-notes\a.txt", @"C:\work\shop\plain.txt" }.Select(f => new MadeFile(f, AppTests.Now)).ToList();
        var model = new MadeFilesModel(backend, "Title", files, @"C:\work\shop", false, () => AppTests.Now);
        foreach (var row in model.Rows) Assert.DoesNotContain("zebra", $"{row.Name}|{row.Heading}|{row.Path}|{row.Spoken}|{row.Why}", StringComparison.OrdinalIgnoreCase);
        var (asked, answer) = (0, false);
        HiddenNames.Confirm = (_, _) => { asked++; return answer; };
        var window = new MadeFilesWindow(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
        window.Show();
        await TokensWindowTests.Until(window, () => model.Status.StartsWith("3 files"));
        model.Selected = model.Rows.Single(r => r.File.Name == "zebra.txt");
        void Click() => ((Button)window.FindName("ShowButton")).RaiseEvent(new(ButtonBase.ClickEvent));
        Click();
        await TokensWindowTests.Until(window, () => asked == 1);
        await window.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        Assert.Equal((1, 0), (asked, backend.MadeAsked.Count));
        answer = true;
        Click();
        await TokensWindowTests.Until(window, () => model.Said.Length > 0);
        // No name is in this one.
        model.Selected = model.Rows.Single(r => r.File.Name == "plain.txt");
        Click();
        await TokensWindowTests.Until(window, () => model.Said.Length > 0);
        Assert.Equal((2, "show zebra.txt|show plain.txt"), (asked, string.Join("|", backend.MadeAsked)));
        // Its own path has none, but the link in it leads to one, which only a look can tell.
        (answer, backend.LookingAtMade) = (false, (f, _) => new(MadeState.Same, Real: @"D:\zebra\" + f.Name));
        Click();
        await TokensWindowTests.Until(window, () => asked == 3);
        await window.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        Assert.Equal((2, ""), (backend.MadeAsked.Count, model.Said));
        window.Close();
    });
}
