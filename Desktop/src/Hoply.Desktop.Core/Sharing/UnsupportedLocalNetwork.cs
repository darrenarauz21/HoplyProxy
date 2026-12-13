using System.Net;

namespace Hoply.Desktop.Core.Sharing;

/// <summary>macOS, Linux (por ahora) y compilaciones sin el SDK de Windows.</summary>
public sealed class UnsupportedLocalNetwork : ILocalNetwork
{
    public bool IsSupported => false;

    public bool NeedsRestart => false;

    public void TurnOn(LocalNetworkCredentials credentials) =>
        throw new LocalNetworkException("Este sistema no permite crear la red Wi-Fi.");

    public void TurnOff()
    {
    }

    public IPAddress? FindGatewayAddress() => null;

    public void Dispose()
    {
    }
}
