using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace PrintInventory.Scanning.Security;

// Decides who may talk to the server: this PC, and devices in the same home network.
public class LanAccess
{
    public record LocalNetwork(IPAddress Address, IPAddress Mask);

    // The PC's private IPv4 addresses. Public ranges (for example Hamachi's 25.x) are ignored.
    public virtual IReadOnlyList<LocalNetwork> GetLocalNetworks()
    {
        return NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up
                        && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && IsPrivate(a.Address))
            .Select(a => new LocalNetwork(a.Address, a.IPv4Mask))
            .ToList();
    }

    public bool IsAllowedRemote(IPAddress? remote)
    {
        if (remote == null)
        {
            return false;
        }
        if (remote.IsIPv4MappedToIPv6)
        {
            remote = remote.MapToIPv4();
        }
        if (IPAddress.IsLoopback(remote))
        {
            return true;
        }
        return remote.AddressFamily == AddressFamily.InterNetwork
               && IsPrivate(remote)
               && GetLocalNetworks().Any(n => IsSameSubnet(remote, n.Address, n.Mask));
    }

    // Refusing unknown host names stops "DNS rebinding": a web page on the internet
    // that points its own domain name at this server.
    public bool IsAllowedHost(string host)
    {
        string machine = Environment.MachineName;
        return host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
               || host == "127.0.0.1"
               || host.Equals(machine, StringComparison.OrdinalIgnoreCase)
               || host.Equals(machine + ".local", StringComparison.OrdinalIgnoreCase)
               || GetLocalNetworks().Any(n => n.Address.ToString() == host);
    }

    public static bool IsPrivate(IPAddress address)
    {
        byte[] b = address.GetAddressBytes();
        return b[0] == 10
               || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
               || (b[0] == 192 && b[1] == 168);
    }

    public static bool IsSameSubnet(IPAddress a, IPAddress b, IPAddress mask)
    {
        byte[] x = a.GetAddressBytes(), y = b.GetAddressBytes(), m = mask.GetAddressBytes();
        return x.Length == m.Length && y.Length == m.Length
               && Enumerable.Range(0, m.Length).All(i => (x[i] & m[i]) == (y[i] & m[i]));
    }
}
