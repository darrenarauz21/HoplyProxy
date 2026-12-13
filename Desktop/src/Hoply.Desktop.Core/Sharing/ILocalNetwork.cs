using System.Net;

namespace Hoply.Desktop.Core.Sharing;

/// <summary>Nombre y contraseña de la red Wi-Fi que crea la laptop.</summary>
public sealed record LocalNetworkCredentials(string Ssid, string Passphrase);

/// <summary>
/// Red Wi-Fi propia de la laptop, sin internet. Sirve de enlace local: el iPhone o los equipos invitados se unen a ella y
/// el tráfico sale por Hoply. iOS no deja que una app cree redes, por eso la crea la laptop.
/// </summary>
public interface ILocalNetwork : IDisposable
{
    bool IsSupported { get; }

    /// <summary>Enciende la red. Lanza <see cref="LocalNetworkException"/> si la tarjeta Wi-Fi no lo permite.</summary>
    void TurnOn(LocalNetworkCredentials credentials);

    void TurnOff();

    /// <summary>Dirección de la laptop dentro de la red, o null si la red no está activa ahora mismo.</summary>
    IPAddress? FindGatewayAddress();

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
