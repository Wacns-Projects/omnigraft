namespace OmniGraft.Core;

/// <summary>What only Codex's own program may do to its conversations, because it has a list of them in a database.</summary>
public interface ICodexThreads
{
    /// With its helper agents. Codex refuses while the conversation is open anywhere.
    void Delete(Account account, string id);
    /// Shows it files that are there again. The name is the one a person gave the first of them.
    void TakeBack(Account account, IReadOnlyList<string> ids, string? name);
    /// Puts one in the list again, also out of the archive.
    void Show(Account account, string id, bool isArchived);
}

/// <inheritdoc/>
internal sealed class CodexThreads : ICodexThreads
{
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(30);

    public void Delete(Account account, string id) =>
        Ask(account, Phrase.Of("Codex couldn't delete this conversation. It may be open somewhere. Close it, then try again."), ask => ask("thread/delete", new { threadId = id }));

    public void TakeBack(Account account, IReadOnlyList<string> ids, string? name) => Ask(account, Phrase.Of("Codex didn't take the conversation back."), async ask =>
    {
        foreach (var id in ids) await ask("thread/read", new { threadId = id, includeTurns = false });
        if (name is not null) await ask("thread/name/set", new { threadId = ids[0], name });
        return default;
    });

    public void Show(Account account, string id, bool isArchived) => Ask(account, Phrase.Of("Codex didn't show the conversation."), async ask =>
    {
        await ask("thread/read", new { threadId = id, includeTurns = false });
        return isArchived ? await ask("thread/unarchive", new { threadId = id }) : default;
    });

    private static void Ask(Account account, string refused, Func<Usage.Ask, Task<System.Text.Json.JsonElement>> use)
    {
        var exe = Apps.FindCodexForLimits() ?? throw Apps.Missing(Provider.ChatGpt);
        if (!account.IsDefault) CodexSandbox.LockLogin(account.HomeDir!);
        // On a thread of its own, so that nothing waits for the window's.
        Task.Run(() => Usage.WithCodexAsync(more => Usage.CodexStart(account, exe, more), Longest, refused, use, account)).GetAwaiter().GetResult();
    }
}
