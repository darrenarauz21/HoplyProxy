using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace Hoply.Desktop.Core.Sharing;

/// <summary>
/// Recibe a los equipos invitados en una sola dirección de la laptop (la de su red propia) y reenvía cada conexión al
/// proxy de Hoply. No interpreta el tráfico: sirve igual para HTTP y SOCKS5.
/// </summary>
public sealed class GuestRelay : IAsyncDisposable
{
    private const int CopyBufferSize = 64 * 1024;

    private readonly IPEndPoint _listenEndPoint;
    private readonly string _targetHost;
    private readonly ushort _targetPort;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly ConcurrentDictionary<IPAddress, int> _guests = new();
    private TcpListener? _listener;
    private Task? _acceptLoop;

    public GuestRelay(IPEndPoint listenEndPoint, string targetHost, ushort targetPort)
    {
        if (IPAddress.Any.Equals(listenEndPoint.Address) || IPAddress.IPv6Any.Equals(listenEndPoint.Address))
        {
            // Escuchar en todas las interfaces abriría el proxy a la red del café o del hotel.
            throw new ArgumentException("Hay que escuchar en una dirección concreta.", nameof(listenEndPoint));
        }
        _listenEndPoint = listenEndPoint;
        _targetHost = targetHost;
        _targetPort = targetPort;
    }

    public IPEndPoint ListenEndPoint => _listener?.LocalEndpoint as IPEndPoint ?? _listenEndPoint;

    /// <summary>Equipos distintos con al menos una conexión abierta.</summary>
    public int ConnectedGuests => _guests.Count;

    /// <summary>Lanza <see cref="SocketException"/> si el puerto está ocupado o la dirección ya no existe.</summary>
    public void Start()
    {
        if (_listener is not null)
        {
            throw new InvalidOperationException("El reenvío ya está iniciado.");
        }
        var listener = new TcpListener(_listenEndPoint);
        if (OperatingSystem.IsWindows())
        {
            listener.ExclusiveAddressUse = true;
        }
        listener.Start();
        _listener = listener;
        _acceptLoop = AcceptLoopAsync(listener, _lifetime.Token);
    }

    public async ValueTask DisposeAsync()
    {
        await _lifetime.CancelAsync().ConfigureAwait(false);
        _listener?.Stop();
        if (_acceptLoop is not null)
        {
            try
            {
                await _acceptLoop.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }
        _lifetime.Dispose();
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException)
            {
                return;
            }
            catch (SocketException)
            {
                continue;
            }
            _ = HandleSessionAsync(client, cancellationToken);
        }
    }

    private async Task HandleSessionAsync(TcpClient client, CancellationToken cancellationToken)
    {
        var guest = (client.Client.RemoteEndPoint as IPEndPoint)?.Address;
        if (guest is not null)
        {
            _guests.AddOrUpdate(guest, 1, (_, count) => count + 1);
        }
        using var session = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            using (client)
            using (var upstream = new TcpClient())
            {
                client.NoDelay = true;
                upstream.NoDelay = true;
                await upstream.ConnectAsync(_targetHost, _targetPort, session.Token).ConfigureAwait(false);
                var local = client.GetStream();
                var remote = upstream.GetStream();
                var upload = PumpAsync(local, remote, session);
                var download = PumpAsync(remote, local, session);
                await Task.WhenAll(upload, download).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException or SocketException or ObjectDisposedException)
        {
            // Hoply no respondió o una de las puntas cerró.
        }
        finally
        {
            if (guest is not null)
            {
                ReleaseGuest(guest);
            }
        }
    }

    private void ReleaseGuest(IPAddress guest)
    {
        while (_guests.TryGetValue(guest, out var count))
        {
            if (count <= 1 ? _guests.TryRemove(new KeyValuePair<IPAddress, int>(guest, count)) : _guests.TryUpdate(guest, count - 1, count))
            {
                return;
            }
        }
    }

    /// <summary>Copia en un sentido. Al terminar cierra la escritura del otro lado; ante un error, corta la sesión.</summary>
    private static async Task PumpAsync(NetworkStream source, NetworkStream destination, CancellationTokenSource session)
    {
        try
        {
            await source.CopyToAsync(destination, CopyBufferSize, session.Token).ConfigureAwait(false);
            try
            {
                destination.Socket.Shutdown(SocketShutdown.Send);
            }
            catch (Exception exception) when (exception is SocketException or ObjectDisposedException)
            {
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException or SocketException or ObjectDisposedException)
        {
            await session.CancelAsync().ConfigureAwait(false);
        }
    }
}
