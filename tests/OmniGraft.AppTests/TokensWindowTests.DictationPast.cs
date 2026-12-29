using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed partial class TokensWindowTests
{
    [Fact]
    public void Past_dictations_are_copied_and_deleted_from_their_list() => OnWindowThread(async () =>
    {
        var desk = new FakeDesk();
        var folder = Directory.CreateTempSubdirectory("og-speech-").FullName;
        var made = new Dictation(new() { KeepPast = true }, () => { }) { IsSupported = () => true, Past = new DemoDictations(), Now = () => new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero) };
        made.Start(desk, new FakeMicrophone(), new FakeRecogniser(), new(folder) { Metered = () => false });
        await made.Tidied;
        var dialog = new DictationsDialog(made) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
        dialog.Show();
        await dialog.Ready;
        await Idle(dialog);
        var past = (DictationsModel)dialog.DataContext;
        Assert.Equal((4, "Today", 0), (past.Rows.Count, past.Rows[0].Heading, dialog.List.SelectedIndex));
        Assert.Equal(("65", "33 s", "119"), (dialog.WordCount.Text, dialog.TimeSpoken.Text, dialog.Speed.Text));
        void Click(Button button) => button.RaiseEvent(new(ButtonBase.ClickEvent));
        Click(dialog.CopyButton);
        Assert.Equal((past.Rows[0].Text, "Copied."), (desk.Clipboard, dialog.Answer.Text));
        var asked = new List<string>();
        dialog.Confirm = q => { asked.Add(q); return asked.Count > 1; };
        Click(dialog.DeleteButton);
        await Idle(dialog);
        Assert.Equal(4, past.Rows.Count);
        var second = past.Rows[1].Text;
        Click(dialog.DeleteButton);
        for (var i = 0; i < 100 && past.Answer != "Deleted."; i++) await Task.Delay(20);
        // The next one takes its place.
        Assert.Equal((3, second, "Deleted."), (past.Rows.Count, past.Chosen!.Text, past.Answer));
        // One that comes while the question is open wasn't asked about.
        var late = new PastDictation(Guid.NewGuid(), made.Now(), "Late.", 1);
        dialog.Confirm = q => { asked.Add(q); made.Past.Add(late, made.Now(), 30); return true; };
        past.Answer = "";
        Click(dialog.AllButton);
        for (var i = 0; i < 100 && past.Answer != "Deleted."; i++) await Task.Delay(20);
        Assert.StartsWith("Delete all 3 dictations from this list?", asked[^1]);
        Assert.Equal("Late.", Assert.Single(past.Rows).Text);
        dialog.Confirm = _ => true;
        past.Answer = "";
        Click(dialog.AllButton);
        for (var i = 0; i < 100 && past.Answer != "Deleted."; i++) await Task.Delay(20);
        await Idle(dialog);
        Assert.Equal((false, "No dictations yet", false), (past.HasRows, dialog.EmptyTitle.Text, dialog.AllButton.IsEnabled));
        dialog.Close();
        made.Dispose();
        Directory.Delete(folder, true);
    });
}
