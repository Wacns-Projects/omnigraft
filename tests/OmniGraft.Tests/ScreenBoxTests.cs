using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public class ScreenBoxTests
{
    private static readonly ScreenBox Main = new(0, 0, 1920, 1040), Left = new(-2560, -200, 2560, 1400);

    [Fact]
    public void A_window_stays_where_it_was_on_a_screen_that_is_there()
    {
        var box = new ScreenBox(-2000, -150, 300, 200);
        Assert.Equal(Left, box.On([Main, Left]));
        Assert.Equal(box, box.Inside(Left));
        // Across two, it belongs to the one with most of it.
        Assert.Equal(Main, new ScreenBox(-100, 0, 300, 200).On([Left, Main]));
    }

    [Fact]
    public void Without_its_screen_it_goes_to_the_nearest_and_fits_there()
    {
        var box = new ScreenBox(-2000, -150, 300, 200);
        Assert.Equal(new(0, 0, 300, 200), box.Inside(box.On([Main])));
        var right = new ScreenBox(1920, 0, 1280, 720);
        var far = new ScreenBox(5000, 3000, 300, 200);
        Assert.Equal(right, far.On([Main, right]));
        Assert.Equal(new(2900, 520, 300, 200), far.Inside(right));
        Assert.Equal(new(1920, 0, 1280, 720), new ScreenBox(0, 0, 4000, 4000).Inside(right));
    }
}
