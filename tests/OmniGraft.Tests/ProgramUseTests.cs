using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class ProgramUseTests
{
    private static readonly DateTimeOffset Began = new(2030, 5, 14, 12, 0, 0, default);
    private readonly List<ProgramNow> running = [];
    private TimeSpan time = TimeSpan.FromMinutes(1);
    private readonly UseWatch watch;
    public ProgramUseTests() => watch = new(() => [.. running], () => time, processors: 4);

    private void Run(int number, int parent, long memory, double worked, int second = 0)
    {
        running.RemoveAll(p => p.Id.Number == number);
        running.Add(new(new(number, Began.AddSeconds(second)), parent, "node", memory, TimeSpan.FromSeconds(worked).Ticks));
    }
    private static Agent Session(string id, int process = 0, int server = 0, int terminal = 0) => new(Account.Default(Provider.ChatGpt), id, AgentState.Working, null) { Process = process, Server = server, Terminal = terminal };

    [Fact]
    public void A_program_counts_with_all_it_started()
    {
        Run(10, 1, 100, 5); Run(11, 10, 20, 1, 1); Run(12, 11, 3, 0, 2); Run(20, 1, 1000, 9);
        Assert.Equal(new ProgramUse(123, null, 3), watch.Of([10, 99])[10]);
        Assert.False(watch.Of([99]).ContainsKey(99));
    }

    [Fact]
    public void The_share_is_of_all_processors_and_of_the_time_between_two_looks()
    {
        Run(10, 1, 100, 5); Run(11, 10, 20, 1, 1);
        Assert.Null(watch.Of([10])[10].Processor);
        time += TimeSpan.FromSeconds(2);
        // One worked a second more, and another began and worked for one.
        Run(10, 1, 100, 6); Run(12, 10, 5, 1, 90);
        Assert.Equal(25, watch.Of([10])[10].Processor);
        // Too soon after that for one of its own, so it is still told from the first look.
        time += TimeSpan.FromMilliseconds(500);
        Assert.Equal(20, watch.Of([10])[10].Processor!.Value, 6);
    }

    [Fact]
    public void A_number_that_Windows_gave_away_again_adds_nothing()
    {
        Run(10, 1, 100, 0, 50); Run(11, 10, 20, 0, 1);
        Assert.Equal(1, watch.Of([10])[10].Programs);
    }

    [Fact]
    public void A_session_that_another_one_started_counts_for_itself()
    {
        Run(10, 1, 100, 0); Run(11, 10, 20, 0, 1); Run(12, 11, 7, 0, 2);
        var uses = watch.Of([10, 11]);
        Assert.Equal((100, 27), (uses[10].Memory, uses[11].Memory));
    }

    [Fact]
    public void Sessions_in_one_program_say_so_and_count_once_for_the_account()
    {
        Run(10, 1, 100, 0); Run(20, 1, 40, 0);
        var found = watch.With([Session("a", terminal: 10), Session("b", server: 10, terminal: 5), Session("c", process: 20, terminal: 5), Session("d")]);
        Assert.Equal([2, 2, 1, null], found.Select(a => a.Use?.Sessions));
        Assert.Equal((140, 3), (ProgramUse.Sum(found)!.Memory, ProgramUse.Sum(found)!.Sessions));
        Assert.Null(ProgramUse.Sum([Session("d")]));
    }

    [Fact]
    public void Windows_tells_it_of_this_program()
    {
        var real = new UseWatch();
        Assert.True(real.Of([Environment.ProcessId])[Environment.ProcessId].Memory > 1 << 20);
    }
}
