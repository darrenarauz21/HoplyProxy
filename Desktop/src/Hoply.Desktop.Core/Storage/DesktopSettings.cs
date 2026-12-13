using Hoply.Desktop.Core.Connection;

namespace Hoply.Desktop.Core.Storage;

/// <summary>Lo último que eligió el usuario, para no tener que repetirlo.</summary>
public sealed record DesktopSettings
{
    public ConnectionMode Mode { get; init; } = ConnectionMode.Usb;

    public string WiFiHost { get; init; } = string.Empty;

    public ushort Port { get; init; } = ConnectionOptions.DefaultPort;

    public bool ConfigureSystemProxy { get; init; } = true;

    /// <summary>Variables HTTP_PROXY y HTTPS_PROXY del usuario, para Claude Code, Codex, git y otras herramientas.</summary>
    public bool ConfigureEnvironmentProxy { get; init; }

    /// <summary>Crear la red Wi-Fi propia de la laptop y compartir la conexión con otros equipos mientras está conectada.</summary>
    public bool ShareWithGuests { get; init; }

    /// <summary>Se generan una vez y se conservan, para que los equipos recuerden la red.</summary>
    public string GuestNetworkSsid { get; init; } = string.Empty;

    public string GuestNetworkPassphrase { get; init; } = string.Empty;

    /// <summary>Corrige valores fuera de rango de un archivo editado a mano.</summary>
    public DesktopSettings Normalized() => this with
    {
        Mode = Enum.IsDefined(Mode) ? Mode : ConnectionMode.Usb,
        WiFiHost = (WiFiHost ?? string.Empty).Trim(),
        Port = Port >= ConnectionOptions.MinimumPort ? Port : ConnectionOptions.DefaultPort,
    };
}
