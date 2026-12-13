using System.Net;

namespace Hoply.Desktop.Core.Sharing;

/// <summary>macOS, Linux (por ahora) y compilaciones sin el SDK de Windows.</summary>
public sealed class UnsupportedLocalNetwork : ILocalNetwork
{
    public bool IsSupported => false;

    public bool NeedsRestart => false;

    public Task TurnOnAsync(LocalNetworkCredentials credentials) =>
        throw new LocalNetworkException("Este sistema no permite crear la red Wi-Fi.");

    public Task TurnOffAsync() => Task.CompletedTask;

    public IPAddress? FindGatewayAddress() => null;

    public LocalNetworkCredentials? ReadSystemCredentials() => null;

    public void Dispose()
    {
    }
}
