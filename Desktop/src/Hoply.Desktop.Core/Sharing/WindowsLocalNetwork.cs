#if WINDOWS
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.Versioning;
using Windows.Networking.Connectivity;
using Windows.Networking.NetworkOperators;

namespace Hoply.Desktop.Core.Sharing;

/// <summary>
/// Enciende la zona con cobertura inalámbrica móvil de Windows igual que el interruptor de Configuración, compartiendo la
/// conexión que Windows usa para internet. Si la zona ya tiene ese nombre y esa contraseña no se toca su configuración, y
/// si ya estaba encendida se deja como está; al terminar solo se apaga si la encendió Hoply.
/// </summary>
[SupportedOSPlatform("windows10.0.19041.0")]
public sealed class WindowsLocalNetwork : ILocalNetwork
{
    private const string VirtualAdapterDescription = "Wi-Fi Direct";

    private NetworkOperatorTetheringManager? _manager;
    private bool _requested;
    private bool _turnedOnByHoply;

    public bool IsSupported => true;

    public bool NeedsRestart => _requested && _manager is { } manager
        && manager.TetheringOperationalState == TetheringOperationalState.Off;

    public async Task TurnOnAsync(LocalNetworkCredentials credentials)
    {
        var manager = CreateManager();
        var current = manager.GetCurrentAccessPointConfiguration();
        var changesCredentials = current.Ssid != credentials.Ssid || current.Passphrase != credentials.Passphrase;
        var isOn = manager.TetheringOperationalState == TetheringOperationalState.On;
        if (isOn && !changesCredentials)
        {
            // Ya está encendida con esta red: no se corta a los equipos conectados.
            _manager = manager;
            _requested = true;
            return;
        }

        if (changesCredentials)
        {
            // El usuario eligió otro nombre o contraseña en Hoply: queda guardado en Windows, como si lo cambiara allí.
            if (isOn)
            {
                await manager.StopTetheringAsync();
            }
            current.Ssid = credentials.Ssid;
            current.Passphrase = credentials.Passphrase;
            await manager.ConfigureAccessPointAsync(current);
        }

        var result = await manager.StartTetheringAsync();
        if (result.Status != TetheringOperationStatus.Success)
        {
            throw new LocalNetworkException($"Windows no encendió la zona con cobertura inalámbrica móvil ({result.Status}). {result.AdditionalErrorMessage}");
        }
        _manager = manager;
        _requested = true;
        _turnedOnByHoply = true;
    }

    public async Task TurnOffAsync()
    {
        _requested = false;
        if (_manager is not { } manager)
        {
            return;
        }
        _manager = null;
        var turnedOnByHoply = _turnedOnByHoply;
        _turnedOnByHoply = false;
        try
        {
            if (turnedOnByHoply && manager.TetheringOperationalState != TetheringOperationalState.Off)
            {
                await manager.StopTetheringAsync();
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
        throw new LocalNetworkException("Windows no encuentra una conexión que se pueda compartir. Enciende Compartir Internet en el iPhone.");
    }

    private static bool IsLinkLocal(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes[0] == 169 && bytes[1] == 254;
    }
}
#endif
