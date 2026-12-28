using System.Net;
using System.Runtime.InteropServices;

namespace OmniGraft.Core;

/// Who listens and who is connected, from Windows' own table. Nothing is ever sent to a port.
internal sealed partial class ProgramTable
{
    public ProgramNet? Net()
    {
        var (ports, links) = (new Dictionary<int, SortedSet<int>>(), new List<ProgramLink>());
        // The places in a line, for the older and the newer addresses.
        if (!Read(2, 24, 4, 4, 8, 12, 16, 0, 20) || !Read(23, 56, 0, 16, 20, 24, 44, 48, 52)) return null;
        return new(ports.ToDictionary(p => p.Key, p => (IReadOnlyList<int>)[.. p.Value]), links);

        bool Read(int family, int line, int here, int length, int port, int there, int otherPort, int state, int number)
        {
            var size = 1 << 16;
            for (var tries = 0; tries < 6; tries++)
            {
                var place = Marshal.AllocHGlobal(size);
                try
                {
                    var said = GetExtendedTcpTable(place, ref size, false, family, 5, 0); // TCP_TABLE_OWNER_PID_ALL
                    // Now size is what it needs, and more can come in before the next try.
                    if (said == 122) { size += 1 << 12; continue; } // ERROR_INSUFFICIENT_BUFFER
                    if (said != 0) return false;
                    var count = Marshal.ReadInt32(place);
                    for (var i = 0; i < count; i++)
                    {
                        var at = place + 4 + i * line;
                        var (its, owner) = (Marshal.ReadInt32(at, state), Marshal.ReadInt32(at, number));
                        // Nobody has what is only kept for a while after its end.
                        if (owner <= 0) continue;
                        if (its == 2) { (ports.TryGetValue(owner, out var all) ? all : ports[owner] = []).Add(PortAt(at + port)); continue; } // LISTEN
                        if (its is 1 or 11 or 12) continue; // CLOSED, TIME_WAIT, DELETE_TCB
                        links.Add(new(owner, AddressAt(at + here), PortAt(at + port), AddressAt(at + there), PortAt(at + otherPort), its is 3 or 4 or 5)); // SYN_SENT, SYN_RCVD, ESTABLISHED
                    }
                    return true;
                }
                finally { Marshal.FreeHGlobal(place); }

                IPAddress AddressAt(nint from)
                {
                    var bytes = new byte[length];
                    Marshal.Copy(from, bytes, 0, length);
                    var address = new IPAddress(bytes);
                    return address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
                }
            }
            return false;
        }

        // The two bytes stand the other way round.
        static int PortAt(nint from) => Marshal.ReadByte(from) << 8 | Marshal.ReadByte(from, 1);
    }

    [DllImport("iphlpapi.dll")] private static extern int GetExtendedTcpTable(nint table, ref int size, [MarshalAs(UnmanagedType.Bool)] bool sorted, int family, int kind, int reserved);
}
