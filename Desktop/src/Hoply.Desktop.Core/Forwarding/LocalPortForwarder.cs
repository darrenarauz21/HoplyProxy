using System.Net;
using System.Net.Sockets;

namespace Hoply.Desktop.Core.Forwarding;

/// <summary>
/// Escucha en 127.0.0.1 y lleva cada conexión hasta el proxy del teléfono por el camino que defina la subclase (usbmux,
/// adb o la red del anclaje USB). Abre el camino en cada conexión, así que sigue funcionando si se desconecta y vuelve a
/// conectar el cable.
/// </summary>
public abstract class LocalPortForwarder : IAsyncDisposable
{
    private const int CopyBufferSize = 64 * 1024;

    private readonly ushort _localPort;
    private readonly CancellationTokenSource _lifetime = new();
    private TcpListener? _listener;
    private Task? _acceptLoop;
    private int _activeSessions;

    protected LocalPortForwarder(ushort localPort)
    {
        _localPort = localPort;
    }

    /// <summary>
    /// Una conexión de la laptop no pudo llegar al teléfono. Solo se informan los fallos que devuelve
    /// <see cref="IsReportableFailure"/>. Se invoca fuera del hilo de la interfaz.
    /// </summary>
    public event EventHandler<Exception>? SessionFailed;

    public int ActiveSessions => Volatile.Read(ref _activeSessions);

    /// <summary>Empieza a escuchar solo en 127.0.0.1. Lanza <see cref="SocketException"/> si el puerto está ocupado.</summary>
    public void Start()
    {
        if (_listener is not null)
        {
            throw new InvalidOperationException("El reenvío ya está iniciado.");
        }
        var listener = new TcpListener(IPAddress.Loopback, _localPort);
        if (OperatingSystem.IsWindows())
        {
            // Sin esto, Windows permitiría que otro programa compartiera el puerto.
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
        GC.SuppressFinalize(this);
    }

    /// <summary>Abre un flujo hasta el puerto del proxy en el teléfono. El flujo devuelto es del llamador.</summary>
    protected abstract Task<Stream> OpenRemoteAsync(CancellationToken cancellationToken);

    /// <summary>Fallos al abrir el camino que merecen avisar a la interfaz (cable suelto, proxy detenido…).</summary>
    protected abstract bool IsReportableFailure(Exception exception);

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
                // Un cliente que se va antes de ser aceptado no detiene el reenvío.
                continue;
            }
            _ = HandleSessionAsync(client, cancellationToken);
        }
    }

    private async Task HandleSessionAsync(TcpClient client, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _activeSessions);
        using var session = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            using (client)
            {
                client.NoDelay = true;
                Stream remote;
                try
                {
                    remote = await OpenRemoteAsync(session.Token).ConfigureAwait(false);
                }
                catch (Exception exception) when (!session.IsCancellationRequested && IsReportableFailure(exception))
                {
                    SessionFailed?.Invoke(this, exception);
                    return;
                }

                await using (remote.ConfigureAwait(false))
                {
                    var local = client.GetStream();
                    var upload = PumpAsync(local, remote, () => ShutdownSend(remote), session);
                    var download = PumpAsync(remote, local, () => ShutdownSend(local), session);
                    await Task.WhenAll(upload, download).ConfigureAwait(false);
                }
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException or SocketException or ObjectDisposedException)
        {
            // Cierre normal de una de las dos puntas o de la app.
        }
        finally
        {
            Interlocked.Decrement(ref _activeSessions);
        }
    }

    /// <summary>Copia en un sentido. Al terminar cierra solo la escritura del otro lado; ante un error, corta la sesión.</summary>
    private static async Task PumpAsync(Stream source, Stream destination, Action onCompleted, CancellationTokenSource session)
    {
        try
        {
            await source.CopyToAsync(destination, CopyBufferSize, session.Token).ConfigureAwait(false);
            onCompleted();
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException or SocketException or ObjectDisposedException)
        {
            await session.CancelAsync().ConfigureAwait(false);
        }
    }

    private static void ShutdownSend(Stream stream)
    {
        if (stream is NetworkStream network)
        {
            try
            {
                network.Socket.Shutdown(SocketShutdown.Send);
            }
            catch (Exception exception) when (exception is SocketException or ObjectDisposedException)
            {
            }
        }
    }
}
