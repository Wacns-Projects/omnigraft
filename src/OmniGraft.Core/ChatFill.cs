namespace OmniGraft.Core;

/// <summary>How much of the model's working memory a conversation uses. Tokens is null right after a shortening, until the next reply. Window is how much fits, if that is
/// known. When HasParts, Start (there at the first reply, or right after the last shortening), Written by the model and Added since then make up the tokens.
/// Before is the size at the last shortening.</summary>
public sealed record ChatMemory(long? Tokens, long? Window, bool HasParts, long Start, long Written, long Added, int Shortened, DateTimeOffset? LastShortened, long? Before);

/// <summary>What was sent for a reply, with what the cache read, and what the model wrote. An app can save a reply several times. An estimate is only the app's guess at the size.</summary>
internal sealed record ReplySize(string Reply, long Sent, long Written, long? Window = null, bool IsEstimate = false)
{
    /// The size right after the conversation was shortened. Before is what it was until then, where the app says so.
    public bool IsShortened { get; init; }
    public long? Before { get; init; }
}

/// <summary>Works out what fills a conversation from how it grew between replies, in the order of its record. The length of the texts says too little about their tokens.</summary>
internal sealed class ChatFill
{
    private string? reply;
    private long? tokens, window, before, beforeEstimate;
    private long sent, output, start, written, added;
    private bool isEstimate, hasParts;
    private int shortened;
    private DateTimeOffset? last;

    public void Add(ReplySize next)
    {
        window = next.Window ?? window;
        if (next.IsEstimate)
        {
            // Where all are estimates, only the one after a shortening has another before it that counts.
            if (!isEstimate || next.IsShortened) beforeEstimate = next.Before ?? tokens;
            (tokens, isEstimate, hasParts, reply) = (next.Sent, true, false, null);
            return;
        }
        if (next.Reply == reply) { output = next.Written; tokens = sent + output; return; }
        var grown = next.Sent - sent - output;
        if (reply is null) (start, written, added, hasParts) = (next.Sent, 0, 0, true);
        // The app dropped more than a little without saying so, or the chat went on from an earlier point. What is left can't be told apart then.
        else if (grown < -(sent + output) / 50) hasParts = false;
        else
        {
            written += output;
            if (grown > 0) added += grown;
            else start += grown;
        }
        (reply, sent, output, tokens, isEstimate) = (next.Reply, next.Sent, next.Written, next.Sent + next.Written, false);
    }

    public void Add(ChatStep step)
    {
        if (!step.IsShortening) return;
        (shortened, last, before) = (shortened + 1, step.At ?? last, isEstimate ? beforeEstimate : tokens);
        // Codex guesses the new size just before it says that it shortened the chat.
        if (!isEstimate) tokens = null;
        (reply, hasParts, isEstimate) = (null, false, false);
    }

    /// Null when the record says nothing about it.
    public ChatMemory? Result => tokens is null && shortened == 0 ? null
        : new(tokens, window, hasParts && start >= 0, start, written + output, added, shortened, last, before);
}
