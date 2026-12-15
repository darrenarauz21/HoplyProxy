using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace Hoply.Desktop.Core.Discovery;

/// <summary>Busca un teléfono con Hoply que haga de puerta de enlace de la laptop.</summary>
public interface IPhoneLocator
{
    /// <summary>IP del teléfono, o null si ninguna puerta de enlace responde como Hoply.</summary>
    Task<IPAddress?> FindAsync(ushort port, CancellationToken cancellationToken);
}

/// <summary>
/// Cuando la laptop está en la red del propio teléfono (anclaje USB de Android, su zona Wi-Fi o la zona local de Hoply),
/// el teléfono es la puerta de enlace. Se pide el PAC a cada puerta de enlace privada: solo Hoply lo sirve en ese puerto,
/// así que un router doméstico no se confunde con el teléfono.
/// </summary>
public sealed class GatewayPhoneLocator : IPhoneLocator
{
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(2);
    private const int MaxResponseBytes = 8 * 1024;
    private const string PacMarker = "FindProxyForURL";

    private readonly Func<IEnumerable<IPAddress>> _gateways;

    public GatewayPhoneLocator()
        : this(CurrentGateways)
    {
    }

    internal GatewayPhoneLocator(Func<IEnumerable<IPAddress>> gateways)
    {
        _gateways = gateways;
    }

    public async Task<IPAddress?> FindAsync(ushort port, CancellationToken cancellationToken)
    {
        var candidates = _gateways().Where(IsPrivateIPv4).Distinct().ToList();
        if (candidates.Count == 0)
        {
            return null;
        }

        var probes = candidates.Select(gateway => ProbeAsync(gateway, port, cancellationToken)).ToList();
        while (probes.Count > 0)
        {
            var finished = await Task.WhenAny(probes).ConfigureAwait(false);
            probes.Remove(finished);
            if (await finished.ConfigureAwait(false) is { } found)
            {
                return found;
            }
        }
        return null;
    }

    /// <summary>Redes privadas (RFC 1918) y CGNAT, donde Android pone sus anclajes; nunca una IP pública.</summary>
    internal static bool IsPrivateIPv4(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork)
        {
            return false;
        }
        var bytes = address.GetAddressBytes();
        return bytes[0] == 10
            || (bytes[0] == 172 && bytes[1] is >= 16 and <= 31)
            || (bytes[0] == 192 && bytes[1] == 168)
            || (bytes[0] == 100 && bytes[1] is >= 64 and <= 127);
    }

    internal static bool LooksLikeHoplyPac(string response) =>
        response.StartsWith("HTTP/1.", StringComparison.Ordinal)
        && response.Contains(" 200 ", StringComparison.Ordinal)
        && response.Contains(PacMarker, StringComparison.Ordinal);

    private static async Task<IPAddress?> ProbeAsync(IPAddress gateway, ushort port, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ProbeTimeout);
        try
        {
            using var client = new TcpClient(AddressFamily.InterNetwork);
            await client.ConnectAsync(gateway, port, timeout.Token).ConfigureAwait(false);
            var stream = client.GetStream();
            var request = $"GET /proxy.pac HTTP/1.1\r\nHost: {gateway}:{port}\r\nConnection: close\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(request), timeout.Token).ConfigureAwait(false);

            var buffer = new byte[MaxResponseBytes];
            var total = 0;
            while (total < buffer.Length)
            {
                var read = await stream.ReadAsync(buffer.AsMemory(total), timeout.Token).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }
                total += read;
            }
            return LooksLikeHoplyPac(Encoding.UTF8.GetString(buffer, 0, total)) ? gateway : null;
        }
        catch (Exception exception) when (exception is SocketException or IOException or OperationCanceledException)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            return null;
        }
    }

    private static IEnumerable<IPAddress> CurrentGateways()
    {
        NetworkInterface[] interfaces;
        try
        {
            interfaces = NetworkInterface.GetAllNetworkInterfaces();
        }
        catch (NetworkInformationException)
        {
            return [];
        }
        return interfaces
            .Where(network => network.OperationalStatus == OperationalStatus.Up
                && network.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(network =>
            {
                try
                {
                    return network.GetIPProperties().GatewayAddresses.Select(gateway => gateway.Address).ToList();
                }
                catch (NetworkInformationException)
                {
                    return [];
                }
            })
            .ToList();
    }
}
