using System.Net;
using System.Net.Sockets;
using Hoply.Desktop.Core.Forwarding;

namespace Hoply.Desktop.Core.Discovery;

/// <summary>
/// Reenvía un puerto local al proxy de un Android con el anclaje USB activado. Android cambia la red del anclaje cada
/// vez que se vuelve a activar, así que si la dirección conocida deja de responder se busca de nuevo el teléfono. Así el
/// proxy del sistema apunta siempre a 127.0.0.1 y no hay que reconfigurarlo.
/// </summary>
public sealed class TetherPortForwarder : LocalPortForwarder
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(4);

    private readonly IPhoneLocator _locator;
    private readonly ushort _devicePort;
    private IPAddress? _phone;

    public TetherPortForwarder(IPhoneLocator locator, IPAddress phone, ushort localPort, ushort devicePort)
        : base(localPort)
    {
        _locator = locator;
        _phone = phone;
        _devicePort = devicePort;
    }

    /// <summary>Última dirección conocida del teléfono.</summary>
    public IPAddress? Phone => Volatile.Read(ref _phone);

    protected override async Task<Stream> OpenRemoteAsync(CancellationToken cancellationToken)
    {
        if (Phone is { } known)
        {
            try
            {
                return await ConnectAsync(known, cancellationToken).ConfigureAwait(false);
            }
            catch (SocketException)
            {
                // Puede que el anclaje se haya reactivado con otra red: se busca de nuevo abajo.
            }
        }

        var found = await _locator.FindAsync(_devicePort, cancellationToken).ConfigureAwait(false)
            ?? throw new SocketException((int)SocketError.HostUnreachable);
        Volatile.Write(ref _phone, found);
        return await ConnectAsync(found, cancellationToken).ConfigureAwait(false);
    }

    protected override bool IsReportableFailure(Exception exception) => exception is SocketException;

    private async Task<Stream> ConnectAsync(IPAddress address, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ConnectTimeout);
        var client = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
        try
        {
            await client.ConnectAsync(address, _devicePort, timeout.Token).ConfigureAwait(false);
            return new NetworkStream(client.Client, ownsSocket: true);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            client.Dispose();
            throw new SocketException((int)SocketError.TimedOut);
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }
}
