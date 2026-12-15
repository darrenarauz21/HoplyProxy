using System.Net;

namespace Hoply.Desktop.Core.Sharing;

/// <summary>Nombre y contraseña de la red Wi-Fi que crea la laptop.</summary>
public sealed record LocalNetworkCredentials(string Ssid, string Passphrase);

/// <summary>
/// Red Wi-Fi propia de la laptop para compartir la conexión con otros equipos. En Windows es la zona con cobertura
/// inalámbrica móvil del sistema, con el nombre y la contraseña que ya tiene configurados.
/// </summary>
public interface ILocalNetwork : IDisposable
{
    bool IsSupported { get; }

    /// <summary>Enciende la red. Lanza <see cref="LocalNetworkException"/> si la tarjeta Wi-Fi no lo permite.</summary>
    Task TurnOnAsync(LocalNetworkCredentials credentials);

    Task TurnOffAsync();

    /// <summary>Dirección de la laptop dentro de la red, o null si la red no está activa ahora mismo.</summary>
    IPAddress? FindGatewayAddress();

    /// <summary>Nombre y contraseña que ya tiene configurados el sistema, o null si no hay o no se pueden leer.</summary>
    LocalNetworkCredentials? ReadSystemCredentials();

    /// <summary>La red está pedida pero el sistema la apagó por su cuenta.</summary>
    bool NeedsRestart { get; }
}

public sealed class LocalNetworkException : Exception
{
    public LocalNetworkException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }

    public LocalNetworkException()
    {
    }

    public LocalNetworkException(string message)
        : base(message)
    {
    }
}
