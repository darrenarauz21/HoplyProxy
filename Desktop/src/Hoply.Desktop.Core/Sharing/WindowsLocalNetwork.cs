#if WINDOWS
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.Versioning;
using Windows.Networking.Connectivity;
using Windows.Networking.NetworkOperators;

namespace Hoply.Desktop.Core.Sharing;

/// <summary>
/// Enciende la zona con cobertura inalámbrica móvil de Windows con el nombre y la contraseña de Hoply, compartiendo la
/// conexión que Windows usa para internet (el iPhone por cable). Al apagarla deja la zona como estaba configurada.
/// </summary>
[SupportedOSPlatform("windows10.0.19041.0")]
public sealed class WindowsLocalNetwork : ILocalNetwork
{
    private const string VirtualAdapterDescription = "Wi-Fi Direct";

    private NetworkOperatorTetheringManager? _manager;
    private NetworkOperatorTetheringAccessPointConfiguration? _previousConfiguration;
    private bool _requested;

    public bool IsSupported => true;

    public bool NeedsRestart => _requested && _manager is { } manager
        && manager.TetheringOperationalState == TetheringOperationalState.Off;

    public async Task TurnOnAsync(LocalNetworkCredentials credentials)
    {
        var manager = CreateManager();
        if (manager.TetheringOperationalState == TetheringOperationalState.On)
        {
            await manager.StopTetheringAsync();
        }

        var current = manager.GetCurrentAccessPointConfiguration();
        _previousConfiguration ??= new NetworkOperatorTetheringAccessPointConfiguration { Ssid = current.Ssid, Passphrase = current.Passphrase };
        current.Ssid = credentials.Ssid;
        current.Passphrase = credentials.Passphrase;
        await manager.ConfigureAccessPointAsync(current);

        var result = await manager.StartTetheringAsync();
        if (result.Status != TetheringOperationStatus.Success)
        {
            throw new LocalNetworkException($"Windows no encendió la zona con cobertura inalámbrica móvil ({result.Status}). {result.AdditionalErrorMessage}");
        }
        _manager = manager;
        _requested = true;
    }

    public async Task TurnOffAsync()
    {
        _requested = false;
        if (_manager is not { } manager)
        {
            return;
        }
        _manager = null;
        try
        {
            if (manager.TetheringOperationalState != TetheringOperationalState.Off)
            {
                await manager.StopTetheringAsync();
            }
            if (_previousConfiguration is { } previous)
            {
                var configuration = manager.GetCurrentAccessPointConfiguration();
                configuration.Ssid = previous.Ssid;
                configuration.Passphrase = previous.Passphrase;
                await manager.ConfigureAccessPointAsync(configuration);
                _previousConfiguration = null;
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            // La zona ya estaba apagada o el usuario la cambió desde Windows.
        }
    }

    public IPAddress? FindGatewayAddress() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(adapter => adapter.OperationalStatus == OperationalStatus.Up
            && adapter.Description.Contains(VirtualAdapterDescription, StringComparison.OrdinalIgnoreCase))
        .SelectMany(adapter => adapter.GetIPProperties().UnicastAddresses)
        .Select(unicast => unicast.Address)
        .FirstOrDefault(address => address.AddressFamily == AddressFamily.InterNetwork && !IsLinkLocal(address));

    public LocalNetworkCredentials? ReadSystemCredentials()
    {
        try
        {
            var configuration = CreateManager().GetCurrentAccessPointConfiguration();
            return string.IsNullOrEmpty(configuration.Ssid) || configuration.Passphrase.Length < 8
                ? null
                : new LocalNetworkCredentials(configuration.Ssid, configuration.Passphrase);
        }
        catch (Exception exception) when (exception is LocalNetworkException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public void Dispose() => TurnOffAsync().GetAwaiter().GetResult();

    /// <summary>Comparte la conexión con internet de Windows; si no la detecta, la primera conexión activa.</summary>
    private static NetworkOperatorTetheringManager CreateManager()
    {
        var profiles = new[] { NetworkInformation.GetInternetConnectionProfile() }
            .Concat(NetworkInformation.GetConnectionProfiles()
                .Where(profile => profile.GetNetworkConnectivityLevel() != NetworkConnectivityLevel.None && !profile.IsWlanConnectionProfile))
            .Where(profile => profile is not null);
        foreach (var profile in profiles)
        {
            try
            {
                if (NetworkOperatorTetheringManager.GetTetheringCapabilityFromConnectionProfile(profile) == TetheringCapability.Enabled)
                {
                    return NetworkOperatorTetheringManager.CreateFromConnectionProfile(profile);
                }
            }
            catch (Exception exception) when (exception is System.Runtime.InteropServices.COMException or ArgumentException)
            {
            }
        }
        throw new LocalNetworkException("Windows no encuentra una conexión que se pueda compartir. Conecta primero el iPhone.");
    }

    private static bool IsLinkLocal(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes[0] == 169 && bytes[1] == 254;
    }
}
#endif
