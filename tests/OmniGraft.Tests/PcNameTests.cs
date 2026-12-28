using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class PcNameTests
{
    [Fact]
    public void Both_names_of_this_PC_are_known_and_no_other()
    {
        Assert.Equal(System.Net.Dns.GetHostName(), PcName.Whole(), ignoreCase: true);
        Assert.True(PcName.IsThis(Environment.MachineName.ToLowerInvariant()));
        Assert.True(PcName.IsThis(System.Net.Dns.GetHostName()));
        Assert.False(PcName.IsThis("another-pc"));
        Assert.False(PcName.IsThis(""));
    }
}
