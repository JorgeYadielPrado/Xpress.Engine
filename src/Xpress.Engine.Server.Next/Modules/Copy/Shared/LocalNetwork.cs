using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Xpress.Engine.Server.Next.Modules.Copy.Shared;

/// <summary>Este equipo en la red.</summary>
internal static class LocalNetwork
{
    /// <summary>Sus direcciones, la de casa o la oficina antes. La que el sistema se pone sin red (169.254), al final.</summary>
    public static IReadOnlyList<string> Addresses()
    {
        try
        {
            return [.. NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a.Address))
                .Select(a => a.Address.ToString()).Distinct().OrderBy(Rank)];
        }
        catch (NetworkInformationException) { return []; }   // sin red
    }

    private static int Rank(string address) => address.Split('.') switch { ["192", "168", ..] => 0, ["10", ..] => 1, ["169", "254", ..] => 3, _ => 2 };
}
