using System.Net.NetworkInformation;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class AccountNetworkTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
    public void Dispose() => Files.DeleteTree(root);
    private static readonly PcNetwork Office = new("network|7b1c3f0e-55d2-4c0e-9d5e-3f2a8f0b1c11|Office", "Office", false), Tunnel = new("vpn|Company", "Company", true);

    [Fact]
    public void A_network_counts_by_its_number_and_a_vpn_by_its_name()
    {
        Assert.True(AccountNetwork.IsOn(Office.Key, [Tunnel, Office with { Key = Office.Key.Replace("Office", "New name") }]));
        Assert.False(AccountNetwork.IsOn(Office.Key, [Tunnel, new("network|11111111-55d2-4c0e-9d5e-3f2a8f0b1c11|Office", "Office", false)]));
        Assert.True(AccountNetwork.IsOn("vpn|company", [Tunnel]));
        Assert.False(AccountNetwork.IsOn(Tunnel.Key, [Office]));
        Assert.False(AccountNetwork.IsOn("from a newer version", [Office, Tunnel]));
    }

    [Theory]
    [InlineData("network|7b1c3f0e-55d2-4c0e-9d5e-3f2a8f0b1c11|A|B", "A|B")]
    [InlineData("vpn|A|B", "A|B")]
    [InlineData("vpn|", null)]
    [InlineData("network|no number|Office", null)]
    [InlineData("Office", null)]
    public void The_name_is_read_from_what_is_kept(string key, string? name) => Assert.Equal(name, AccountNetwork.NameOf(key));

    [Theory]
    [InlineData(NetworkInterfaceType.Ppp, "Work", "WAN Miniport", true)]
    [InlineData((NetworkInterfaceType)53, "wg0", "Some Tunnel", true)]
    [InlineData(NetworkInterfaceType.Ethernet, "Ethernet 3", "TAP-Windows Adapter V9", true)]
    [InlineData(NetworkInterfaceType.Ethernet, "Ethernet", "Intel(R) Ethernet Connection", false)]
    [InlineData(NetworkInterfaceType.Wireless80211, "Wi-Fi", "Intel(R) Wi-Fi 6", false)]
    [InlineData(NetworkInterfaceType.Tunnel, "Teredo", "Microsoft Teredo Tunneling Adapter", false)]
    public void Only_a_vpn_is_taken_for_one(NetworkInterfaceType type, string name, string about, bool isVpn) => Assert.Equal(isVpn, AccountNetwork.IsVpn(type, name, about));

    [Fact]
    public void Without_its_network_an_account_is_not_opened()
    {
        var store = new AccountStore(root);
        var (work, starts) = (store.Add(Provider.Claude, "work"), new AccountStarts(root));
        store.RefuseToOpen(work);
        starts.Save(work, new() { Network = "vpn|made up for a test" });
        Assert.Equal("vpn|made up for a test", starts.Look(work).Network);
        Assert.Contains("made up for a test", Assert.Throws<WrongNetworkException>(() => store.RefuseToOpen(work)).Message);
        store.RefuseToOpen(Account.Default(Provider.Claude));
        starts.Save(Account.Default(Provider.Claude), new() { Network = "vpn|made up for a test" });
        Assert.Throws<WrongNetworkException>(() => store.RefuseToOpen(Account.Default(Provider.Claude)));
        Assert.Throws<GraftException>(() => starts.Save(work, new() { Network = "Office" }));
        starts.Save(work, new());
        store.RefuseToOpen(work);
    }

    [Fact]
    public void Windows_names_the_networks_of_this_pc() => Assert.All(AccountNetwork.Now(), n => Assert.Equal(n.Name, AccountNetwork.NameOf(n.Key)));
}
