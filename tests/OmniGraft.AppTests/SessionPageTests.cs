using System.IO;
using System.Windows.Controls;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;
using static OmniGraft.AppTests.TokensWindowTests;

namespace OmniGraft.AppTests;

/// <summary>What the page of conversations offers for Kimi and Grok, and what it says first.</summary>
public sealed class SessionPageTests
{
    private const string AnId = "00000000-0000-4000-8000-00000000000";

    private static Chat Made(Account of, int id) => ChatsModelTests.Made(of, (of.Provider == Provider.Kimi ? "session_" : "") + AnId + id, $"Fix {id}", id) is var chat ? of.Provider switch
    {
        Provider.Claude => chat with { File = Path.Combine(of.HomeDir!, "projects", "p", chat.Id + ".jsonl") },
        Provider.ChatGpt => chat with { File = Path.Combine(of.HomeDir!, "sessions", chat.Id + ".jsonl") },
        Provider.Kimi => chat with { File = Path.Combine(of.HomeDir!, "sessions", "p", chat.Id, "agents", "main", "wire.jsonl") },
        _ => chat with { File = Path.Combine(of.HomeDir!, "sessions", "p", chat.Id, "updates.jsonl") },
    } : throw new InvalidOperationException();

    [Fact]
    public void Kimi_and_Grok_conversations_are_deleted_and_copied_like_the_others() => OnWindowThread(async () =>
    {
        var none = Path.Combine(Path.GetTempPath(), "og-none");
        Account Of(Provider app, string name) => new() { Provider = app, Name = name, HomeDir = Path.Combine(none, name), DataDir = Path.Combine(none, name + "-data") };
        var (kimi, moon, grok, claude, codex) = (Of(Provider.Kimi, "kimi"), Of(Provider.Kimi, "moon"), Of(Provider.Grok, "grok"), Of(Provider.Claude, "claude"), Of(Provider.ChatGpt, "codex"));
        var backend = new FakeBackend();
        backend.Conversations["Kimi: kimi"] = new([Made(kimi, 1)]);
        backend.Conversations["Grok: grok"] = new([Made(grok, 2)]);
        backend.Conversations["claude"] = new([Made(claude, 3), Made(codex, 4)]);
        var model = new ChatsModel(backend, () => [kimi, moon, grok, Of(Provider.Grok, "side"), claude, codex], () => AppTests.Now, CancellationToken.None) { Pause = TimeSpan.FromMilliseconds(20) };
        var page = new ChatsPage(model);
        await model.LoadAsync();
        ChatRow Row(int id) => model.Rows.Single(r => r.Title == $"Fix {id}");
        string[] Labels(params int[] ids) => [.. page.Actions([.. ids.Select(Row)]).Select(a => a.Label)];
        Assert.Superset(new HashSet<string> { "_Copy to another account", "_Delete…" }, Labels(1).ToHashSet());
        Assert.Contains("_Delete…", Labels(2));
        Assert.DoesNotContain("_Copy to another account", Labels(2));
        foreach (var id in new[] { 1, 2 }) Assert.DoesNotContain(Labels(id), l => l.Contains("another PC") || l.Contains("Keep"));

        var asked = "";
        page.Confirm = (_, text) => { asked = text; return false; };
        async Task<string> Asked(params int[] ids) { await page.DeleteAsync([.. ids.Select(i => Row(i).Chat)]); return asked; }
        Assert.Equal("Delete “Fix 1”?\n\nIt goes from Kimi, with its helper agents. Show > Deleted can bring it back.\n\nPrompts you typed can stay in the history of Kimi.", await Asked(1));
        Assert.Equal("Delete “Fix 2”?\n\nIt goes from Grok, with its helper agents. Show > Deleted can bring it back.\n\nPrompts you typed can stay in the history of Grok. Grok can have saved a copy at xAI, which OmniGraft can’t delete.", await Asked(2));
        Assert.Contains("It goes from Claude Code and the Claude app’s list, with its helper agents and the earlier versions of files that Claude Code saved. ", await Asked(3));
        Assert.EndsWith("in the history of Claude Code.", asked);
        Assert.Contains("It goes from Codex and ChatGPT’s list, with its", await Asked(4));
        Assert.Contains("They go from Claude Code, Codex and the lists of their apps, with their", await Asked(3, 4));
        Assert.EndsWith("in the history of Claude Code and Codex.", asked);
        Assert.Contains("They go from Claude Code, Codex, the lists of their apps, Kimi and Grok, with their", await Asked(1, 2, 3, 4));
        Assert.Contains("in the history of Claude Code, Codex, Kimi and Grok. Grok can", asked);

        page.Actions([Row(1)]).Single(a => a.Label == "_Copy to another account").Choices.Single().Do();
        Assert.StartsWith("Copy “Fix 1” to Kimi: moon?", asked);

        // Of one that is back, only what is left of its files can be looked at and deleted.
        backend.Deleted.Add(Made(kimi, 5) with { Deleted = new("x", AppTests.Now, true, "older") });
        backend.Deleted.Add(Made(kimi, 6) with { Deleted = new("y", AppTests.Now, true) });
        await model.LoadAsync();
        model.View = ChatsModel.Deleted;
        Assert.Equal(["Show _folder", "_Delete for good…"], Labels(5));
        Assert.Equal(["_Restore", "_Delete for good…"], Labels(6));
        Assert.Equal(["_Restore 1 conversation", "_Delete 2 conversations for good…"], Labels(5, 6));
        page.Actions([Row(5)]).Last().Do();
        Assert.Equal("Move the earlier versions of files of this conversation to the Recycle Bin?\n\nThe conversation itself stays.", asked);
        page.Actions([Row(5)])[0].Do();
        await TokensWindowTests.Wait(() => model.Kept.Contains("The folder is missing"));
    });
}
