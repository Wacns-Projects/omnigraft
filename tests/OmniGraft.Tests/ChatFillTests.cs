using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class ChatFillTests
{
    private static readonly DateTimeOffset Noon = new(2030, 5, 14, 12, 0, 0, default);

    /// Replies as "name sent written", "~sent" for an estimate, and "-" for a shortening.
    private static ChatMemory? Fill(params string[] lines)
    {
        var fill = new ChatFill();
        foreach (var line in lines)
            if (line == "-") fill.Add(new ChatStep(StepKind.Note, Noon, ChatStep.Shortened, "", default));
            else if (line[0] == '~') fill.Add(new ReplySize("", long.Parse(line[1..]), 0, IsEstimate: true));
            else if (line.Split(' ') is [var name, var sent, var written]) fill.Add(new ReplySize(name, long.Parse(sent), long.Parse(written), 1000));
        if (fill.Result is { HasParts: true } its) Assert.Equal(its.Tokens, its.Start + its.Written + its.Added);
        return fill.Result;
    }

    private static (long?, bool, long, long, long) Parts(ChatMemory? its) => (its!.Tokens, its.HasParts, its.Start, its.Written, its.Added);

    [Fact]
    public void TheSizeIsThatOfTheLastReplyAndThePartsAreHowItGrew()
    {
        Assert.Null(Fill());
        Assert.Equal((110, true, 100, 10, 0), Parts(Fill("a 100 10")));
        Assert.Equal((180, true, 100, 30, 50), Parts(Fill("a 100 10", "b 130 20", "c 180 0")));
        // Saved several times, and fuller at the end.
        Assert.Equal((170, true, 100, 30, 40), Parts(Fill("a 100 1", "a 100 10", "b 150 5", "b 150 20")));
    }

    [Fact]
    public void ADropIsNoShorteningUntilTheAppSaysSo()
    {
        Assert.Equal((1100, true, 990, 110, 0), Parts(Fill("a 1000 10", "b 1000 100")));
        var dropped = Fill("a 1000 10", "b 400 10", "c 500 10");
        Assert.Equal((510, false, 0), (dropped!.Tokens, dropped.HasParts, dropped.Shortened));
        Assert.True(Fill("a 1000 10", "b 400 10", "-", "c 300 10")!.HasParts);
    }

    [Fact]
    public void AfterAShorteningTheSizeIsUnknownUntilTheNextReply()
    {
        var now = Fill("a 900 10", "-");
        Assert.Equal((null, false, 1, 910, Noon), (now!.Tokens, now.HasParts, now.Shortened, now.Before, now.LastShortened));
        var later = Fill("a 900 10", "-", "b 300 5", "c 320 5", "-", "d 200 5");
        Assert.Equal((205, 2, 325, 200), (later!.Tokens, later.Shortened, later.Before, later.Start));
        Assert.Null(Fill("-")!.Before);
    }

    [Fact]
    public void AnEstimateIsReplacedByTheNextReply()
    {
        Assert.Equal((500, false), (Fill("~500")!.Tokens, Fill("~500")!.HasParts));
        // As Codex writes it, between what it did and saying so.
        var shortened = Fill("a 900 10", "~400", "-");
        Assert.Equal((400, 910, 1), (shortened!.Tokens, shortened.Before, shortened.Shortened));
        Assert.Equal((310, true, 300, 10, 0), Parts(Fill("a 900 10", "~400", "-", "b 300 10")));
        Assert.Equal((310, true, 300, 10, 0), Parts(Fill("~400", "b 300 10")));
    }
}
