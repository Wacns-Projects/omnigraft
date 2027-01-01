using System.ComponentModel;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>A network that this PC is connected to, or a VPN that is on. Key is what an account keeps, with the name in it, as one that is off can't be asked for its name.</summary>
public sealed record PcNetwork(string Key, string Name, bool IsVpn);

/// <summary>The account may only be used while a certain network is on, and it isn't.</summary>
public sealed class WrongNetworkException(string message) : GraftException(message);

/// <summary>Keeps an account to one network. It holds back what OmniGraft starts or asks, and nothing that is open already or that the person opens elsewhere.</summary>
public static partial class AccountNetwork
{
    private const string Net = "network", Vpn = "vpn";

    /// VPN programs add an adapter of their own, some of which Windows takes for a cable.
    [GeneratedRegex(@"\b(vpn|tap|tun|wintun|wireguard|tailscale|zerotier|openconnect|anyconnect|fortinet|pangp|globalprotect|juniper|pulse secure|cloudflare)\b", RegexOptions.IgnoreCase)] private static partial Regex LikeVpn();

    /// What is on now. Throws GraftException when Windows doesn't say.
    public static IReadOnlyList<PcNetwork> Now()
    {
        try
        {
            return [.. Networks().Select(n => new PcNetwork($"{Net}|{n.Id:D}|{n.Name}", n.Name, false)).DistinctBy(n => n.Key),
                .. NetworkInterface.GetAllNetworkInterfaces().Where(a => a.OperationalStatus == OperationalStatus.Up && IsVpn(a.NetworkInterfaceType, a.Name, a.Description)).Select(a => new PcNetwork($"{Vpn}|{a.Name}", a.Name, true)).DistinctBy(n => n.Key)];
        }
        catch (Exception e) when (e is COMException or InvalidCastException or NetworkInformationException or Win32Exception)
        {
            throw new GraftException(Phrase.Of("Windows doesn’t say which networks this PC is connected to. Try again in a moment."));
        }
    }

    internal static bool IsVpn(NetworkInterfaceType type, string name, string about) =>
        type != NetworkInterfaceType.Loopback && (type is NetworkInterfaceType.Ppp || (int)type == 53 || LikeVpn().IsMatch(name) || LikeVpn().IsMatch(about))
        // Windows' own ways to IPv6 are always there.
        && !about.Contains("Teredo", StringComparison.OrdinalIgnoreCase) && !about.Contains("ISATAP", StringComparison.OrdinalIgnoreCase);

    /// The name in what an account keeps, or null when that isn't one.
    public static string? NameOf(string key) => key.Split('|', 3) switch
    {
        [Net, var id, { Length: > 0 } name] when Guid.TryParse(id, out _) => name,
        [Vpn, { Length: > 0 } name] => name,
        [Vpn, var first, var rest] => $"{first}|{rest}",
        _ => null,
    };

    /// The person can give a network another name in Windows, so only its number counts.
    public static bool IsOn(string key, IReadOnlyList<PcNetwork> now) => key.StartsWith(Net + "|", StringComparison.Ordinal)
        ? now.Any(n => n.Key.Split('|', 3) is [Net, var id, _] && id.Equals(key.Split('|', 3)[1], StringComparison.OrdinalIgnoreCase)) : now.Any(n => n.Key.Equals(key, StringComparison.OrdinalIgnoreCase));

    /// Throws WrongNetworkException while the network of this account is off. While its choice can't be read, nothing starts either.
    public static void Require(Account account, string root) => Require(account, new AccountStarts(root).Look(account).Network, Now);

    public static bool Allows(Account account, string root)
    {
        try { Require(account, root); return true; }
        catch (GraftException) { return false; }
    }

    internal static void Require(Account account, string key, Func<IReadOnlyList<PcNetwork>> now)
    {
        if (key.Length == 0 || IsOn(key, now())) return;
        var whose = account.IsDefault ? Providers.Label(account.Provider) : $"{Providers.Label(account.Provider)} {account.Name}";
        throw new WrongNetworkException(Phrase.Of($"OmniGraft uses {whose} only while “{NameOf(key) ?? key}” is connected, and it isn’t now. You can change that under Terminal options of this account."));
    }

    private static List<(Guid Id, string Name)> Networks()
    {
        var found = new List<(Guid, string)>();
        var manager = Activator.CreateInstance(Type.GetTypeFromCLSID(new("DCB00C01-570F-4A9B-8D69-199FDBA5723B"))!)!;
        try
        {
            ((INetworkListManager)manager).GetNetworks(1, out var all); // Only those that are connected.
            try
            {
                while (all.Next(1, out var network, out var count) == 0 && count == 1 && network is not null)
                    try { network.GetName(out var name); network.GetNetworkId(out var id); found.Add((id, name)); }
                    finally { Marshal.ReleaseComObject(network); }
            }
            finally { Marshal.ReleaseComObject(all); }
        }
        finally { Marshal.ReleaseComObject(manager); }
        return found;
    }

    // Only as far as it is used. The places before have to be there.

    [ComImport, Guid("DCB00000-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface INetworkListManager { void GetNetworks(int which, out IEnumNetworks all); }

    [ComImport, Guid("DCB00003-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IEnumNetworks
    {
        void NewEnum(out nint all);
        [PreserveSig] int Next(int many, out INetwork? network, out int count);
    }

    [ComImport, Guid("DCB00002-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface INetwork
    {
        void GetName([MarshalAs(UnmanagedType.BStr)] out string name);
        void SetName([MarshalAs(UnmanagedType.BStr)] string name);
        void GetDescription([MarshalAs(UnmanagedType.BStr)] out string about);
        void SetDescription([MarshalAs(UnmanagedType.BStr)] string about);
        void GetNetworkId(out Guid id);
    }
}
