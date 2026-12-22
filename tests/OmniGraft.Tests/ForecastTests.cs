using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public class ForecastTests
{
    private static readonly DateTimeOffset Now = new(2030, 5, 14, 10, 0, 0, TimeSpan.Zero);
    private static Limit FiveHour(double left, double hoursToReset) => new("5-hour", left, Now.AddHours(hoursToReset), TimeSpan.FromHours(5));

    [Fact]
    public void Use_that_goes_on_as_it_has_runs_out_in_proportion()
    {
        // 75% in two hours leaves 40 minutes for the rest.
        Assert.Equal(Now.AddMinutes(40), Forecast.RunsOut(FiveHour(25, 3), Now)!.Value, TimeSpan.FromSeconds(1));
        Assert.Equal(60, Forecast.EvenPace(FiveHour(25, 3), Now)!.Value, 6);
    }

    [Theory]
    [InlineData(80, 3)]    // lasts past the reset
    [InlineData(60, 3)]    // lasts exactly until it
    [InlineData(50, 4.9)]  // too early to say
    [InlineData(100, 2)]   // nothing used
    [InlineData(0, 2)]     // already out
    [InlineData(25, -1)]   // reset since
    [InlineData(25, 6)]    // resets further away than the window is long
    public void Otherwise_there_is_no_forecast(double left, double hoursToReset) => Assert.Null(Forecast.RunsOut(FiveHour(left, hoursToReset), Now));

    [Theory]
    [InlineData(80, 3, true)]
    [InlineData(60, 3, true)]
    [InlineData(25, 3, false)]    // runs out before it
    [InlineData(50, 4.9, false)]  // too early to say
    [InlineData(100, 2, false)]   // nothing used
    [InlineData(0, 2, false)]     // already out
    [InlineData(80, -1, false)]   // reset since
    [InlineData(80, 6, false)]    // resets further away than the window is long
    public void Only_a_limit_in_use_is_said_to_last(double left, double hoursToReset, bool lasts) => Assert.Equal(lasts, Forecast.Lasts(FiveHour(left, hoursToReset), Now));

    [Fact]
    public void A_window_began_its_length_before_it_resets()
    {
        Assert.Equal(Now.AddHours(-2), Forecast.Started(FiveHour(25, 3), Now));
        Assert.Equal(Now.AddDays(-6), Forecast.Started(new("Weekly", 50, Now.AddDays(1), TimeSpan.FromDays(7)), Now));
        Assert.Equal(Now, Forecast.Started(FiveHour(100, 5), Now));
        // Reset since, and further away than the window is long.
        Assert.Null(Forecast.Started(FiveHour(25, 0), Now));
        Assert.Null(Forecast.Started(FiveHour(25, 5.1), Now));
        Assert.Null(Forecast.Started(new("x", 10, null, TimeSpan.FromHours(5)), Now));
        Assert.Null(Forecast.Started(new("x", 10, Now.AddHours(1)), Now));
    }

    [Fact]
    public void An_unknown_window_or_reset_gives_nothing()
    {
        Assert.Null(Forecast.RunsOut(new("x", 10, Now.AddHours(1)), Now));
        Assert.Null(Forecast.EvenPace(new("x", 10, null, TimeSpan.FromHours(5)), Now));
        Assert.Null(Forecast.EvenPace(new("x", 10, Now.AddHours(1), TimeSpan.Zero), Now));
    }
}
