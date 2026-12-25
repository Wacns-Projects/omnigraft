using OmniGraft.App;
using Xunit;

namespace OmniGraft.AppTests;

public sealed class StartTurnTests
{
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(20), Short = TimeSpan.FromMilliseconds(300);

    /// The first copy, which has the turn until it ends.
    private sealed class First : IDisposable
    {
        private readonly ManualResetEventSlim ends = new(), started = new();
        private readonly Thread thread;
        public Mutex Only { get; } = new(false);
        public EventWaitHandle Shown { get; } = new(false, EventResetMode.AutoReset);
        public EventWaitHandle Answered { get; } = new(false, EventResetMode.ManualReset);

        public First(bool givesBack = true)
        {
            thread = new(() => { Only.WaitOne(); started.Set(); ends.Wait(); if (givesBack) Only.ReleaseMutex(); });
            thread.Start();
            started.Wait();
        }

        public void End() { ends.Set(); thread.Join(); }
        public bool IsTaken() { var taken = true; var look = new Thread(() => { if (StartTurn.TryTake(Only, TimeSpan.Zero)) { taken = false; Only.ReleaseMutex(); } }); look.Start(); look.Join(); return taken; }
        public void Dispose() { End(); Only.Dispose(); Shown.Dispose(); Answered.Dispose(); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_second_start_takes_the_place_of_one_that_is_ending(bool givesBack)
    {
        using var first = new First(givesBack);
        // An answer to an earlier start says nothing about this one.
        first.Answered.Set();
        // It hears the question, but is past showing anything.
        var ends = new Thread(() => { first.Shown.WaitOne(); Thread.Sleep(200); first.End(); });
        ends.Start();
        Assert.True(StartTurn.AskOrTake(first.Only, first.Shown, first.Answered, Long));
        Assert.True(first.IsTaken());
        first.Only.ReleaseMutex();
        ends.Join();
    }

    [Fact]
    public void One_that_runs_shows_its_window_and_stays_the_only_one()
    {
        using var first = new First();
        Assert.False(StartTurn.AskOrTake(first.Only, first.Shown, first.Answered, Short));
        Assert.True(first.Shown.WaitOne(0));
        var answers = new Thread(() => { first.Shown.WaitOne(); first.Answered.Set(); });
        answers.Start();
        var waited = System.Diagnostics.Stopwatch.StartNew();
        Assert.False(StartTurn.AskOrTake(first.Only, first.Shown, first.Answered, Long));
        Assert.True(waited.Elapsed < Long);
        Assert.True(first.IsTaken());
        answers.Join();
    }

    [Fact]
    public void A_link_is_handed_over_or_opened_by_the_new_one()
    {
        using var first = new First();
        Assert.False(StartTurn.HandOverOrTake(first.Only, () => true, Long));
        Assert.Null(StartTurn.HandOverOrTake(first.Only, () => { Thread.Sleep(50); return false; }, Short));
        var tries = 0;
        Assert.True(StartTurn.HandOverOrTake(first.Only, () => { if (++tries == 2) first.End(); return false; }, Long));
        first.Only.ReleaseMutex();
    }
}
