#if WINDOWS
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.Versioning;
using Windows.Devices.WiFiDirect;
using Windows.Security.Credentials;

namespace Hoply.Desktop.Core.Sharing;

/// <summary>
/// Red Wi-Fi normal (Wi-Fi Direct en modo «legacy») que cualquier teléfono ve en su lista de redes. A diferencia de la
/// zona con cobertura inalámbrica móvil de Windows, no necesita que la laptop tenga internet.
/// </summary>
[SupportedOSPlatform("windows10.0.19041.0")]
public sealed class WindowsLocalNetwork : ILocalNetwork
{
    private const string VirtualAdapterDescription = "Wi-Fi Direct";

    private readonly object _gate = new();
    private WiFiDirectAdvertisementPublisher? _publisher;

    public bool IsSupported => true;

    public bool NeedsRestart
    {
        get
        {
            lock (_gate)
            {
                return _publisher is not null
                    && (_publisher.Status is WiFiDirectAdvertisementPublisherStatus.Aborted or WiFiDirectAdvertisementPublisherStatus.Stopped
                        || FindGatewayAddress() is null);
            }
        }
    }

    public void TurnOn(LocalNetworkCredentials credentials)
    {
        lock (_gate)
        {
            StopPublisher();
            var publisher = new WiFiDirectAdvertisementPublisher();
            publisher.Advertisement.IsAutonomousGroupOwnerEnabled = true;
            var legacy = publisher.Advertisement.LegacySettings;
            legacy.IsEnabled = true;
            legacy.Ssid = credentials.Ssid;
            legacy.Passphrase = new PasswordCredential { Password = credentials.Passphrase };
            try
            {
                publisher.Start();
            }
            catch (Exception exception)
            {
                throw new LocalNetworkException("La tarjeta Wi-Fi no permite crear la red.", exception);
            }
            _publisher = publisher;
        }
    }

    public void TurnOff()
    {
        lock (_gate)
        {
            StopPublisher();
        }
    }

    public IPAddress? FindGatewayAddress() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(adapter => adapter.OperationalStatus == OperationalStatus.Up
            && adapter.Description.Contains(VirtualAdapterDescription, StringComparison.OrdinalIgnoreCase))
        .SelectMany(adapter => adapter.GetIPProperties().UnicastAddresses)
        .Select(unicast => unicast.Address)
        .FirstOrDefault(address => address.AddressFamily == AddressFamily.InterNetwork && !IsLinkLocal(address));

    public void Dispose() => TurnOff();

    private void StopPublisher()
    {
        if (_publisher is { } publisher)
        {
            _publisher = null;
            try
            {
                publisher.Stop();
            }
            catch (Exception exception) when (exception is InvalidOperationException or System.Runtime.InteropServices.COMException)
            {
                // Ya estaba detenida.
            }
        }
    }

    private static bool IsLinkLocal(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes[0] == 169 && bytes[1] == 254;
    }
}
#endif
