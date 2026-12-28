using OmniGraft.App;
using OmniGraft.Core;
using Xunit;
using static OmniGraft.AppTests.TokensWindowTests;

namespace OmniGraft.AppTests;

/// Continuing a conversation in another app names an account and a folder.
public sealed partial class HiddenNamesTests
{
    [Fact]
    public void Handing_over_shows_no_name_and_is_covered_only_while_it_works() => OnWindowThread(async () =>
    {
        var backend = Planted();
        backend.Reading = _ => new([ChatModelTests.Step(0, StepKind.Prompt, "Hello")], false);
        var (model, window) = await OpenFrame(backend, before: HiddenNames.Follow);
        var chat = ChatModelTests.Made with { Folder = $@"C:\work\{Name}" };
        async Task<(HandOverDialog, HandOverModel)> Open()
        {
            var reader = model.Conversation(chat, "", null);
            await reader.ReadAsync();
            var over = reader.HandOver();
            var dialog = Placed(new HandOverDialog(window, over, _ => { }));
            await Until(dialog, () => over.Targets.Count > 0 && over.Message.Length > 0);
            return (dialog, over);
        }
        var (shown, its) = await Open();
        Assert.Contains(its.Targets, t => t.Name.Contains(Name));
        Assert.Contains(Name, its.FolderText);
        model.HideNames = true;
        Assert.False(shown.IsVisible);

        var (dialog, over) = await Open();
        AssertHidden(dialog, "hand over");
        over.Target = over.Targets.First(t => !t.Account.IsDefault);
        await over.Looking;
        backend.TerminalProblem = new GraftException($"“{Name}” can’t be opened.");
        await dialog.GoAsync();
        Assert.StartsWith("The record is saved and the message is copied, but no terminal was opened.", over.Answer);
        AssertHidden(dialog, "hand over, answered");

        // What came of it would be said to nobody.
        model.HideNames = false;
        backend.OpeningTerminal = () => window.Dispatcher.Invoke(() => model.HideNames = true);
        await dialog.GoAsync();
        Assert.True(Covered.Is(dialog));
        model.HideNames = false;
        Assert.Contains("no terminal was opened", dialog.AnswerText.Text);
        dialog.Close();
        window.Close();
    });

    /// Windows closes a dialog with its owner without asking it, so the conversation under it has to stay too.
    [Fact]
    public void A_hand_over_at_work_keeps_the_conversation_under_it() => OnWindowThread(async () =>
    {
        var backend = Planted();
        backend.Reading = _ => new([ChatModelTests.Step(0, StepKind.Prompt, "Hello")], false);
        var (model, window) = await OpenFrame(backend, before: HiddenNames.Follow);
        var page = (ChatsPage)window.Go(Place.Conversations);
        await Until(window, () => ((ChatsModel)page.DataContext).Rows.Count == 4);
        page.OpenChat(backend.Conversations["default"].Chats[0], "", null);
        await Until(window, () => ((ChatModel)window.Readers.Single().DataContext).Rows.Count > 0);
        var reader = window.Readers.Single();
        var over = ((ChatModel)reader.DataContext).HandOver();
        var dialog = Placed(new HandOverDialog(reader, over, _ => { }));
        await Until(dialog, () => over.Targets.Count > 0 && over.Message.Length > 0);
        over.Target = over.Targets[0];
        await over.Looking;
        backend.TerminalProblem = new GraftException("It can’t be opened.");
        backend.OpeningTerminal = () => window.Dispatcher.Invoke(() => model.HideNames = true);
        await dialog.GoAsync();
        Assert.Equal((true, true, true), (dialog.IsVisible, Covered.Is(dialog), Covered.Is(reader)));
        model.HideNames = false;
        Assert.Equal((false, false), (Covered.Is(dialog), Covered.Is(reader)));
        Assert.Contains("no terminal was opened", dialog.AnswerText.Text);

        // Nothing is lost now, so both go.
        model.HideNames = true;
        Assert.False(dialog.IsVisible);
        Assert.Empty(window.Readers);
        window.Close();
    });
}
