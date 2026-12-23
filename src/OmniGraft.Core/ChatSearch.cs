namespace OmniGraft.Core;

/// <summary>Looks for words in the text of conversations. It reads the files each time and keeps nothing.</summary>
public static class ChatSearch
{
    /// Hands over each chat that has the words as soon as it is found, on several threads.
    public static void Find(IReadOnlyList<Chat> chats, string words, Action<ChatMatch> found, IProgress<double> progress, CancellationToken cancel) { }

    /// Every place in one chat, in order.
    public static IReadOnlyList<StepPlace> FindIn(Chat chat, string words, CancellationToken cancel) => [];
}
