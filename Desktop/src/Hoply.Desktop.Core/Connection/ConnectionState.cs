using System.Net;

namespace Hoply.Desktop.Core.Connection;

public enum ConnectionState
{
    Disconnected,
    Connecting,
    Connected,
    Disconnecting,
}

/// <summary>Camino por el que la laptop llega al proxy del teléfono.</summary>
public enum PhoneLink
{
    /// <summary>iPhone por cable, a través de usbmuxd.</summary>
    IPhoneUsb,
    /// <summary>Android por cable con la depuración USB, a través del servidor adb.</summary>
    AndroidAdb,
    /// <summary>Android por cable con el anclaje USB activado: el teléfono es la puerta de enlace.</summary>
    AndroidTether,
    /// <summary>Red local: la IP escrita por el usuario o el teléfono que hace de puerta de enlace Wi-Fi.</summary>
    Network,
}

/// <summary>Resultado de conectar.</summary>
/// <param name="PublicAddress">IP pública vista a través del teléfono; null si no se pudo verificar.</param>
/// <param name="SystemProxyApplied">El proxy del sistema quedó configurado.</param>
/// <param name="EnvironmentProxyApplied">Las variables de entorno del usuario quedaron definidas.</param>
/// <param name="Link">Camino elegido.</param>
public sealed record ConnectionReport(
    IPAddress? PublicAddress, bool SystemProxyApplied, bool EnvironmentProxyApplied, PhoneLink Link = PhoneLink.Network);
