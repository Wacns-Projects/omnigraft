using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public class CrewTests
{
    [Fact]
    public void As_many_work_as_are_allowed_at_the_moment()
    {
        var (allowed, looks, working, gate, seen) = (1, 0, 0, new object(), new List<int>());
        var done = new int[60];
        bool Until(Func<bool> so) => SpinWait.SpinUntil(() => { lock (gate) return so(); }, TimeSpan.FromSeconds(20));
        Crew.ForEach(Enumerable.Range(0, done.Length).ToList(), i =>
        {
            int look;
            lock (gate)
            {
                seen.Add(++working);
                if (i == 5) allowed = 4;
                if (i == 30) allowed = 1;
                look = looks;
            }
            // The first four from there on meet, which they can only do when all are at work.
            if (i is >= 5 and < 9) Assert.True(Until(() => seen.Contains(4)));
            // The next look takes three of them away again.
            if (i == 30) Assert.True(Until(() => looks > look));
            else if (i > 30) Assert.True(Until(() => looks > look || working == 1));
            lock (gate) { done[i]++; working--; }
        }, default, () => { lock (gate) { looks++; return allowed; } });

        Assert.All(done, times => Assert.Equal(1, times));
        Assert.Equal([1, 1, 1, 1, 1], seen.Take(5));
        Assert.Equal(4, seen.Max());
        Assert.Equal([1, 1, 1, 1, 1], seen.TakeLast(5));
        Assert.Equal(1, seen[^1]);
    }

    [Fact]
    public void A_failure_stops_the_rest_and_is_told_as_it_was()
    {
        var done = 0;
        var problem = Assert.Throws<IOException>(() => Crew.ForEach(Enumerable.Range(0, 1000).ToList(), i =>
        {
            if (i == 3) throw new IOException("full");
            Interlocked.Increment(ref done);
        }, default, () => 1));
        Assert.Equal(("full", 3), (problem.Message, done));
    }

    [Fact]
    public void A_cancel_stops_it_once_nobody_works_any_more()
    {
        using var cancel = new CancellationTokenSource();
        var (done, working) = (0, 0);
        Assert.ThrowsAny<OperationCanceledException>(() => Crew.ForEach(Enumerable.Range(0, 1000).ToList(), i =>
        {
            Interlocked.Increment(ref working);
            var mine = Interlocked.Increment(ref done);
            if (mine == 5) cancel.Cancel();
            else if (mine > 5) cancel.Token.WaitHandle.WaitOne();
            Interlocked.Decrement(ref working);
        }, cancel.Token, () => 3));
        Assert.Equal(0, working);
        Assert.InRange(done, 5, 7);
        Crew.ForEach(Array.Empty<int>(), _ => Assert.Fail(), default);
    }

    [Theory]
    [InlineData(20, 0, 12)]
    [InlineData(20, 0.5, 9)]
    [InlineData(20, 1, 4)] // Slowly, but it ends.
    [InlineData(8, 0.25, 5)]
    [InlineData(8, 0, 7)]
    [InlineData(2, 0, 1)]
    [InlineData(1, 0, 1)]
    [InlineData(1, 1, 1)]
    [InlineData(20, -0.1, 12)] // The two clocks don't tick together.
    public void Other_programs_go_first(int cores, double usedByOthers, int expected) => Assert.Equal(expected, FreeCores.Of(cores, usedByOthers));
}
